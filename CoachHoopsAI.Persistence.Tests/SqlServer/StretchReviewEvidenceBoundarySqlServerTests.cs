using System.Data.Common;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.StretchReviews;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoachHoopsAI.Persistence.Tests.SqlServer;

// The save boundary of a stretch review draft against a real SQL Server (opt-in, see
// SqlServerTestDatabase): a change to the evidence - a checkpoint correction, a
// verification, a new staff observation, a deleted checkpoint, or a renamed team -
// committing while a save is between its evidence check and its write.
//
// The two must be ordered consistently:
//  - the evidence change commits first: the save is refused (EvidenceChanged, or
//    CheckpointMissing for a deleted checkpoint) and the draft is untouched;
//  - the save commits first: the evidence change waits for it, and the reopened draft
//    reports its evidence as stale.
// Never: the evidence change commits, and then the save commits against the evidence
// it replaced. Every case runs a first save (create) and a save of version 2 (update).
[Collection(SqlServerCollection.Name)]
public sealed class StretchReviewEvidenceBoundarySqlServerTests
{
    public enum EvidenceChange { Correction, Verification, Observation, Deletion, TeamRename }

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly GameFormat FourByTen = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };
    private static readonly StretchAnswers First = new() { NotSure = true };
    private static readonly StretchAnswers Mine = new() { Choices = ["turnovers"] };

    public static TheoryData<EvidenceChange, bool> Cases()
    {
        var data = new TheoryData<EvidenceChange, bool>();
        foreach (var change in Enum.GetValues<EvidenceChange>())
            foreach (var readCommittedSnapshot in new[] { false, true })
                data.Add(change, readCommittedSnapshot);
        return data;
    }

    // The evidence change commits while the save has passed the service's checks but
    // has not started its write transaction (it holds nothing yet). The save must see
    // the change and write nothing.
    [SqlServerTheory]
    [MemberData(nameof(Cases))]
    public async Task EvidenceChangeCommitsFirst_TheSaveIsRefused_AndTheDraftIsUntouched(EvidenceChange change, bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);

        foreach (var update in new[] { false, true })
        {
            var (game, q1, q3) = await GameAsync(db);
            var reviewed = await FingerprintAsync(db, game, q1, q3);
            var expected = update ? await SaveFirstVersionAsync(db, game, q1, q3, reviewed) : (int?)null;

            // The first command of the write transaction (or, without one, the write).
            var pause = new PauseInterceptor(c => c.Transaction != null || IsDraftWrite(c), pauseAfterExecute: false);
            var save = SaveAsync(db, game, q1, q3, Mine, expected, reviewed, pause);
            StretchReviewSaveResult result;
            try
            {
                await pause.Reached.Task.WaitAsync(Timeout);
                await ChangeAsync(db, change, game, q3).WaitAsync(Timeout);
            }
            finally
            {
                pause.Release.TrySetResult();
            }
            result = await save.WaitAsync(Timeout);

            if (change == EvidenceChange.Deletion)
            {
                Assert.Equal(StretchReviewSaveStatus.CheckpointMissing, result.Status);
                Assert.Equal([q3], result.Current!.MissingCheckpointIds);
            }
            else
            {
                Assert.Equal(StretchReviewSaveStatus.EvidenceChanged, result.Status);
                Assert.NotEqual(reviewed, result.Current!.Fingerprint);
            }

            var stored = await StoredAsync(db, game, q1, q3);
            if (!update)
            {
                Assert.Null(stored);
            }
            else
            {
                Assert.NotNull(stored);
                Assert.Equal(1, stored.Version);
                Assert.True(stored.Answers.SameAs(First));
                Assert.Equal(reviewed, stored.EvidenceFingerprint);
            }
        }
    }

    // The save has passed every check and is about to write when the evidence change
    // starts. The change must wait for the save to commit (it is seen blocked by the
    // save's session, not just slow); the save then succeeds with the evidence the
    // coach reviewed, and the reopened draft reports that evidence as stale.
    [SqlServerTheory]
    [MemberData(nameof(Cases))]
    public async Task SaveCommitsFirst_TheEvidenceChangeWaits_AndTheReopenedDraftIsStale(EvidenceChange change, bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);

        foreach (var update in new[] { false, true })
        {
            var (game, q1, q3) = await GameAsync(db);
            var reviewed = await FingerprintAsync(db, game, q1, q3);
            var expected = update ? await SaveFirstVersionAsync(db, game, q1, q3, reviewed) : (int?)null;

            var pause = new PauseInterceptor(IsDraftWrite, pauseAfterExecute: false);
            var save = SaveAsync(db, game, q1, q3, Mine, expected, reviewed, pause);
            Task changing;
            try
            {
                await pause.Reached.Task.WaitAsync(Timeout);
                changing = Task.Run(() => ChangeAsync(db, change, game, q3));

                var first = await Task.WhenAny(changing, WaitUntilARequestIsBlockedAsync(db));
                if (first == changing)
                    await changing; // surface a failure of the change itself
                Assert.True(first != changing,
                    $"The {change} committed while the save was between its evidence check and its write ({(update ? "update" : "create")}).");
                Assert.False(changing.IsCompleted);
            }
            finally
            {
                pause.Release.TrySetResult();
            }

            var result = await save.WaitAsync(Timeout);
            Assert.Equal(update ? StretchReviewSaveStatus.Updated : StretchReviewSaveStatus.Created, result.Status);
            Assert.Equal(reviewed, result.Draft!.EvidenceFingerprint);

            await changing.WaitAsync(Timeout);

            await using var ctx = db.NewContext();
            var reopened = await Service(ctx).GetPairAsync(game, q3, q1);
            Assert.Equal(StretchReviewPairStatus.Found, reopened.Status);
            Assert.Equal(update ? 2 : 1, reopened.Saved!.Version);
            Assert.True(reopened.Saved.Answers.SameAs(Mine.Normalized()));
            Assert.Equal(reviewed, reopened.Saved.EvidenceFingerprint);
            Assert.Equal(reviewed, reopened.Saved.Evidence.Fingerprint());
            Assert.Equal(
                change == EvidenceChange.Deletion ? StretchEvidenceStatus.CheckpointMissing : StretchEvidenceStatus.Changed,
                reopened.Current!.StatusOf(reopened.Saved));
        }
    }

    // ----- helpers

    private static StretchReviewService Service(CoachHoopsAIDbContext ctx) =>
        new(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx), new GameObservationRepository(ctx), new StretchReviewRepository(ctx));

    private static bool IsDraftWrite(DbCommand c) =>
        c.CommandText.Contains("[StretchReviewDrafts]", StringComparison.Ordinal)
        && (c.CommandText.Contains("INSERT", StringComparison.Ordinal) || c.CommandText.Contains("UPDATE", StringComparison.Ordinal));

    private static GameSessionDetails Details(string home) => new()
    {
        HomeTeamName = home,
        AwayTeamName = "Hawks",
        MyTeam = TeamSide.Away,
        GameDate = new DateOnly(2026, 11, 28),
        GameFormat = FourByTen
    };

    private static CheckpointEntry Entry(int period, int home, int away) => new()
    {
        Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.Zero },
        HomeScore = home,
        AwayScore = away
    };

    private static async Task<(Guid Game, Guid Q1, Guid Q3)> GameAsync(SqlServerTestDatabase db)
    {
        await using var ctx = db.NewContext();
        var session = await new GameSessionService(new GameSessionRepository(ctx)).CreateAsync(Details("Falcons"));
        var checkpoints = new GameCheckpointService(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx));
        var q1 = await checkpoints.SaveAsync(session.Id, Entry(1, 18, 20), CheckpointSource.PeriodEnd);
        var q3 = await checkpoints.SaveAsync(session.Id, Entry(3, 55, 56), CheckpointSource.PeriodEnd);
        await new GameObservationService(new GameSessionRepository(ctx), new GameObservationRepository(ctx))
            .AddAsync(session.Id, Guid.NewGuid(), "Jon", "We kept fouling their shooters.");
        return (session.Id, q1.Checkpoint!.Id, q3.Checkpoint!.Id);
    }

    private static async Task<string> FingerprintAsync(SqlServerTestDatabase db, Guid game, Guid a, Guid b)
    {
        await using var ctx = db.NewContext();
        return (await Service(ctx).GetPairAsync(game, a, b)).Current!.Fingerprint!;
    }

    private static async Task<int> SaveFirstVersionAsync(SqlServerTestDatabase db, Guid game, Guid a, Guid b, string fingerprint)
    {
        var created = await SaveAsync(db, game, a, b, First, null, fingerprint);
        Assert.Equal(StretchReviewSaveStatus.Created, created.Status);
        return created.Draft!.Version;
    }

    private static async Task<StretchReviewSaveResult> SaveAsync(SqlServerTestDatabase db, Guid game, Guid a, Guid b,
        StretchAnswers answers, int? expected, string fingerprint, params IInterceptor[] interceptors)
    {
        await using var ctx = db.NewContext(interceptors);
        return await Service(ctx).SaveAsync(game, a, b, new StretchReviewSave(Guid.NewGuid(), expected, fingerprint, answers));
    }

    private static async Task<StretchReviewDraft?> StoredAsync(SqlServerTestDatabase db, Guid game, Guid a, Guid b)
    {
        await using var ctx = db.NewContext();
        return await new StretchReviewRepository(ctx).GetAsync(game, StretchPair.Of(a, b));
    }

    // Commits one change to the evidence of the pair (Q1, Q3), through the app's own
    // services - except the deletion, which the app has no path for (a row removed
    // outside the app).
    private static async Task ChangeAsync(SqlServerTestDatabase db, EvidenceChange change, Guid game, Guid q3)
    {
        await using var ctx = db.NewContext();
        var checkpoints = new GameCheckpointService(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx));
        switch (change)
        {
            case EvidenceChange.Correction:
                Assert.Equal(CheckpointSaveStatus.Corrected, (await checkpoints.CorrectAsync(game, q3, 1, Entry(3, 55, 58))).Status);
                break;
            case EvidenceChange.Verification:
                Assert.Equal(CheckpointVerifyStatus.Verified, (await checkpoints.VerifyAsync(game, q3, 1)).Status);
                break;
            case EvidenceChange.Observation:
                var observations = new GameObservationService(new GameSessionRepository(ctx), new GameObservationRepository(ctx));
                Assert.Equal(ObservationAddStatus.Added, (await observations.AddAsync(game, Guid.NewGuid(), "Maria", "Box out!")).Status);
                break;
            case EvidenceChange.Deletion:
                await db.ExecuteAsync($"DELETE FROM [GameCheckpoints] WHERE [Id] = '{q3}'");
                break;
            case EvidenceChange.TeamRename:
                var renamed = await new GameSessionService(new GameSessionRepository(ctx)).UpdateAsync(game, Details("Eagles"));
                Assert.Equal(GameSessionUpdateStatus.Updated, renamed.Status);
                break;
        }
    }

    // Completes once some request in the test database is waiting on another session's
    // lock: proof that a writer is blocked, not merely slow.
    private static async Task WaitUntilARequestIsBlockedAsync(SqlServerTestDatabase db)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            var blocked = (int)(await db.ScalarAsync(
                "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id > 0"))!;
            if (blocked > 0)
                return;
            await Task.Delay(25);
        }
        throw new TimeoutException("No request was seen waiting on a lock.");
    }
}
