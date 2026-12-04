using System.Data.Common;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.GameSummaries;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoachHoopsAI.Persistence.Tests.SqlServer;

// The save boundary of a game summary against a real SQL Server (opt-in, see
// SqlServerTestDatabase), with READ_COMMITTED_SNAPSHOT off and on.
//
// A summary save claims only the game's session row, then re-reads and compares the
// evidence inside its transaction. Every supported change to the evidence - a checkpoint
// correction, a new checkpoint, a team rename - takes that row before it commits, so the
// two are always ordered:
//  - the change commits first: the save's write sees it, writes nothing, and the save
//    starts again from the new data (the saved summary includes the change);
//  - the save holds the row first: the change waits for it, and the reopened summary is
//    reported as stale.
// Verification is not evidence and its write takes no session row: it is never refused
// because of a save and never makes the summary stale. (With READ_COMMITTED_SNAPSHOT off,
// the verify service's read of the session row waits for an in-flight save.)
[Collection(SqlServerCollection.Name)]
public sealed class GameSummarySqlServerTests
{
    public enum EvidenceChange { Correction, NewCheckpoint, TeamRename }

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly GameFormat FourByTen = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    public static TheoryData<EvidenceChange, bool> Cases()
    {
        var data = new TheoryData<EvidenceChange, bool>();
        foreach (var change in Enum.GetValues<EvidenceChange>())
            foreach (var readCommittedSnapshot in new[] { false, true })
                data.Add(change, readCommittedSnapshot);
        return data;
    }

    public static TheoryData<bool> Snapshot() => new() { false, true };

    // The change commits while the save has read the data but not started its write
    // transaction. The write must refuse the old evidence; the save then writes the new.
    [SqlServerTheory]
    [MemberData(nameof(Cases))]
    public async Task ChangeCommitsBeforeTheWrite_TheSaveUsesTheChangedData(EvidenceChange change, bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);

        foreach (var refresh in new[] { false, true })
        {
            var game = await GameAsync(db);
            var expected = refresh ? await RefreshableVersionAsync(db, game) : (int?)null;

            // The first command of the write transaction: the session-row claim.
            var pause = new PauseInterceptor(c => c.Transaction != null, pauseAfterExecute: false);
            var save = SaveAsync(db, game.Id, expected, interceptors: pause);
            try
            {
                await pause.Reached.Task.WaitAsync(Timeout);
                await ChangeAsync(db, change, game).WaitAsync(Timeout);
            }
            finally
            {
                pause.Release.TrySetResult();
            }
            var result = await save.WaitAsync(Timeout);

            Assert.Equal(refresh ? GameSummarySaveStatus.Updated : GameSummarySaveStatus.Created, result.Status);
            var state = await StateAsync(db, game.Id);
            Assert.Equal(GameSummaryStatus.UpToDate, state.Status);
            Assert.Equal(result.Summary!.EvidenceFingerprint, state.Saved!.EvidenceFingerprint);
            AssertIncludes(change, state.Saved.Evidence, game);
        }
    }

    // The save holds the session row (its claim has executed, the transaction is open)
    // when the change starts. The change must wait - seen blocked by the save, not just
    // slow - and commit after it; the reopened summary is then stale.
    [SqlServerTheory]
    [MemberData(nameof(Cases))]
    public async Task SaveHoldsTheSessionRow_TheChangeWaits_AndTheSummaryIsThenStale(EvidenceChange change, bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);

        foreach (var refresh in new[] { false, true })
        {
            var game = await GameAsync(db);
            var expected = refresh ? await RefreshableVersionAsync(db, game) : (int?)null;

            var pause = new PauseInterceptor(c => c.Transaction != null, pauseAfterExecute: true);
            var save = SaveAsync(db, game.Id, expected, interceptors: pause);
            Task changing;
            try
            {
                await pause.Reached.Task.WaitAsync(Timeout);
                changing = Task.Run(() => ChangeAsync(db, change, game));

                var first = await Task.WhenAny(changing, WaitUntilARequestIsBlockedAsync(db));
                if (first == changing)
                    await changing; // surface a failure of the change itself
                Assert.True(first != changing, $"The {change} committed while the summary save held the session row.");
                Assert.False(changing.IsCompleted);
            }
            finally
            {
                pause.Release.TrySetResult();
            }

            var result = await save.WaitAsync(Timeout);
            Assert.Equal(refresh ? GameSummarySaveStatus.Updated : GameSummarySaveStatus.Created, result.Status);
            await changing.WaitAsync(Timeout);

            var state = await StateAsync(db, game.Id);
            Assert.Equal(GameSummaryStatus.DataChanged, state.Status);
            Assert.Equal(result.Summary!.EvidenceFingerprint, state.Saved!.EvidenceFingerprint);
            Assert.NotEmpty(state.ChangesSinceSaved);
        }
    }

    // A verification while a save holds the session row does not change the evidence:
    // the save succeeds, the summary is up to date, and the current verification shows the
    // checkpoint verified. The verification write locks only its checkpoint row, but the
    // verify service first reads the game's session row: with READ_COMMITTED_SNAPSHOT on
    // that read is not blocked and the verification commits during the save; with it off,
    // the read waits for the save to commit and the verification then succeeds (delayed,
    // never refused).
    [SqlServerTheory]
    [MemberData(nameof(Snapshot))]
    public async Task VerificationDuringASave_NeverMakesTheSummaryStale(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var game = await GameAsync(db);

        var pause = new PauseInterceptor(c => c.Transaction != null, pauseAfterExecute: true);
        var save = SaveAsync(db, game.Id, null, interceptors: pause);
        Task<CheckpointVerifyResult> verifying;
        try
        {
            await pause.Reached.Task.WaitAsync(Timeout);
            verifying = Task.Run(async () =>
            {
                await using var ctx = db.NewContext();
                return await Checkpoints(ctx).VerifyAsync(game.Id, game.Q3At5, 1);
            });

            if (readCommittedSnapshot)
            {
                Assert.Equal(CheckpointVerifyStatus.Verified, (await verifying.WaitAsync(Timeout)).Status);
            }
            else
            {
                await WaitUntilARequestIsBlockedAsync(db);
                Assert.False(verifying.IsCompleted);
            }
        }
        finally
        {
            pause.Release.TrySetResult();
        }

        Assert.Equal(GameSummarySaveStatus.Created, (await save.WaitAsync(Timeout)).Status);
        Assert.Equal(CheckpointVerifyStatus.Verified, (await verifying.WaitAsync(Timeout)).Status);
        var state = await StateAsync(db, game.Id);
        Assert.Equal(GameSummaryStatus.UpToDate, state.Status);
        Assert.Equal(GameSummaryVerificationState.Verified, state.Verification.Single(v => v.CheckpointId == game.Q3At5).State);
    }

    // Verification after a save, then a correction and a verification of the new revision:
    // the summary stays up to date after the first, becomes stale after the correction,
    // and the saved (older) text is never shown as verified.
    [SqlServerTheory]
    [MemberData(nameof(Snapshot))]
    public async Task VerificationAfterSave_ThenCorrectionAndRefresh(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var game = await GameAsync(db);
        Assert.Equal(GameSummarySaveStatus.Created, (await SaveAsync(db, game.Id, null)).Status);

        await using (var ctx = db.NewContext())
            Assert.Equal(CheckpointVerifyStatus.Verified, (await Checkpoints(ctx).VerifyAsync(game.Id, game.Q3At5, 1)).Status);
        var afterVerify = await StateAsync(db, game.Id);
        Assert.Equal((GameSummaryStatus.UpToDate, 1), (afterVerify.Status, afterVerify.Saved!.Version));
        Assert.Equal(GameSummaryVerificationState.Verified, afterVerify.Verification.Single(v => v.CheckpointId == game.Q3At5).State);

        await using (var ctx = db.NewContext())
        {
            Assert.Equal(CheckpointSaveStatus.Corrected, (await Checkpoints(ctx).CorrectAsync(game.Id, game.Q3At5, 1, Entry(3, 300, 41, 38))).Status);
            Assert.Equal(CheckpointVerifyStatus.Verified, (await Checkpoints(ctx).VerifyAsync(game.Id, game.Q3At5, 2)).Status);
        }
        var stale = await StateAsync(db, game.Id);
        Assert.Equal(GameSummaryStatus.DataChanged, stale.Status);
        Assert.Equal(GameSummaryVerificationState.ChangedSinceSummary, stale.Verification.Single(v => v.CheckpointId == game.Q3At5).State);

        var refreshed = await SaveAsync(db, game.Id, 1);
        Assert.Equal(GameSummarySaveStatus.Updated, refreshed.Status);
        var current = await StateAsync(db, game.Id);
        Assert.Equal((GameSummaryStatus.UpToDate, 2), (current.Status, current.Saved!.Version));
        Assert.Equal(GameSummaryVerificationState.Verified, current.Verification.Single(v => v.CheckpointId == game.Q3At5).State);
        Assert.Equal("Q3 5:00 corrected (revision 1 → 2): Harbor Hawks 43 → 41.", Assert.Single(current.Saved.ChangeNote!.Lines).Text);
    }

    // Two saves from the same version, forced to interleave: the second waits for the
    // first's session claim, then finds the version (or, for a first save, the summary)
    // already written. Exactly one wins; the other is a conflict and writes nothing.
    [SqlServerTheory]
    [MemberData(nameof(Snapshot))]
    public async Task TwoSavesFromTheSameVersion_OnlyOneWins(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);

        foreach (var refresh in new[] { false, true })
        {
            var game = await GameAsync(db);
            var expected = refresh ? await RefreshableVersionAsync(db, game) : (int?)null;
            var winnerOperation = Guid.NewGuid();

            var pause = new PauseInterceptor(c => c.Transaction != null, pauseAfterExecute: true);
            var first = SaveAsync(db, game.Id, expected, winnerOperation, pause);
            Task<GameSummarySaveResult> second;
            try
            {
                await pause.Reached.Task.WaitAsync(Timeout);
                second = Task.Run(() => SaveAsync(db, game.Id, expected));
                await WaitUntilARequestIsBlockedAsync(db);
            }
            finally
            {
                pause.Release.TrySetResult();
            }

            Assert.Equal(refresh ? GameSummarySaveStatus.Updated : GameSummarySaveStatus.Created, (await first.WaitAsync(Timeout)).Status);
            var lost = await second.WaitAsync(Timeout);
            Assert.Equal(GameSummarySaveStatus.SummaryConflict, lost.Status);

            var stored = (await StateAsync(db, game.Id)).Saved!;
            Assert.Equal((refresh ? 2 : 1, winnerOperation), (stored.Version, stored.LastOperationId));
        }
    }

    // Another game's open correction (holding that game's session row and one of its
    // checkpoint rows until it commits) never deadlocks with a summary save. With
    // READ_COMMITTED_SNAPSHOT on, the save does not wait for it at all. With it off, the
    // save waits until that correction commits, then completes normally. The waiting
    // statement is the checkpoint list read (GameCheckpointRepository.ListAsync, shared
    // with Game review): on this near-empty table the optimizer scans PK_GameCheckpoints
    // and reaches the other game's locked row. With a few dozen games or more it seeks
    // the (GameSessionId, Period, ClockRemainingSeconds) index and does not wait
    // (diagnosed 2026-12-04, see ADR-0011), so the RCSI-off wait asserted here depends
    // on the small test table.
    [SqlServerTheory]
    [MemberData(nameof(Snapshot))]
    public async Task AnotherGamesOpenCorrection_NeverDeadlocksASave(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var a = await GameAsync(db);
        var b = await GameAsync(db);

        var pause = new PauseInterceptor(PauseInterceptor.IsCheckpointCorrectionUpdate, pauseAfterExecute: true);
        await using var correctionContext = db.NewContext(pause);
        var correction = Checkpoints(correctionContext).CorrectAsync(b.Id, b.Q3At5, 1, Entry(3, 300, 41, 38));
        Task<GameSummarySaveResult> save;
        try
        {
            await pause.Reached.Task.WaitAsync(Timeout);
            save = Task.Run(() => SaveAsync(db, a.Id, null));
            if (readCommittedSnapshot)
            {
                Assert.Equal(GameSummarySaveStatus.Created, (await save.WaitAsync(Timeout)).Status);
            }
            else
            {
                var blocked = await BlockedStatementAsync(db);
                Assert.Contains("FROM [GameCheckpoints]", blocked, StringComparison.Ordinal);
                Assert.StartsWith("SELECT", blocked.TrimStart(), StringComparison.Ordinal);
                Assert.False(save.IsCompleted);
            }
        }
        finally
        {
            pause.Release.TrySetResult();
        }
        Assert.Equal(CheckpointSaveStatus.Corrected, (await correction.WaitAsync(Timeout)).Status);
        Assert.Equal(GameSummarySaveStatus.Created, (await save.WaitAsync(Timeout)).Status);
    }

    // Saves, corrections, new checkpoints, verifications and renames of two games at the
    // same time, repeatedly. Nothing may fail (a deadlock victim or a timeout would surface
    // as an exception); every save outcome is a defined one; and once the changes stop, a
    // refresh leaves each summary up to date with the stored data.
    [SqlServerTheory]
    [MemberData(nameof(Snapshot))]
    public async Task ConcurrentChangesAndRefreshes_NeverFail_AndEndConsistent(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var games = new[] { await GameAsync(db), await GameAsync(db) };
        const int Rounds = 12;
        var allowed = new[]
        {
            GameSummarySaveStatus.Created, GameSummarySaveStatus.Updated, GameSummarySaveStatus.Unchanged,
            GameSummarySaveStatus.SummaryConflict, GameSummarySaveStatus.EvidenceKeptChanging
        };
        var outcomes = new System.Collections.Concurrent.ConcurrentBag<GameSummarySaveStatus>();

        async Task Refresher(Game game)
        {
            for (var i = 0; i < Rounds; i++)
            {
                var version = (await StateAsync(db, game.Id)).Saved?.Version;
                outcomes.Add((await SaveAsync(db, game.Id, version)).Status);
            }
        }

        async Task Writer(Game game)
        {
            for (var i = 0; i < Rounds; i++)
            {
                await using var ctx = db.NewContext();
                var checkpoints = Checkpoints(ctx);
                var q3 = (await new GameCheckpointRepository(ctx).GetAsync(game.Id, game.Q3At5))!;
                var corrected = await checkpoints.CorrectAsync(game.Id, game.Q3At5, q3.Revision, q3.Entry with { HomeScore = q3.Entry.HomeScore + 1 });
                Assert.True(corrected.Status is CheckpointSaveStatus.Corrected or CheckpointSaveStatus.RevisionConflict, corrected.Status.ToString());
                var added = await checkpoints.SaveAsync(game.Id, Entry(4, 590 - i * 10, 60 + i, 60 + i), CheckpointSource.Manual);
                Assert.Equal(CheckpointSaveStatus.Created, added.Status);
                if (i % 4 == 0)
                {
                    var renamed = await new GameSessionService(new GameSessionRepository(ctx)).UpdateAsync(game.Id, Details($"Harbor Hawks {i}"));
                    Assert.Equal(GameSessionUpdateStatus.Updated, renamed.Status);
                }
            }
        }

        async Task Verifier(Game game)
        {
            for (var i = 0; i < Rounds; i++)
            {
                await using var ctx = db.NewContext();
                var current = (await new GameCheckpointRepository(ctx).ListAsync(game.Id)).ToList();
                var target = current[i % current.Count];
                var verified = await Checkpoints(ctx).VerifyAsync(game.Id, target.Id, target.Revision);
                Assert.True(verified.Status is CheckpointVerifyStatus.Verified or CheckpointVerifyStatus.AlreadyVerified or CheckpointVerifyStatus.RevisionChanged,
                    verified.Status.ToString());
            }
        }

        var work = games.SelectMany(g => new[] { Refresher(g), Refresher(g), Writer(g), Verifier(g) }).ToArray();
        await Task.WhenAll(work).WaitAsync(TimeSpan.FromMinutes(3));

        Assert.All(outcomes, o => Assert.Contains(o, allowed));
        foreach (var game in games)
        {
            var version = (await StateAsync(db, game.Id)).Saved?.Version;
            var final = await SaveAsync(db, game.Id, version);
            Assert.True(final.Status is GameSummarySaveStatus.Created or GameSummarySaveStatus.Updated or GameSummarySaveStatus.Unchanged, final.Status.ToString());

            var state = await StateAsync(db, game.Id);
            Assert.Equal(GameSummaryStatus.UpToDate, state.Status);
            await using var ctx = db.NewContext();
            var session = (await new GameSessionRepository(ctx).GetByIdAsync(game.Id))!;
            var stored = await new GameCheckpointRepository(ctx).ListAsync(game.Id);
            Assert.Equal(GameSummaryEvidence.For(session.Details, stored).Fingerprint(), state.Saved!.EvidenceFingerprint);
        }
    }

    // ----- helpers

    private sealed record Game(Guid Id, Guid Q2End, Guid Q3At5);

    private static GameSummaryService Service(CoachHoopsAIDbContext ctx) =>
        new(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx), new GameSummaryRepository(ctx));

    private static GameCheckpointService Checkpoints(CoachHoopsAIDbContext ctx) =>
        new(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx));

    private static GameSessionDetails Details(string home) => new()
    {
        HomeTeamName = home,
        AwayTeamName = "Riverside Lions",
        MyTeam = TeamSide.Away,
        GameDate = new DateOnly(2026, 11, 28),
        GameFormat = FourByTen
    };

    private static CheckpointEntry Entry(int period, int clockSeconds, int home, int away) => new()
    {
        Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.FromSeconds(clockSeconds) },
        HomeScore = home,
        AwayScore = away
    };

    private static async Task<Game> GameAsync(SqlServerTestDatabase db)
    {
        await using var ctx = db.NewContext();
        var session = await new GameSessionService(new GameSessionRepository(ctx)).CreateAsync(Details("Harbor Hawks"));
        var checkpoints = Checkpoints(ctx);
        await checkpoints.SaveAsync(session.Id, Entry(1, 0, 14, 18), CheckpointSource.PeriodEnd);
        var q2 = await checkpoints.SaveAsync(session.Id, Entry(2, 0, 30, 35), CheckpointSource.PeriodEnd);
        var q3 = await checkpoints.SaveAsync(session.Id, Entry(3, 300, 43, 38), CheckpointSource.Manual);
        return new Game(session.Id, q2.Checkpoint!.Id, q3.Checkpoint!.Id);
    }

    // Saves version 1, then changes the data so a refresh has something to write.
    private static async Task<int> RefreshableVersionAsync(SqlServerTestDatabase db, Game game)
    {
        Assert.Equal(GameSummarySaveStatus.Created, (await SaveAsync(db, game.Id, null)).Status);
        await using var ctx = db.NewContext();
        Assert.Equal(CheckpointSaveStatus.Corrected, (await Checkpoints(ctx).CorrectAsync(game.Id, game.Q2End, 1, Entry(2, 0, 30, 36))).Status);
        return 1;
    }

    private static async Task<GameSummarySaveResult> SaveAsync(SqlServerTestDatabase db, Guid game, int? expected,
        Guid? operation = null, params IInterceptor[] interceptors)
    {
        await using var ctx = db.NewContext(interceptors);
        return await Service(ctx).SaveAsync(game, operation ?? Guid.NewGuid(), expected);
    }

    private static async Task<GameSummaryState> StateAsync(SqlServerTestDatabase db, Guid game)
    {
        await using var ctx = db.NewContext();
        return (await Service(ctx).GetAsync(game))!;
    }

    // Commits one change to the summary's evidence through the app's own services.
    private static async Task ChangeAsync(SqlServerTestDatabase db, EvidenceChange change, Game game)
    {
        await using var ctx = db.NewContext();
        switch (change)
        {
            case EvidenceChange.Correction:
                var q3 = (await new GameCheckpointRepository(ctx).GetAsync(game.Id, game.Q3At5))!;
                Assert.Equal(CheckpointSaveStatus.Corrected, (await Checkpoints(ctx).CorrectAsync(game.Id, game.Q3At5, q3.Revision, Entry(3, 300, 41, 38))).Status);
                break;
            case EvidenceChange.NewCheckpoint:
                Assert.Equal(CheckpointSaveStatus.Created, (await Checkpoints(ctx).SaveAsync(game.Id, Entry(4, 72, 61, 64), CheckpointSource.Manual)).Status);
                break;
            case EvidenceChange.TeamRename:
                Assert.Equal(GameSessionUpdateStatus.Updated, (await new GameSessionService(new GameSessionRepository(ctx)).UpdateAsync(game.Id, Details("Bay Hawks"))).Status);
                break;
        }
    }

    private static void AssertIncludes(EvidenceChange change, GameSummaryEvidence evidence, Game game)
    {
        switch (change)
        {
            case EvidenceChange.Correction:
                Assert.Equal(41, evidence.FindCheckpoint(game.Q3At5)!.HomeScore);
                break;
            case EvidenceChange.NewCheckpoint:
                Assert.Equal((4, 72), (evidence.LatestCheckpoint().CurrentPeriod, evidence.LatestCheckpoint().ClockRemainingSeconds));
                break;
            case EvidenceChange.TeamRename:
                Assert.Equal("Bay Hawks", evidence.Game.HomeTeamName);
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

    // The SQL text of the statement that is waiting on another session's lock.
    private static async Task<string> BlockedStatementAsync(SqlServerTestDatabase db)
    {
        await WaitUntilARequestIsBlockedAsync(db);
        return (string)(await db.ScalarAsync(
            "SELECT TOP 1 SUBSTRING(t.text, r.statement_start_offset / 2 + 1, " +
            "(CASE r.statement_end_offset WHEN -1 THEN DATALENGTH(t.text) ELSE r.statement_end_offset END - r.statement_start_offset) / 2 + 1) " +
            "FROM sys.dm_exec_requests r CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) t " +
            "WHERE r.database_id = DB_ID() AND r.blocking_session_id > 0"))!;
    }
}
