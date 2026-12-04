using System.Data.Common;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.StretchReviews;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Tests.SqlServer;

// Saved stretch reviews against a real SQL Server (opt-in, see SqlServerTestDatabase):
// competing saves of one pair's draft, and the AddStretchReviewDrafts migration on
// existing data. The invariant: a save never overwrites a version it did not replace,
// and a pair never has two drafts. Each request gets its own DbContext.
[Collection(SqlServerCollection.Name)]
public sealed class StretchReviewSqlServerTests
{
    private static readonly GameFormat FourByTen = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    private static readonly StretchAnswers Mine = new() { Choices = ["turnovers"] };
    private static readonly StretchAnswers Theirs = new() { Choices = ["slow-back"], SlowBackWhen = "both" };

    private static StretchReviewService Service(CoachHoopsAIDbContext ctx) =>
        new(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx), new GameObservationRepository(ctx), new StretchReviewRepository(ctx));

    private static CheckpointEntry Entry(int period, int home, int away) => new()
    {
        Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.Zero },
        HomeScore = home,
        AwayScore = away
    };

    private static async Task<(Guid Game, Guid Q1, Guid Q3)> GameAsync(SqlServerTestDatabase db)
    {
        await using var ctx = db.NewContext();
        var session = await new GameSessionService(new GameSessionRepository(ctx)).CreateAsync(new GameSessionDetails
        {
            HomeTeamName = "Falcons",
            AwayTeamName = "Hawks",
            MyTeam = TeamSide.Away,
            GameDate = new DateOnly(2026, 11, 28),
            GameFormat = FourByTen
        });
        var checkpoints = new GameCheckpointService(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx));
        var q1 = await checkpoints.SaveAsync(session.Id, Entry(1, 18, 20), CheckpointSource.PeriodEnd);
        var q3 = await checkpoints.SaveAsync(session.Id, Entry(3, 55, 56), CheckpointSource.PeriodEnd);
        return (session.Id, q1.Checkpoint!.Id, q3.Checkpoint!.Id);
    }

    private static async Task<string> FingerprintAsync(SqlServerTestDatabase db, Guid game, Guid a, Guid b)
    {
        await using var ctx = db.NewContext();
        return (await Service(ctx).GetPairAsync(game, a, b)).Current!.Fingerprint!;
    }

    private static async Task<StretchReviewSaveResult> SaveAsync(SqlServerTestDatabase db, Guid game, Guid a, Guid b,
        StretchAnswers answers, int? expected, string fingerprint, Guid? op = null, params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        await using var ctx = db.NewContext(interceptors);
        return await Service(ctx).SaveAsync(game, a, b, new StretchReviewSave(op ?? Guid.NewGuid(), expected, fingerprint, answers));
    }

    private static async Task<StretchReviewDraft> StoredAsync(SqlServerTestDatabase db, Guid game, Guid a, Guid b)
    {
        await using var ctx = db.NewContext();
        return (await new StretchReviewRepository(ctx).GetAsync(game, StretchPair.Of(a, b)))!;
    }

    // The first command of a save's write transaction: the service's checks (draft
    // version, evidence) are done; the repository has not claimed anything yet. Once it
    // has, it holds the game's session row until commit, so another save of the same
    // game cannot commit in between - this is the last point where one can.
    private static bool IsWriteTransactionStart(DbCommand c) => c.Transaction != null;

    // Two coaches opened version 1. Mine has passed every check and is about to start
    // its write when theirs commits version 2. Mine must write nothing and report their
    // version (the conditional UPDATE's version predicate refuses it).
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateFromAnOldVersion_AfterAnotherSaveCommitted_WritesNothing(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var (game, q1, q3) = await GameAsync(db);
        var fingerprint = await FingerprintAsync(db, game, q1, q3);
        Assert.Equal(StretchReviewSaveStatus.Created, (await SaveAsync(db, game, q1, q3, new StretchAnswers { NotSure = true }, null, fingerprint)).Status);

        var pause = new PauseInterceptor(IsWriteTransactionStart, pauseAfterExecute: false);
        var mine = SaveAsync(db, game, q1, q3, Mine, expected: 1, fingerprint, null, pause);
        await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var theirs = await SaveAsync(db, game, q3, q1, Theirs, expected: 1, fingerprint).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(StretchReviewSaveStatus.Updated, theirs.Status);

        pause.Release.SetResult();
        var result = await mine;

        Assert.Equal(StretchReviewSaveStatus.DraftConflict, result.Status);
        Assert.Equal(2, result.Draft!.Version);
        Assert.Equal(["slow-back"], result.Draft.Answers.Choices);
        var stored = await StoredAsync(db, game, q1, q3);
        Assert.Equal(2, stored.Version);
        Assert.Equal(["slow-back"], stored.Answers.Choices);
    }

    // Two first saves of the same pair: mine is about to start its insert when theirs
    // commits. The unique (game, pair) index refuses mine; it reports their draft.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateRace_TheUniquePairIndexKeepsOneDraft(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var (game, q1, q3) = await GameAsync(db);
        var fingerprint = await FingerprintAsync(db, game, q1, q3);

        var pause = new PauseInterceptor(IsWriteTransactionStart, pauseAfterExecute: false);
        var mine = SaveAsync(db, game, q1, q3, Mine, expected: null, fingerprint, null, pause);
        await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var theirs = await SaveAsync(db, game, q3, q1, Theirs, expected: null, fingerprint).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(StretchReviewSaveStatus.Created, theirs.Status);

        pause.Release.SetResult();
        var result = await mine;

        Assert.Equal(StretchReviewSaveStatus.DraftConflict, result.Status);
        Assert.Equal(theirs.Draft!.Id, result.Draft!.Id);
        await using var ctx = db.NewContext();
        Assert.Equal(1, await ctx.StretchReviewDrafts.CountAsync(d => d.GameSessionId == game));
    }

    // Unforced races: two saves from the same version, and an original racing its own
    // retry. Exactly one write each time; never two drafts, never a lost newer save.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompetingSavesAndRetries_RepeatedRaces_OneWriteEachTime(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);

        for (var i = 0; i < 10; i++)
        {
            var (game, q1, q3) = await GameAsync(db);
            var fingerprint = await FingerprintAsync(db, game, q1, q3);

            // A first save racing its own retry (same operation id).
            var op = Guid.NewGuid();
            var original = Task.Run(() => SaveAsync(db, game, q1, q3, Mine, null, fingerprint, op));
            var retry = Task.Run(() => SaveAsync(db, game, q3, q1, Mine, null, fingerprint, op));
            var firsts = new[] { await original, await retry };
            Assert.Single(firsts, r => r.Status == StretchReviewSaveStatus.Created);
            Assert.Single(firsts, r => r.Status == StretchReviewSaveStatus.AlreadySaved);

            // Two different saves from version 1.
            var a = Task.Run(() => SaveAsync(db, game, q1, q3, Theirs, 1, fingerprint));
            var b = Task.Run(() => SaveAsync(db, game, q1, q3, new StretchAnswers { NotSure = true }, 1, fingerprint));
            var updates = new[] { await a, await b };
            var winner = Assert.Single(updates, r => r.Status == StretchReviewSaveStatus.Updated);
            var loser = Assert.Single(updates, r => r.Status == StretchReviewSaveStatus.DraftConflict);
            Assert.Equal(2, loser.Draft!.Version);
            Assert.True(loser.Draft.Answers.SameAs(winner.Draft!.Answers));

            var stored = await StoredAsync(db, game, q1, q3);
            Assert.Equal(2, stored.Version);
            Assert.True(stored.Answers.SameAs(winner.Draft.Answers));
        }
    }

    // AddStretchReviewDrafts on a database with staff-review data: existing games,
    // checkpoints and observations are untouched, and a draft can be saved and read.
    [SqlServerFact]
    public async Task Migration_OnExistingData_AddsDrafts_WithoutTouchingTheGame()
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot: false, migrateTo: "20261202190816_AddStaffReview");
        var (game, q1, q3) = await GameAsync(db);

        await using (var ctx = db.NewContext())
            await ctx.Database.MigrateAsync();

        await using var readCtx = db.NewContext();
        Assert.Empty(await readCtx.Database.GetPendingMigrationsAsync());
        Assert.Equal(2, await readCtx.GameCheckpoints.CountAsync(c => c.GameSessionId == game));

        var fingerprint = await FingerprintAsync(db, game, q1, q3);
        var created = await SaveAsync(db, game, q1, q3, Mine, null, fingerprint);
        Assert.Equal(StretchReviewSaveStatus.Created, created.Status);
        Assert.Equal(fingerprint, (await StoredAsync(db, game, q3, q1)).Evidence.Fingerprint());
    }
}
