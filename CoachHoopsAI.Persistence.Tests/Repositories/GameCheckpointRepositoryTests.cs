using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Tests.Repositories;

// The real EF Core model and GameCheckpointRepository against in-memory SQLite. Each
// call uses a fresh DbContext so values round-trip through the database. Concurrency
// itself (two connections racing) is covered against SQL Server in
// SqlServer/CheckpointConcurrencySqlServerTests.
public sealed class GameCheckpointRepositoryTests : IDisposable
{
    private static readonly GameFormat Fiba = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<CoachHoopsAIDbContext> _options;

    public GameCheckpointRepositoryTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<CoachHoopsAIDbContext>().UseSqlite(_connection).Options;

        using var db = new CoachHoopsAIDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private CoachHoopsAIDbContext NewContext() => new(_options);
    private GameCheckpointRepository Checkpoints() => new(NewContext());
    private GameSessionRepository Sessions() => new(NewContext());

    private async Task<GameSession> NewSessionAsync(TeamSide myTeam = TeamSide.Home)
    {
        var now = new DateTime(2026, 11, 20, 18, 0, 0, DateTimeKind.Utc);
        var session = new GameSession
        {
            Id = Guid.NewGuid(),
            CreatedUtc = now,
            UpdatedUtc = now,
            Details = new GameSessionDetails
            {
                HomeTeamName = "Falcons",
                AwayTeamName = "Hawks",
                MyTeam = myTeam,
                GameDate = new DateOnly(2026, 11, 20),
                GameFormat = Fiba
            }
        };
        await Sessions().AddAsync(session);
        return session;
    }

    private static GameCheckpoint Checkpoint(Guid sessionId, int period, int minutes, int home, int away,
        CheckpointSource source = CheckpointSource.Manual, CheckpointTeamStats? homeStats = null) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = sessionId,
        Source = source,
        CreatedUtc = new DateTime(2026, 11, 20, 19, 0, 0, DateTimeKind.Utc),
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.FromMinutes(minutes) },
            HomeScore = home,
            AwayScore = away,
            HomeStats = homeStats ?? CheckpointTeamStats.Unknown
        }
    };

    [Fact]
    public async Task Add_ScoreOnly_RoundTripsWithUnknownStats()
    {
        var session = await NewSessionAsync();
        var checkpoint = Checkpoint(session.Id, 3, 4, 44, 44);

        Assert.Equal(CheckpointWriteStatus.Written, await Checkpoints().AddAsync(checkpoint, Fiba));

        var loaded = await Checkpoints().GetAsync(session.Id, checkpoint.Id);
        Assert.NotNull(loaded);
        Assert.Equal(checkpoint.Entry, loaded!.Entry);
        Assert.True(loaded.Entry.HomeStats.IsUnknown);
        Assert.True(loaded.Entry.AwayStats.IsUnknown);
        Assert.Equal(CheckpointSource.Manual, loaded.Source);
        Assert.Equal(DateTimeKind.Utc, loaded.CreatedUtc.Kind);
        Assert.Null(loaded.CorrectedUtc);
    }

    [Fact]
    public async Task Add_PartialStats_KnownZeroAndUnknownStayDistinct()
    {
        var session = await NewSessionAsync();
        var stats = new CheckpointTeamStats { Points = 30, Assists = 0, PersonalFouls = 9 };
        var checkpoint = Checkpoint(session.Id, 2, 0, 30, 28, homeStats: stats);

        await Checkpoints().AddAsync(checkpoint, Fiba);

        var loaded = (await Checkpoints().GetAsync(session.Id, checkpoint.Id))!.Entry.HomeStats;
        Assert.Equal(stats, loaded);
        Assert.Equal(0, loaded.Assists);
        Assert.Null(loaded.Steals);
    }

    [Fact]
    public async Task Add_FirstCheckpoint_LocksTheSessionFormat()
    {
        var session = await NewSessionAsync();
        Assert.False((await Sessions().GetByIdAsync(session.Id))!.FormatLocked);

        await Checkpoints().AddAsync(Checkpoint(session.Id, 1, 5, 8, 6), Fiba);

        Assert.True((await Sessions().GetByIdAsync(session.Id))!.FormatLocked);
    }

    [Fact]
    public async Task Add_ValidatedAgainstAnOutdatedFormat_WritesNothing_AndLeavesFormatUnlocked()
    {
        var session = await NewSessionAsync();
        // The format was changed after the caller validated against Fiba.
        await Sessions().UpdateAsync(session with { Details = session.Details with { GameFormat = Fiba with { RegulationPeriodMinutes = 8 } } });

        var status = await Checkpoints().AddAsync(Checkpoint(session.Id, 1, 9, 2, 0), Fiba);

        Assert.Equal(CheckpointWriteStatus.FormatChanged, status);
        Assert.Empty(await Checkpoints().ListAsync(session.Id));
        Assert.False((await Sessions().GetByIdAsync(session.Id))!.FormatLocked);
    }

    [Fact]
    public async Task Add_FormatNameChangeOnly_IsNotAFormatChange()
    {
        var session = await NewSessionAsync();

        var status = await Checkpoints().AddAsync(Checkpoint(session.Id, 1, 9, 2, 0), Fiba with { Name = "FIBA" });

        Assert.Equal(CheckpointWriteStatus.Written, status);
    }

    [Fact]
    public async Task Add_UnknownSession_ReturnsSessionNotFound()
    {
        Assert.Equal(CheckpointWriteStatus.SessionNotFound, await Checkpoints().AddAsync(Checkpoint(Guid.NewGuid(), 1, 5, 0, 0), Fiba));
    }

    [Fact]
    public async Task Add_SecondCheckpointAtTheSameMoment_IsRejectedByTheUniqueIndex()
    {
        var session = await NewSessionAsync();
        await Checkpoints().AddAsync(Checkpoint(session.Id, 3, 4, 44, 44), Fiba);

        var status = await Checkpoints().AddAsync(Checkpoint(session.Id, 3, 4, 46, 44), Fiba);

        Assert.Equal(CheckpointWriteStatus.MomentOccupied, status);
        Assert.Equal(44, Assert.Single(await Checkpoints().ListAsync(session.Id)).Entry.HomeScore);
    }

    [Fact]
    public async Task SameMomentInDifferentGames_IsAllowed()
    {
        var first = await NewSessionAsync();
        var second = await NewSessionAsync();

        Assert.Equal(CheckpointWriteStatus.Written, await Checkpoints().AddAsync(Checkpoint(first.Id, 1, 0, 10, 8), Fiba));
        Assert.Equal(CheckpointWriteStatus.Written, await Checkpoints().AddAsync(Checkpoint(second.Id, 1, 0, 10, 8), Fiba));
    }

    [Fact]
    public async Task List_ReturnsGameOrder_AndKeepsEndOfQ2DistinctFromStartOfQ3()
    {
        var session = await NewSessionAsync(TeamSide.Away);
        var q3At4 = Checkpoint(session.Id, 3, 4, 44, 44);
        var q3At6 = Checkpoint(session.Id, 3, 6, 40, 30);
        var startQ3 = Checkpoint(session.Id, 3, 10, 36, 30);
        var endQ2 = Checkpoint(session.Id, 2, 0, 36, 30, CheckpointSource.PeriodEnd);
        var ot1 = Checkpoint(session.Id, 5, 2, 90, 90);

        foreach (var c in new[] { q3At4, ot1, q3At6, startQ3, endQ2 })
            Assert.Equal(CheckpointWriteStatus.Written, await Checkpoints().AddAsync(c, Fiba));

        var list = await Checkpoints().ListAsync(session.Id);

        Assert.Equal(new[] { endQ2.Id, startQ3.Id, q3At6.Id, q3At4.Id, ot1.Id }, list.Select(c => c.Id));
        Assert.Equal((40, 30), (list[2].Entry.HomeScore, list[2].Entry.AwayScore));
    }

    [Fact]
    public async Task GetAt_FindsTheCheckpointAtThatExactMoment()
    {
        var session = await NewSessionAsync();
        var checkpoint = Checkpoint(session.Id, 2, 0, 30, 28);
        await Checkpoints().AddAsync(checkpoint, Fiba);

        Assert.Equal(checkpoint.Id, (await Checkpoints().GetAtAsync(session.Id, checkpoint.Entry.Timing))!.Id);
        Assert.Null(await Checkpoints().GetAtAsync(session.Id, new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(10) }));
    }

    [Fact]
    public async Task Update_Correction_ReplacesEntry_KeepsSourceAndCreatedUtc()
    {
        var session = await NewSessionAsync();
        var original = Checkpoint(session.Id, 2, 0, 30, 28, CheckpointSource.PeriodEnd);
        await Checkpoints().AddAsync(original, Fiba);

        var correctedUtc = new DateTime(2026, 11, 20, 22, 0, 0, DateTimeKind.Utc);
        var corrected = original with
        {
            CorrectedUtc = correctedUtc,
            Source = CheckpointSource.Manual,              // ignored: the source never changes
            CreatedUtc = correctedUtc,                     // ignored as well
            Revision = original.Revision + 1,              // a correction is the next revision
            Entry = original.Entry with { HomeScore = 31, AwayStats = new CheckpointTeamStats { PersonalFouls = 10 } }
        };

        Assert.Equal(CheckpointWriteStatus.Written, await Checkpoints().UpdateAsync(corrected, Fiba));

        var loaded = (await Checkpoints().GetAsync(session.Id, original.Id))!;
        Assert.Equal(CheckpointSource.PeriodEnd, loaded.Source);
        Assert.Equal(original.CreatedUtc, loaded.CreatedUtc);
        Assert.Equal(correctedUtc, loaded.CorrectedUtc);
        Assert.Equal(DateTimeKind.Utc, loaded.CorrectedUtc!.Value.Kind);
        Assert.Equal(31, loaded.Entry.HomeScore);
        Assert.Equal(10, loaded.Entry.AwayStats.PersonalFouls);
    }

    [Fact]
    public async Task Update_MovingOntoAnotherCheckpoint_IsRejectedByTheUniqueIndex()
    {
        var session = await NewSessionAsync();
        var q3At6 = Checkpoint(session.Id, 3, 6, 40, 30);
        var q3At4 = Checkpoint(session.Id, 3, 4, 44, 44);
        await Checkpoints().AddAsync(q3At6, Fiba);
        await Checkpoints().AddAsync(q3At4, Fiba);

        var moved = q3At4.Corrected(q3At4.Entry with { Timing = q3At6.Entry.Timing }, DateTime.UtcNow);

        Assert.Equal(CheckpointWriteStatus.MomentOccupied, await Checkpoints().UpdateAsync(moved, Fiba));
        Assert.Equal(TimeSpan.FromMinutes(4), (await Checkpoints().GetAsync(session.Id, q3At4.Id))!.Entry.Timing.ClockRemaining);
    }

    [Fact]
    public async Task Update_UnknownCheckpoint_ReturnsCheckpointNotFound()
    {
        var session = await NewSessionAsync();

        Assert.Equal(CheckpointWriteStatus.CheckpointNotFound, await Checkpoints().UpdateAsync(Checkpoint(session.Id, 1, 5, 0, 0), Fiba));
    }

    [Fact]
    public async Task SourceIsStoredByName()
    {
        var session = await NewSessionAsync();
        await Checkpoints().AddAsync(Checkpoint(session.Id, 1, 0, 10, 8, CheckpointSource.PeriodEnd), Fiba);

        await using var db = NewContext();
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Source FROM GameCheckpoints";

        Assert.Equal("PeriodEnd", (string?)await cmd.ExecuteScalarAsync());
    }

    // ---- Format-lock concurrency token on session updates

    [Fact]
    public async Task SessionUpdate_CheckedAgainstUnlockedState_AfterACheckpointLocked_IsAConflict()
    {
        var session = await NewSessionAsync();
        await Checkpoints().AddAsync(Checkpoint(session.Id, 1, 5, 8, 6), Fiba);

        // session.FormatLocked is still false: the caller's rule check is stale.
        var status = await Sessions().UpdateAsync(session with
        {
            Details = session.Details with { GameFormat = Fiba with { RegulationPeriodMinutes = 12 } }
        });

        Assert.Equal(GameSessionWriteStatus.Conflict, status);
        Assert.Equal(10, (await Sessions().GetByIdAsync(session.Id))!.Details.GameFormat.RegulationPeriodMinutes);
    }

    [Fact]
    public async Task SessionUpdate_CheckedAgainstLockedState_SavesMetadata_AndKeepsTheLock()
    {
        var session = await NewSessionAsync();
        await Checkpoints().AddAsync(Checkpoint(session.Id, 1, 5, 8, 6), Fiba);
        var locked = (await Sessions().GetByIdAsync(session.Id))!;

        var status = await Sessions().UpdateAsync(locked with
        {
            Details = locked.Details with { City = "Stockholm", PeriodEndCaptureEnabled = false }
        });

        Assert.Equal(GameSessionWriteStatus.Updated, status);
        var reloaded = (await Sessions().GetByIdAsync(session.Id))!;
        Assert.True(reloaded.FormatLocked);
        Assert.Equal("Stockholm", reloaded.Details.City);
        Assert.False(reloaded.Details.PeriodEndCaptureEnabled);
    }

    [Fact]
    public async Task Session_PeriodEndCapture_DefaultsToEnabled_AndRoundTripsTheOptOut()
    {
        var enabled = await NewSessionAsync();
        Assert.True((await Sessions().GetByIdAsync(enabled.Id))!.Details.PeriodEndCaptureEnabled);

        var optedOut = enabled with { Id = Guid.NewGuid(), Details = enabled.Details with { PeriodEndCaptureEnabled = false } };
        await Sessions().AddAsync(optedOut);
        Assert.False((await Sessions().GetByIdAsync(optedOut.Id))!.Details.PeriodEndCaptureEnabled);
    }
}
