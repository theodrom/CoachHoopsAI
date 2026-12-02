using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameObservations;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Tests.Repositories;

// Staff review against the real EF model on in-memory SQLite: checkpoint revisions
// and verifications, and append-only observations. Every call uses a fresh
// DbContext, so values round-trip through the database (as after a page reload).
// Racing connections are covered on SQL Server in SqlServer/StaffReviewSqlServerTests.
public sealed class StaffReviewRepositoryTests : IDisposable
{
    private static readonly GameFormat Fiba = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };
    private static readonly DateTime VerifiedUtc = new(2026, 12, 2, 19, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<CoachHoopsAIDbContext> _options;

    public StaffReviewRepositoryTests()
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
    private GameObservationService Observations()
    {
        var ctx = NewContext();
        return new GameObservationService(new GameSessionRepository(ctx), new GameObservationRepository(ctx));
    }
    private GameCheckpointService CheckpointService()
    {
        var ctx = NewContext();
        return new GameCheckpointService(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx));
    }

    private async Task<Guid> NewSessionAsync()
    {
        var session = await new GameSessionService(new GameSessionRepository(NewContext())).CreateAsync(new GameSessionDetails
        {
            HomeTeamName = "Falcons",
            AwayTeamName = "Hawks",
            MyTeam = TeamSide.Away,
            GameDate = new DateOnly(2026, 11, 20),
            GameFormat = Fiba
        });
        return session.Id;
    }

    private static CheckpointEntry Entry(int home, int away) => new()
    {
        Timing = new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(6) },
        HomeScore = home,
        AwayScore = away
    };

    private async Task<GameCheckpoint> SaveAsync(Guid sessionId, int home = 50, int away = 40) =>
        (await CheckpointService().SaveAsync(sessionId, Entry(home, away), CheckpointSource.Manual)).Checkpoint!;

    private async Task<GameCheckpoint> LoadAsync(Guid sessionId, Guid checkpointId) =>
        (await Checkpoints().GetAsync(sessionId, checkpointId))!;

    [Fact]
    public async Task NewCheckpoint_RoundTripsAsRevisionOne_NotVerified()
    {
        var id = await NewSessionAsync();
        var saved = await SaveAsync(id);

        var loaded = await LoadAsync(id, saved.Id);
        Assert.Equal(1, loaded.Revision);
        Assert.Null(loaded.Verification);
        Assert.Equal(CheckpointVerificationStatus.NotVerified, loaded.VerificationStatus);
    }

    [Fact]
    public async Task Verify_CurrentRevision_Persists()
    {
        var id = await NewSessionAsync();
        var saved = await SaveAsync(id);

        var status = await Checkpoints().VerifyAsync(id, saved.Id, new CheckpointVerification { Revision = 1, VerifiedUtc = VerifiedUtc });

        Assert.Equal(CheckpointVerifyWriteStatus.Written, status);
        var loaded = await LoadAsync(id, saved.Id);
        Assert.Equal(CheckpointVerificationStatus.Verified, loaded.VerificationStatus);
        Assert.Equal(VerifiedUtc, loaded.Verification!.VerifiedUtc);
        Assert.Equal(DateTimeKind.Utc, loaded.Verification.VerifiedUtc.Kind);
    }

    [Fact]
    public async Task Verify_StaleRevision_WritesNothing()
    {
        var id = await NewSessionAsync();
        var saved = await SaveAsync(id);
        await CheckpointService().CorrectAsync(id, saved.Id, 1, Entry(50, 41));

        var status = await Checkpoints().VerifyAsync(id, saved.Id, new CheckpointVerification { Revision = 1, VerifiedUtc = VerifiedUtc });

        Assert.Equal(CheckpointVerifyWriteStatus.RevisionChanged, status);
        var loaded = await LoadAsync(id, saved.Id);
        Assert.Equal(2, loaded.Revision);
        Assert.Null(loaded.Verification);
    }

    [Fact]
    public async Task Verify_UnknownOrOtherGamesCheckpoint_IsNotFound()
    {
        var id = await NewSessionAsync();
        var other = await NewSessionAsync();
        var saved = await SaveAsync(id);
        var verification = new CheckpointVerification { Revision = 1, VerifiedUtc = VerifiedUtc };

        Assert.Equal(CheckpointVerifyWriteStatus.CheckpointNotFound, await Checkpoints().VerifyAsync(id, Guid.NewGuid(), verification));
        Assert.Equal(CheckpointVerifyWriteStatus.CheckpointNotFound, await Checkpoints().VerifyAsync(other, saved.Id, verification));
        Assert.Null((await LoadAsync(id, saved.Id)).Verification);
    }

    [Fact]
    public async Task CorrectionAfterVerification_ReadsBackAsChangedSinceVerified()
    {
        var id = await NewSessionAsync();
        var saved = await SaveAsync(id);
        Assert.Equal(CheckpointVerifyStatus.Verified, (await CheckpointService().VerifyAsync(id, saved.Id, 1)).Status);

        var corrected = await CheckpointService().CorrectAsync(id, saved.Id, 1, Entry(50, 42));

        Assert.Equal(CheckpointSaveStatus.Corrected, corrected.Status);
        var loaded = await LoadAsync(id, saved.Id);
        Assert.Equal(2, loaded.Revision);
        Assert.Equal(42, loaded.Entry.AwayScore);
        Assert.Equal(CheckpointVerificationStatus.ChangedSinceVerified, loaded.VerificationStatus);
        Assert.Equal(1, loaded.Verification!.Revision);

        // Verifying the corrected data makes it current again.
        Assert.Equal(CheckpointVerifyStatus.Verified, (await CheckpointService().VerifyAsync(id, saved.Id, 2)).Status);
        Assert.Equal(CheckpointVerificationStatus.Verified, (await LoadAsync(id, saved.Id)).VerificationStatus);
    }

    [Fact]
    public async Task Update_FromAStaleRevision_WritesNothing()
    {
        var id = await NewSessionAsync();
        var saved = await SaveAsync(id);
        await CheckpointService().CorrectAsync(id, saved.Id, 1, Entry(51, 40));   // now revision 2

        // A correction made from revision 1 must not overwrite revision 2.
        var stale = saved.Corrected(Entry(50, 49), DateTime.UtcNow);
        Assert.Equal(2, stale.Revision);

        Assert.Equal(CheckpointWriteStatus.RevisionChanged, await Checkpoints().UpdateAsync(stale, Fiba));
        var loaded = await LoadAsync(id, saved.Id);
        Assert.Equal(2, loaded.Revision);
        Assert.Equal(51, loaded.Entry.HomeScore);
    }

    [Fact]
    public async Task Correction_FromAStaleRevision_IsAConflict_AndTheDatabaseKeepsTheOtherCorrection()
    {
        // Two coaches opened revision 1; the first one's correction is saved.
        var id = await NewSessionAsync();
        var saved = await SaveAsync(id);
        Assert.Equal(CheckpointSaveStatus.Corrected, (await CheckpointService().CorrectAsync(id, saved.Id, 1, Entry(52, 40))).Status);

        var stale = await CheckpointService().CorrectAsync(id, saved.Id, 1, Entry(50, 44));

        Assert.Equal(CheckpointSaveStatus.RevisionConflict, stale.Status);
        Assert.Equal(2, stale.Checkpoint!.Revision);
        var loaded = await LoadAsync(id, saved.Id);
        Assert.Equal(2, loaded.Revision);
        Assert.Equal((52, 40), (loaded.Entry.HomeScore, loaded.Entry.AwayScore));

        // Reapplied explicitly on revision 2, it is saved as revision 3.
        var reapplied = await CheckpointService().CorrectAsync(id, saved.Id, 2, Entry(50, 44));
        Assert.Equal(CheckpointSaveStatus.Corrected, reapplied.Status);
        Assert.Equal(3, (await LoadAsync(id, saved.Id)).Revision);
    }

    [Fact]
    public async Task TwoDifferingObservations_CoexistAndSurviveReload()
    {
        var id = await NewSessionAsync();
        var other = await NewSessionAsync();

        var first = (await Observations().AddAsync(id, Guid.NewGuid(), "Maria (head coach)", "Their zone in Q3 stopped our drives.")).Observation;
        var second = (await Observations().AddAsync(id, Guid.NewGuid(), "Jon (assistant)", "Disagree - we stopped running sets after the timeout.\nZone was not the issue.")).Observation;
        await Observations().AddAsync(other, Guid.NewGuid(), "Maria (head coach)", "Another game.");

        // A fresh context, like reloading the page.
        var listed = await Observations().ListAsync(id);

        Assert.NotNull(listed);
        Assert.Equal(2, listed!.Count);
        Assert.Equal(new[] { first!.Id, second!.Id }, listed.Select(o => o.Id));
        Assert.Equal("Maria (head coach)", listed[0].AuthorName);
        Assert.Equal("Their zone in Q3 stopped our drives.", listed[0].Text);
        Assert.Equal("Jon (assistant)", listed[1].AuthorName);
        Assert.Equal("Disagree - we stopped running sets after the timeout.\nZone was not the issue.", listed[1].Text);
        Assert.All(listed, o => Assert.Equal(DateTimeKind.Utc, o.CreatedUtc.Kind));
    }

    [Fact]
    public async Task Observations_UnknownGame_IsNotFound()
    {
        Assert.Null(await Observations().ListAsync(Guid.NewGuid()));
        Assert.Equal(ObservationAddStatus.SessionNotFound, (await Observations().AddAsync(Guid.NewGuid(), Guid.NewGuid(), "Maria", "Text")).Status);
    }

    [Fact]
    public async Task ObservationRetry_SameOperationId_ReturnsTheOriginal_FromTheDatabase()
    {
        var id = await NewSessionAsync();
        var operationId = Guid.NewGuid();

        var first = await Observations().AddAsync(id, operationId, "Maria", "Box out on every shot.");
        var retry = await Observations().AddAsync(id, operationId, "Maria", "Box out on every shot.");

        Assert.Equal(ObservationAddStatus.Added, first.Status);
        Assert.Equal(ObservationAddStatus.AlreadyAdded, retry.Status);
        Assert.Equal(first.Observation!.Id, retry.Observation!.Id);
        var listed = (await Observations().ListAsync(id))!;
        Assert.Equal(operationId, Assert.Single(listed).OperationId);
    }

    [Fact]
    public async Task SeparateObservations_WithIdenticalText_AreBothStored()
    {
        var id = await NewSessionAsync();

        await Observations().AddAsync(id, Guid.NewGuid(), "Maria", "Box out on every shot.");
        await Observations().AddAsync(id, Guid.NewGuid(), "Maria", "Box out on every shot.");

        Assert.Equal(2, (await Observations().ListAsync(id))!.Count);
    }

    [Fact]
    public async Task UniqueIndex_RejectsASecondRowForTheSameGameAndOperationId()
    {
        // The repository insert reports the index violation; nothing is written. This is
        // what decides between two concurrent attempts of one submission.
        var id = await NewSessionAsync();
        var operationId = Guid.NewGuid();
        GameObservation Row(string text) => new()
        {
            Id = Guid.NewGuid(),
            GameSessionId = id,
            OperationId = operationId,
            AuthorName = "Maria",
            Text = text,
            CreatedUtc = DateTime.UtcNow
        };

        Assert.Equal(ObservationWriteStatus.Added, await new GameObservationRepository(NewContext()).AddAsync(Row("first")));
        Assert.Equal(ObservationWriteStatus.OperationExists, await new GameObservationRepository(NewContext()).AddAsync(Row("second")));

        var stored = Assert.Single(await new GameObservationRepository(NewContext()).ListAsync(id));
        Assert.Equal("first", stored.Text);
    }

    [Fact]
    public async Task SameOperationId_InTwoGames_IsAllowed()
    {
        var a = await NewSessionAsync();
        var b = await NewSessionAsync();
        var operationId = Guid.NewGuid();

        Assert.Equal(ObservationAddStatus.Added, (await Observations().AddAsync(a, operationId, "Maria", "Text")).Status);
        Assert.Equal(ObservationAddStatus.Added, (await Observations().AddAsync(b, operationId, "Maria", "Text")).Status);
    }
}
