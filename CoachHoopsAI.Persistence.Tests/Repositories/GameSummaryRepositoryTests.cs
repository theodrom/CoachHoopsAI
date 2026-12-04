using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.GameSummaries;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Tests.Repositories;

// Saved game summaries against the real EF model on in-memory SQLite. Every call uses a
// fresh DbContext, so summaries round-trip through the database. Racing saves and
// changes are covered on SQL Server in SqlServer/GameSummarySqlServerTests.
public sealed class GameSummaryRepositoryTests : IDisposable
{
    private static readonly GameFormat FourByTen = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<CoachHoopsAIDbContext> _options;

    public GameSummaryRepositoryTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<CoachHoopsAIDbContext>().UseSqlite(_connection).Options;

        using var db = new CoachHoopsAIDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private CoachHoopsAIDbContext NewContext() => new(_options);

    private GameSummaryService Service()
    {
        var ctx = NewContext();
        return new GameSummaryService(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx), new GameSummaryRepository(ctx));
    }

    private GameCheckpointService Checkpoints()
    {
        var ctx = NewContext();
        return new GameCheckpointService(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx));
    }

    private static CheckpointEntry Entry(int period, int clockSeconds, int home, int away, CheckpointTeamStats? awayStats = null) => new()
    {
        Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.FromSeconds(clockSeconds) },
        HomeScore = home,
        AwayScore = away,
        AwayStats = awayStats ?? CheckpointTeamStats.Unknown
    };

    private async Task<(Guid Game, List<Guid> Checkpoints)> PartialQ4Async()
    {
        var session = await new GameSessionService(new GameSessionRepository(NewContext())).CreateAsync(new GameSessionDetails
        {
            HomeTeamName = "Harbor Hawks",
            AwayTeamName = "Riverside Lions",
            MyTeam = TeamSide.Away,
            GameDate = new DateOnly(2026, 11, 28),
            GameFormat = FourByTen
        });
        var ids = new List<Guid>();
        foreach (var entry in new[]
                 {
                     Entry(1, 0, 14, 18), Entry(2, 0, 30, 35), Entry(3, 300, 43, 38), Entry(3, 0, 50, 49),
                     Entry(4, 72, 61, 64, new CheckpointTeamStats { FieldGoalsMade = 23, FieldGoalsAttempted = 55, Turnovers = 13 })
                 })
        {
            var saved = await Checkpoints().SaveAsync(session.Id, entry, entry.Timing.ClockRemaining == TimeSpan.Zero ? CheckpointSource.PeriodEnd : CheckpointSource.Manual);
            ids.Add(saved.Checkpoint!.Id);
        }
        return (session.Id, ids);
    }

    [Fact]
    public async Task ASavedSummary_RoundTripsThroughTheDatabase()
    {
        var (game, ids) = await PartialQ4Async();
        Assert.Equal(CheckpointVerifyStatus.Verified, (await Checkpoints().VerifyAsync(game, ids[0], 1)).Status);

        var created = await Service().SaveAsync(game, Guid.NewGuid(), null);
        var stored = await new GameSummaryRepository(NewContext()).GetAsync(game);

        Assert.Equal(GameSummarySaveStatus.Created, created.Status);
        Assert.NotNull(stored);
        Assert.Equal((created.Summary!.Id, 1, GameSummaryWriter.Generator), (stored.Id, stored.Version, stored.Generator));
        Assert.True(stored.Document.SameAs(created.Summary.Document));
        Assert.Equal(created.Summary.EvidenceFingerprint, stored.EvidenceFingerprint);
        Assert.Equal(stored.EvidenceFingerprint, stored.Evidence.Fingerprint());
        Assert.Equal(23, stored.Evidence.BoxScore.Away.FieldGoalsMade);
        Assert.Null(stored.Evidence.BoxScore.Away.Assists);
        Assert.Equal(2, stored.Evidence.MarginChanges.Count);
        Assert.Equal(CheckpointVerificationStatus.Verified, stored.VerificationAtSave[0].Status);
        Assert.Null(stored.ChangeNote);
        Assert.Equal(DateTimeKind.Utc, stored.SavedUtc.Kind);
    }

    [Fact]
    public async Task ARefresh_ReplacesTheContent_AndKeepsIdAndCreatedUtc()
    {
        var (game, ids) = await PartialQ4Async();
        var v1 = (await Service().SaveAsync(game, Guid.NewGuid(), null)).Summary!;
        Assert.Equal(CheckpointSaveStatus.Corrected, (await Checkpoints().CorrectAsync(game, ids[2], 1, Entry(3, 300, 41, 38))).Status);

        var v2 = await Service().SaveAsync(game, Guid.NewGuid(), 1);
        var stored = (await new GameSummaryRepository(NewContext()).GetAsync(game))!;

        Assert.Equal(GameSummarySaveStatus.Updated, v2.Status);
        Assert.Equal((v1.Id, v1.CreatedUtc, 2), (stored.Id, stored.CreatedUtc, stored.Version));
        Assert.Equal("Q3 5:00 corrected (revision 1 → 2): Harbor Hawks 43 → 41.", Assert.Single(stored.ChangeNote!.Lines).Text);
        Assert.True(stored.ChangeNote.TextChanged);
    }

    [Fact]
    public async Task TheWrite_RefusesEvidenceThatChangedAfterItWasDerived()
    {
        var (game, ids) = await PartialQ4Async();
        var v1 = (await Service().SaveAsync(game, Guid.NewGuid(), null)).Summary!;

        // A correction commits after the summary's evidence was derived.
        Assert.Equal(CheckpointSaveStatus.Corrected, (await Checkpoints().CorrectAsync(game, ids[2], 1, Entry(3, 300, 41, 38))).Status);
        var stale = v1 with { Version = 2, LastOperationId = Guid.NewGuid() };

        Assert.Equal(GameSummaryWriteStatus.EvidenceChanged, await new GameSummaryRepository(NewContext()).UpdateAsync(stale, 1));
        Assert.Equal(1, (await new GameSummaryRepository(NewContext()).GetAsync(game))!.Version);
    }

    [Fact]
    public async Task TheVersionPredicate_RefusesARefreshOfAReplacedVersion()
    {
        var (game, _) = await PartialQ4Async();
        var v1 = (await Service().SaveAsync(game, Guid.NewGuid(), null)).Summary!;

        var next = v1 with { Version = 2, LastOperationId = Guid.NewGuid() };
        Assert.Equal(GameSummaryWriteStatus.Written, await new GameSummaryRepository(NewContext()).UpdateAsync(next, 1));
        Assert.Equal(GameSummaryWriteStatus.VersionChanged, await new GameSummaryRepository(NewContext()).UpdateAsync(next with { LastOperationId = Guid.NewGuid() }, 1));
    }

    [Fact]
    public async Task OneSummaryPerGame()
    {
        var (game, _) = await PartialQ4Async();
        var v1 = (await Service().SaveAsync(game, Guid.NewGuid(), null)).Summary!;

        var second = v1 with { Id = Guid.NewGuid(), LastOperationId = Guid.NewGuid() };
        Assert.Equal(GameSummaryWriteStatus.SummaryExists, await new GameSummaryRepository(NewContext()).CreateAsync(second));
    }

    [Fact]
    public async Task AVerification_NeverMakesTheSummaryStale()
    {
        var (game, ids) = await PartialQ4Async();
        await Service().SaveAsync(game, Guid.NewGuid(), null);

        Assert.Equal(CheckpointVerifyStatus.Verified, (await Checkpoints().VerifyAsync(game, ids[4], 1)).Status);
        var state = (await Service().GetAsync(game))!;

        Assert.Equal(GameSummaryStatus.UpToDate, state.Status);
        Assert.Equal(GameSummaryVerificationState.Verified, state.Verification[4].State);
    }
}
