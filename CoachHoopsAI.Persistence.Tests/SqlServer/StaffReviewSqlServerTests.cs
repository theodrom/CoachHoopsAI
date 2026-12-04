using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Tests.SqlServer;

// Staff review against a real SQL Server (opt-in, see SqlServerTestDatabase): a staff
// verification racing a correction of the same checkpoint, and the AddStaffReview
// migration on existing M4C data. The invariant: a correction can never leave an
// earlier verification looking current, and a verification can never attach to data
// committed after the staff member loaded it. Each request gets its own DbContext.
[Collection(SqlServerCollection.Name)]
public sealed class StaffReviewSqlServerTests
{
    private static readonly GameFormat FourByTen = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    private static CheckpointEntry Entry(int minutes, int home, int away) => new()
    {
        Timing = new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(minutes) },
        HomeScore = home,
        AwayScore = away
    };

    private static GameCheckpointService CheckpointService(CoachHoopsAIDbContext ctx) =>
        new(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx));

    private static async Task<(Guid Session, Guid Checkpoint)> GameWithCheckpointAsync(SqlServerTestDatabase db)
    {
        await using var ctx = db.NewContext();
        var session = await new GameSessionService(new GameSessionRepository(ctx)).CreateAsync(new GameSessionDetails
        {
            HomeTeamName = "Falcons",
            AwayTeamName = "Hawks",
            MyTeam = TeamSide.Away,
            GameDate = new DateOnly(2026, 11, 20),
            GameFormat = FourByTen
        });
        var saved = await CheckpointService(ctx).SaveAsync(session.Id, Entry(6, 50, 40), CheckpointSource.Manual);
        return (session.Id, saved.Checkpoint!.Id);
    }

    private static async Task<GameCheckpoint> LoadAsync(SqlServerTestDatabase db, Guid session, Guid checkpoint)
    {
        await using var ctx = db.NewContext();
        return (await new GameCheckpointRepository(ctx).GetAsync(session, checkpoint))!;
    }

    // The correction has updated the row (revision 2) but not committed when the
    // verification of revision 1 arrives. The verification must wait, then find
    // that revision 1 is no longer current and verify nothing.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CorrectionInFlight_VerificationOfTheOldRevisionWaits_ThenVerifiesNothing(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var (session, checkpoint) = await GameWithCheckpointAsync(db);

        var pause = new PauseInterceptor(PauseInterceptor.IsCheckpointCorrectionUpdate, pauseAfterExecute: true);
        await using var correctCtx = db.NewContext(pause);
        await using var verifyCtx = db.NewContext();

        var correct = CheckpointService(correctCtx).CorrectAsync(session, checkpoint, 1, Entry(6, 50, 42));
        await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var verify = CheckpointService(verifyCtx).VerifyAsync(session, checkpoint, revision: 1);
        await Task.Delay(1500);
        Assert.False(verify.IsCompleted, "The verification should wait for the in-flight correction.");

        pause.Release.SetResult();

        Assert.Equal(CheckpointSaveStatus.Corrected, (await correct).Status);
        var verified = await verify;
        Assert.Equal(CheckpointVerifyStatus.RevisionChanged, verified.Status);
        Assert.Equal(2, verified.Checkpoint!.Revision);

        var stored = await LoadAsync(db, session, checkpoint);
        Assert.Equal(2, stored.Revision);
        Assert.Equal(42, stored.Entry.AwayScore);
        Assert.Equal(CheckpointVerificationStatus.NotVerified, stored.VerificationStatus);
    }

    // The correction has read revision 1 and is about to write; a verification of
    // revision 1 commits in between. The correction must still commit, and the
    // checkpoint must read as changed since verified - never as verified.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerificationCommitsBetweenCorrectionReadAndWrite_CheckpointIsChangedSinceVerified(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var (session, checkpoint) = await GameWithCheckpointAsync(db);

        var pause = new PauseInterceptor(PauseInterceptor.IsCheckpointCorrectionUpdate, pauseAfterExecute: false);
        await using var correctCtx = db.NewContext(pause);

        var correct = CheckpointService(correctCtx).CorrectAsync(session, checkpoint, 1, Entry(6, 50, 43));
        await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // The repository write itself: the service's own reads would wait on the
        // correction's lock of the session row under READ_COMMITTED_SNAPSHOT off.
        await using (var verifyCtx = db.NewContext())
        {
            var written = await new GameCheckpointRepository(verifyCtx)
                .VerifyAsync(session, checkpoint, new CheckpointVerification { Revision = 1, VerifiedUtc = DateTime.UtcNow })
                .WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(CheckpointVerifyWriteStatus.Written, written);
        }

        pause.Release.SetResult();
        Assert.Equal(CheckpointSaveStatus.Corrected, (await correct).Status);

        var stored = await LoadAsync(db, session, checkpoint);
        Assert.Equal(2, stored.Revision);
        Assert.Equal(43, stored.Entry.AwayScore);
        Assert.Equal(1, stored.Verification!.Revision);
        Assert.Equal(CheckpointVerificationStatus.ChangedSinceVerified, stored.VerificationStatus);
    }

    // Unforced races: whichever wins, a verification of revision 1 racing a correction
    // to revision 2 can never leave the checkpoint reading as verified.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerificationVersusCorrection_RepeatedRaces_NeverLeaveStaleDataVerified(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);

        for (var i = 0; i < 20; i++)
        {
            var (session, checkpoint) = await GameWithCheckpointAsync(db);

            await using var correctCtx = db.NewContext();
            await using var verifyCtx = db.NewContext();
            var correct = Task.Run(() => CheckpointService(correctCtx).CorrectAsync(session, checkpoint, 1, Entry(6, 50, 44)));
            var verify = Task.Run(() => CheckpointService(verifyCtx).VerifyAsync(session, checkpoint, revision: 1));
            var (corrected, verified) = (await correct, await verify);

            Assert.Equal(CheckpointSaveStatus.Corrected, corrected.Status);
            var stored = await LoadAsync(db, session, checkpoint);
            Assert.Equal(2, stored.Revision);
            Assert.NotEqual(CheckpointVerificationStatus.Verified, stored.VerificationStatus);
            Assert.Equal(
                verified.Status == CheckpointVerifyStatus.Verified
                    ? CheckpointVerificationStatus.ChangedSinceVerified
                    : CheckpointVerificationStatus.NotVerified,
                stored.VerificationStatus);
        }
    }

    // Two coaches opened revision 1 and save different corrections at the same time.
    // Exactly one is saved as revision 2; the other is a RevisionConflict carrying the
    // winner's data, and it is never replayed on top of it.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CorrectionVersusCorrection_RepeatedRaces_OneWins_TheOtherIsAConflict(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);

        for (var i = 0; i < 20; i++)
        {
            var (session, checkpoint) = await GameWithCheckpointAsync(db);

            await using var aCtx = db.NewContext();
            await using var bCtx = db.NewContext();
            var a = Task.Run(() => CheckpointService(aCtx).CorrectAsync(session, checkpoint, 1, Entry(6, 51, 40)));
            var b = Task.Run(() => CheckpointService(bCtx).CorrectAsync(session, checkpoint, 1, Entry(6, 50, 41)));
            var results = new[] { await a, await b };

            var winner = Assert.Single(results, r => r.Status == CheckpointSaveStatus.Corrected);
            var loser = Assert.Single(results, r => r.Status == CheckpointSaveStatus.RevisionConflict);
            Assert.Equal(2, loser.Checkpoint!.Revision);
            Assert.Equal(winner.Checkpoint!.Entry, loser.Checkpoint.Entry);

            var stored = await LoadAsync(db, session, checkpoint);
            Assert.Equal(2, stored.Revision);
            Assert.Equal(winner.Checkpoint.Entry, stored.Entry);
        }
    }

    // Two attempts of one observation submission (same operation id) arrive at the
    // same time, e.g. a retry while the first request is still in flight. The unique
    // (game, operation id) index keeps exactly one row; both get that observation.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ObservationRetry_RacingTheOriginal_StoresExactlyOne(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var (session, _) = await GameWithCheckpointAsync(db);

        for (var i = 0; i < 20; i++)
        {
            var operationId = Guid.NewGuid();
            await using var aCtx = db.NewContext();
            await using var bCtx = db.NewContext();
            var a = Task.Run(() => new GameObservationService(new GameSessionRepository(aCtx), new GameObservationRepository(aCtx))
                .AddAsync(session, operationId, "Maria", $"Observation {i}"));
            var b = Task.Run(() => new GameObservationService(new GameSessionRepository(bCtx), new GameObservationRepository(bCtx))
                .AddAsync(session, operationId, "Maria", $"Observation {i}"));
            var results = new[] { await a, await b };

            Assert.Single(results, r => r.Status == ObservationAddStatus.Added);
            Assert.Single(results, r => r.Status == ObservationAddStatus.AlreadyAdded);
            Assert.Equal(results[0].Observation!.Id, results[1].Observation!.Id);
        }

        await using var readCtx = db.NewContext();
        var stored = await new GameObservationRepository(readCtx).ListAsync(session);
        Assert.Equal(20, stored.Count);
        Assert.Equal(20, stored.Select(o => o.OperationId).Distinct().Count());
    }

    // AddStaffReview on a database with M4C data: existing checkpoints become revision
    // 1, not verified, and the game stays reviewable - its review and comparison work
    // before any staff verification, and it can then be verified and observed.
    [SqlServerFact]
    public async Task Migration_ExistingCheckpointsAreRevisionOne_NotVerified_AndReviewable()
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot: false, migrateTo: "20261120191818_AddGameCheckpoints");
        var session = Guid.NewGuid();
        var (q3At6, q3At4) = (Guid.NewGuid(), Guid.NewGuid());
        await db.ExecuteAsync(
            "INSERT INTO GameSessions (Id, CreatedUtc, UpdatedUtc, HomeTeamName, AwayTeamName, MyTeamSide, GameDate, " +
            "RegulationPeriods, RegulationPeriodMinutes, OvertimePeriodMinutes, NeutralSite, Officials, PeriodEndCaptureEnabled, FormatLocked) " +
            $"VALUES ('{session}', SYSUTCDATETIME(), SYSUTCDATETIME(), 'Falcons', 'Hawks', 'Away', '2026-11-20', 4, 10, 5, 'Unknown', '[]', 1, 1);" +
            "INSERT INTO GameCheckpoints (Id, GameSessionId, Period, ClockRemainingSeconds, HomeScore, AwayScore, Source, CreatedUtc, CorrectedUtc) VALUES " +
            $"('{q3At6}', '{session}', 3, 360, 50, 40, 'Manual', SYSUTCDATETIME(), NULL), " +
            $"('{q3At4}', '{session}', 3, 240, 52, 52, 'Manual', SYSUTCDATETIME(), SYSUTCDATETIME());");

        await using (var ctx = db.NewContext())
            await ctx.Database.MigrateAsync();

        await using var readCtx = db.NewContext();
        Assert.Empty(await readCtx.Database.GetPendingMigrationsAsync());

        var review = await new GameReviewService(new GameSessionRepository(readCtx), new GameCheckpointRepository(readCtx)).GetAsync(session);
        Assert.NotNull(review);
        Assert.Equal(2, review!.Timeline.Count);
        Assert.All(review.Timeline, t =>
        {
            Assert.Equal(1, t.Checkpoint.Revision);
            Assert.Equal(CheckpointVerificationStatus.NotVerified, t.Checkpoint.VerificationStatus);
        });
        Assert.Equal(2, review.Verification.NotVerified);

        // The M4C acceptance comparison still works before any verification.
        var comparison = await new GameReviewService(new GameSessionRepository(readCtx), new GameCheckpointRepository(readCtx))
            .CompareAsync(session, q3At4, q3At6);
        Assert.Equal(CheckpointComparisonStatus.Compared, comparison.Status);
        Assert.Equal(10, comparison.Comparison!.MyTeamMarginChange);

        await using var writeCtx = db.NewContext();
        Assert.Equal(CheckpointVerifyStatus.Verified, (await CheckpointService(writeCtx).VerifyAsync(session, q3At6, 1)).Status);
        var observations = new GameObservationService(new GameSessionRepository(writeCtx), new GameObservationRepository(writeCtx));
        Assert.Equal(ObservationAddStatus.Added, (await observations.AddAsync(session, Guid.NewGuid(), "Maria", "Zone defence turned it.")).Status);
        Assert.Single((await observations.ListAsync(session))!);
    }
}
