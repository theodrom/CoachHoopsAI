using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.StretchReviews;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Tests.Repositories;

// Saved stretch reviews against the real EF model on in-memory SQLite. Every call uses
// a fresh DbContext, so drafts round-trip through the database (as for the next coach
// opening one). Racing saves are covered on SQL Server in
// SqlServer/StretchReviewSqlServerTests.
public sealed class StretchReviewRepositoryTests : IDisposable
{
    private static readonly GameFormat Fiba = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<CoachHoopsAIDbContext> _options;

    public StretchReviewRepositoryTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<CoachHoopsAIDbContext>().UseSqlite(_connection).Options;

        using var db = new CoachHoopsAIDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private CoachHoopsAIDbContext NewContext() => new(_options);
    private StretchReviewRepository Drafts() => new(NewContext());

    private StretchReviewService Service()
    {
        var ctx = NewContext();
        return new StretchReviewService(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx),
            new GameObservationRepository(ctx), new StretchReviewRepository(ctx));
    }

    private GameCheckpointService Checkpoints()
    {
        var ctx = NewContext();
        return new GameCheckpointService(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx));
    }

    private async Task<(Guid Game, Guid Q1, Guid Q3)> GameAsync()
    {
        var session = await new GameSessionService(new GameSessionRepository(NewContext())).CreateAsync(new GameSessionDetails
        {
            HomeTeamName = "Falcons",
            AwayTeamName = "Hawks",
            MyTeam = TeamSide.Away,
            GameDate = new DateOnly(2026, 11, 28),
            GameFormat = Fiba
        });
        var q1 = await Checkpoints().SaveAsync(session.Id, Entry(1, 18, 20), CheckpointSource.PeriodEnd);
        var q3 = await Checkpoints().SaveAsync(session.Id, Entry(3, 55, 56), CheckpointSource.PeriodEnd);
        await new GameObservationService(new GameSessionRepository(NewContext()), new GameObservationRepository(NewContext()))
            .AddAsync(session.Id, Guid.NewGuid(), "Maria (head coach)", "Their press rattled our guards.");
        return (session.Id, q1.Checkpoint!.Id, q3.Checkpoint!.Id);
    }

    private static CheckpointEntry Entry(int period, int home, int away) => new()
    {
        Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.Zero },
        HomeScore = home,
        AwayScore = away
    };

    private async Task<StretchReviewSaveResult> SaveAsync(Guid game, Guid a, Guid b, StretchAnswers answers, int? expected, Guid? op = null)
    {
        var current = (await Service().GetPairAsync(game, a, b)).Current!;
        return await Service().SaveAsync(game, a, b, new StretchReviewSave(op ?? Guid.NewGuid(), expected, current.Fingerprint!, answers));
    }

    [Fact]
    public async Task SavedDraft_RoundTrips_WithItsEvidenceAndAnswers_InEitherOrder()
    {
        var (game, q1, q3) = await GameAsync();
        var answers = new StretchAnswers { Choices = ["slow-back", "turnovers"], SlowBackWhen = "after-shots", Other = "their press", NotSure = true };
        var saved = (await SaveAsync(game, q3, q1, answers, null)).Draft!;

        var loaded = (await Drafts().GetAsync(game, StretchPair.Of(q1, q3)))!;

        Assert.Equal(saved.Id, loaded.Id);
        Assert.Equal(1, loaded.Version);
        Assert.True(loaded.Answers.SameAs(answers));
        Assert.Equal(saved.EvidenceFingerprint, loaded.EvidenceFingerprint);
        // The stored evidence reproduces its fingerprint exactly (timestamps included).
        Assert.Equal(loaded.EvidenceFingerprint, loaded.Evidence.Fingerprint());
        Assert.Equal(q1, loaded.Evidence.From.Id);
        Assert.Equal(TeamSide.Away, loaded.Evidence.Game.MyTeam);
        Assert.Equal(CheckpointVerificationStatus.NotVerified, loaded.Evidence.To.VerificationStatus);
        Assert.Equal("Maria (head coach)", Assert.Single(loaded.Evidence.Observations).AuthorName);
        Assert.Equal(DateTimeKind.Utc, loaded.SavedUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, loaded.Evidence.Observations[0].CreatedUtc.Kind);
    }

    [Fact]
    public async Task Snapshots_StoreEnumsByName()
    {
        var (game, q1, q3) = await GameAsync();
        await SaveAsync(game, q1, q3, new StretchAnswers { Skipped = true }, null);

        await using var ctx = NewContext();
        var row = await ctx.StretchReviewDrafts.AsNoTracking().SingleAsync();
        Assert.Contains("\"myTeam\":\"Away\"", row.EvidenceJson);
        Assert.Contains("\"verificationStatus\":\"NotVerified\"", row.EvidenceJson);
        Assert.Contains("\"skipped\":true", row.AnswersJson);
        Assert.Equal(64, row.EvidenceFingerprint.Length);
    }

    [Fact]
    public async Task SecondCreate_ForThePair_IsPairExists()
    {
        var (game, q1, q3) = await GameAsync();
        var saved = (await SaveAsync(game, q1, q3, new StretchAnswers { NotSure = true }, null)).Draft!;

        var duplicate = saved with { Id = Guid.NewGuid(), LastOperationId = Guid.NewGuid() };
        Assert.Equal(StretchReviewWriteStatus.PairExists, await Drafts().CreateAsync(duplicate));
        await using var ctx = NewContext();
        Assert.Equal(1, await ctx.StretchReviewDrafts.CountAsync());
    }

    [Fact]
    public async Task Update_WritesOnlyFromTheExpectedVersion_AndKeepsIdentity()
    {
        var (game, q1, q3) = await GameAsync();
        var v1 = (await SaveAsync(game, q1, q3, new StretchAnswers { NotSure = true }, null)).Draft!;
        var v2 = v1 with { Version = 2, Answers = new StretchAnswers { Choices = ["turnovers"] }, SavedUtc = v1.SavedUtc.AddMinutes(1), LastOperationId = Guid.NewGuid() };

        Assert.Equal(StretchReviewWriteStatus.Written, await Drafts().UpdateAsync(v2, expectedVersion: 1));
        Assert.Equal(StretchReviewWriteStatus.VersionChanged, await Drafts().UpdateAsync(v2 with { Version = 2 }, expectedVersion: 1));

        var stored = (await Drafts().GetAsync(game, StretchPair.Of(q1, q3)))!;
        Assert.Equal(2, stored.Version);
        Assert.Equal(["turnovers"], stored.Answers.Choices);
        Assert.Equal(v1.Id, stored.Id);
        Assert.Equal(v1.CreatedUtc, stored.CreatedUtc);
        Assert.Equal(v2.LastOperationId, stored.LastOperationId);
    }

    [Fact]
    public async Task List_IsMostRecentlySavedFirst()
    {
        var (game, q1, q3) = await GameAsync();
        var q2 = (await Checkpoints().SaveAsync(game, Entry(2, 36, 39), CheckpointSource.PeriodEnd)).Checkpoint!.Id;
        await SaveAsync(game, q1, q3, new StretchAnswers { NotSure = true }, null);
        await Task.Delay(20);
        await SaveAsync(game, q1, q2, new StretchAnswers { NotSure = true }, null);

        var listed = await Drafts().ListAsync(game);
        Assert.Equal([StretchPair.Of(q1, q2), StretchPair.Of(q1, q3)], listed.Select(d => d.Pair));
    }

    [Fact]
    public async Task Draft_OutlivesADeletedCheckpoint_AndStaysReadable()
    {
        var (game, q1, q3) = await GameAsync();
        await SaveAsync(game, q1, q3, new StretchAnswers { Choices = ["turnovers"] }, null);

        // There is no checkpoint delete in the app; remove the row directly.
        await using (var ctx = NewContext())
            await ctx.GameCheckpoints.Where(c => c.Id == q3).ExecuteDeleteAsync();

        var pair = await Service().GetPairAsync(game, q1, q3);
        Assert.Equal(StretchReviewPairStatus.Found, pair.Status);
        Assert.Equal(55, pair.Saved!.Evidence.To.HomeScore);
        Assert.Equal([q3], pair.Current!.MissingCheckpointIds);
        Assert.Equal(StretchEvidenceStatus.CheckpointMissing, Assert.Single((await Service().ListAsync(game))!).Status);
    }

    [Fact]
    public async Task CorrectionAfterSave_ShowsAsChanged_AndTheSavedEvidenceStaysAsSaved()
    {
        var (game, q1, q3) = await GameAsync();
        await SaveAsync(game, q1, q3, new StretchAnswers { Choices = ["turnovers"] }, null);

        var corrected = await Checkpoints().CorrectAsync(game, q3, 1, Entry(3, 55, 58));
        Assert.Equal(CheckpointSaveStatus.Corrected, corrected.Status);

        var pair = await Service().GetPairAsync(game, q1, q3);
        Assert.Equal(StretchEvidenceStatus.Changed, pair.Current!.StatusOf(pair.Saved!));
        Assert.Equal(56, pair.Saved!.Evidence.To.AwayScore);
        Assert.Equal(1, pair.Saved.Evidence.To.Revision);
        Assert.Equal(58, pair.Current.Evidence!.To.AwayScore);
        Assert.Equal(2, pair.Current.Evidence.To.Revision);
    }

    [Fact]
    public async Task DeletingTheGame_DeletesItsDrafts()
    {
        var (game, q1, q3) = await GameAsync();
        await SaveAsync(game, q1, q3, new StretchAnswers { NotSure = true }, null);

        await using var ctx = NewContext();
        await ctx.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");
        await ctx.GameSessions.Where(s => s.Id == game).ExecuteDeleteAsync();
        Assert.Equal(0, await ctx.StretchReviewDrafts.CountAsync());
    }
}
