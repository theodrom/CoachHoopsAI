using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoachHoopsAI.Persistence.Tests.SqlServer;

// An isolated, throwaway SQL Server database for one test: created with a unique
// name, brought up to date with the real migrations, and dropped on dispose. Opt-in:
// these tests run only when COACHHOOPSAI_TEST_SQLSERVER holds a connection string to
// a SQL Server instance (no database name needed), e.g.
//   Server=localhost;Trusted_Connection=True;TrustServerCertificate=True
// and are reported as skipped otherwise. They never touch any other database.
public sealed class SqlServerTestDatabase : IAsyncDisposable
{
    public const string EnvironmentVariable = "COACHHOOPSAI_TEST_SQLSERVER";

    private static string? ServerConnectionString => Environment.GetEnvironmentVariable(EnvironmentVariable);

    public static bool IsConfigured => !string.IsNullOrWhiteSpace(ServerConnectionString);

    public string Name { get; }
    public string ConnectionString { get; }

    private SqlServerTestDatabase(string name, string connectionString)
    {
        Name = name;
        ConnectionString = connectionString;
    }

    // readCommittedSnapshot: SQL Server's default for a new database is off; the
    // app's own development database has it on. The concurrency rules must hold
    // either way, so the race tests run under both.
    public static async Task<SqlServerTestDatabase> CreateAsync(bool readCommittedSnapshot, string? migrateTo = null)
    {
        var server = MasterConnection();
        var name = $"CoachHoopsAI_Test_{Guid.NewGuid():N}";

        await using (var master = new SqlConnection(server.ConnectionString))
        {
            await master.OpenAsync();
            await ExecuteAsync(master, $"CREATE DATABASE [{name}]");
            if (readCommittedSnapshot)
                await ExecuteAsync(master, $"ALTER DATABASE [{name}] SET READ_COMMITTED_SNAPSHOT ON");
        }

        var database = new SqlServerTestDatabase(name, new SqlConnectionStringBuilder(server.ConnectionString) { InitialCatalog = name }.ConnectionString);

        await using var db = database.NewContext();
        if (migrateTo == null)
            await db.Database.MigrateAsync();
        else
            await db.Database.MigrateAsync(migrateTo);

        return database;
    }

    public CoachHoopsAIDbContext NewContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<CoachHoopsAIDbContext>()
            .UseSqlServer(ConnectionString)
            .AddInterceptors(interceptors)
            .Options);

    public async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await ExecuteAsync(connection, sql);
    }

    // Test-harness connection settings (the app's own settings are untouched). A local
    // development server occasionally takes ~15s to finish a login while other test
    // hosts start up; with the defaults (15s connect timeout, pool blocking period on)
    // that one slow login timed out and the pool then rethrew the cached error to every
    // following test for a few seconds, failing the whole class at once. A longer
    // timeout absorbs the slow login, and NeverBlock keeps one failure from cascading.
    private static SqlConnectionStringBuilder MasterConnection() =>
        new(ServerConnectionString)
        {
            InitialCatalog = "master",
            ConnectTimeout = 60,
            PoolBlockingPeriod = PoolBlockingPeriod.NeverBlock
        };

    public async ValueTask DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        var server = MasterConnection();
        await using var master = new SqlConnection(server.ConnectionString);
        await master.OpenAsync();
        await ExecuteAsync(master, $"ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]");
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (!SqlServerTestDatabase.IsConfigured)
            Skip = $"Set {SqlServerTestDatabase.EnvironmentVariable} to a SQL Server connection string to run.";
    }
}

public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute()
    {
        if (!SqlServerTestDatabase.IsConfigured)
            Skip = $"Set {SqlServerTestDatabase.EnvironmentVariable} to a SQL Server connection string to run.";
    }
}

// Every SQL Server test class joins this collection, so xUnit runs those classes one
// at a time instead of in parallel with each other (the SQLite tests still run in
// parallel). The concurrency each race test starts on purpose - Task.Run requests,
// PauseInterceptor interleavings - happens inside one test and is unaffected. With the
// classes in parallel, about half of full runs failed with a 30s timeout in a race
// test or in database setup/teardown: a paused writer, once released, sent nothing
// for 30s while its lock blocked the other request (the server saw the writer's
// session sleeping, with no blocking or I/O wait on the server side). Run one class
// at a time, the same runs passed every time. Parallel classes are the observed
// trigger; why the released writer stalled is unknown (ClearAllPools in DisposeAsync,
// which is process-wide, is an unconfirmed hypothesis).
[CollectionDefinition(Name)]
public sealed class SqlServerCollection
{
    public const string Name = "SqlServer";
}

// Pauses one command of a DbContext - before or after it executes - until the test
// releases it. Lets a test stop a real repository mid-transaction (e.g. right after
// a checkpoint save has locked the session row) and interleave another request.
public sealed class PauseInterceptor(Func<DbCommand, bool> match, bool pauseAfterExecute) : DbCommandInterceptor
{
    private int _fired;

    public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The claim a checkpoint write makes on its session row: an ExecuteUpdate that
    // sets FormatLocked.
    public static bool IsCheckpointClaim(DbCommand c) =>
        c.CommandText.Contains("UPDATE", StringComparison.Ordinal) && c.CommandText.Contains("[FormatLocked] = CAST(1 AS bit)", StringComparison.Ordinal);

    // SaveChanges' UPDATE of a game session's details.
    public static bool IsSessionDetailsUpdate(DbCommand c) =>
        c.CommandText.Contains("UPDATE [GameSessions] SET", StringComparison.Ordinal);

    // SaveChanges' UPDATE of a checkpoint (a correction). The verification write is an
    // ExecuteUpdate ("UPDATE [g] SET ..."), so it never matches.
    public static bool IsCheckpointCorrectionUpdate(DbCommand c) =>
        c.CommandText.Contains("UPDATE [GameCheckpoints] SET", StringComparison.Ordinal);

    private async Task PauseIfMatchAsync(DbCommand command)
    {
        if (match(command) && Interlocked.Exchange(ref _fired, 1) == 0)
        {
            Reached.TrySetResult();
            await Release.Task;
        }
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (!pauseAfterExecute) await PauseIfMatchAsync(command);
        return result;
    }

    public override async ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (pauseAfterExecute) await PauseIfMatchAsync(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (!pauseAfterExecute) await PauseIfMatchAsync(command);
        return result;
    }

    // SaveChanges runs its UPDATEs as readers (UPDATE ... OUTPUT 1), so pausing after
    // one needs this hook: the row is updated and locked, the transaction uncommitted.
    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        if (pauseAfterExecute) await PauseIfMatchAsync(command);
        return result;
    }
}
