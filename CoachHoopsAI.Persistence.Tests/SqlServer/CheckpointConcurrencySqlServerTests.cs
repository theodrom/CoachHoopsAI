using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace CoachHoopsAI.Persistence.Tests.SqlServer;

// M4B concurrency against a real SQL Server (opt-in, see SqlServerTestDatabase):
// the first checkpoint save and a format edit racing on the same game, duplicate
// saves of one moment, and the AddGameCheckpoints migration on existing data. Each
// request gets its own DbContext (its own connection), like two HTTP requests.
// Interleavings are forced deterministically by pausing real repository commands.
[Collection(SqlServerCollection.Name)]
public sealed class CheckpointConcurrencySqlServerTests(ITestOutputHelper output)
{
    private static readonly GameFormat FourByTen = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };
    private static readonly GameFormat FourByEight = FourByTen with { RegulationPeriodMinutes = 8 };

    // Q1 9:00 fits a 10-minute period but not an 8-minute one, so a checkpoint
    // validated under 4x10 must never commit once the game is 4x8.
    private static CheckpointEntry Q1At9(int home = 2) => new()
    {
        Timing = new GameTiming { CurrentPeriod = 1, ClockRemaining = TimeSpan.FromMinutes(9) },
        HomeScore = home,
        AwayScore = 0
    };

    private static GameSessionDetails Details(GameFormat format) => new()
    {
        HomeTeamName = "Falcons",
        AwayTeamName = "Hawks",
        MyTeam = TeamSide.Away,
        GameDate = new DateOnly(2026, 11, 20),
        GameFormat = format
    };

    private static async Task<Guid> NewSessionAsync(SqlServerTestDatabase db)
    {
        await using var ctx = db.NewContext();
        return (await new GameSessionService(new GameSessionRepository(ctx)).CreateAsync(Details(FourByTen))).Id;
    }

    private static GameCheckpointService CheckpointService(CoachHoopsAIDbContext ctx) =>
        new(new GameSessionRepository(ctx), new GameCheckpointRepository(ctx));

    private static GameSessionService SessionService(CoachHoopsAIDbContext ctx) => new(new GameSessionRepository(ctx));

    private static async Task<(int Minutes, bool Locked, int Checkpoints)> StateAsync(SqlServerTestDatabase db, Guid id)
    {
        await using var ctx = db.NewContext();
        var session = await ctx.GameSessions.AsNoTracking().SingleAsync(s => s.Id == id);
        var count = await ctx.GameCheckpoints.CountAsync(c => c.GameSessionId == id);
        return (session.RegulationPeriodMinutes, session.FormatLocked, count);
    }

    // The checkpoint save has locked the session row and is still inside its
    // transaction; the format edit arrives now and must wait, then be rejected.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstCheckpointInFlight_FormatEditWaitsForIt_ThenIsRejected(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var id = await NewSessionAsync(db);

        var pause = new PauseInterceptor(PauseInterceptor.IsCheckpointClaim, pauseAfterExecute: true);
        await using var saveCtx = db.NewContext(pause);
        await using var editCtx = db.NewContext();

        var save = CheckpointService(saveCtx).SaveAsync(id, Q1At9(), CheckpointSource.Manual);
        await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var edit = SessionService(editCtx).UpdateAsync(id, Details(FourByEight));
        await Task.Delay(1500);
        Assert.False(edit.IsCompleted, "The format edit should be blocked by the in-flight checkpoint's row lock.");

        pause.Release.SetResult();

        Assert.Equal(CheckpointSaveStatus.Created, (await save).Status);
        Assert.Equal(GameSessionUpdateStatus.FormatLocked, (await edit).Status);
        Assert.Equal((10, true, 1), await StateAsync(db, id));
    }

    // The checkpoint was validated under 4x10, then the format edit commits before
    // the checkpoint's write: the write must not commit under 4x10's validation. It is
    // re-validated against 4x8 and rejected.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormatEditCommitsAfterValidation_CheckpointCannotCommitUnderTheOldFormat(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var id = await NewSessionAsync(db);

        var pause = new PauseInterceptor(PauseInterceptor.IsCheckpointClaim, pauseAfterExecute: false);
        await using var saveCtx = db.NewContext(pause);
        await using var editCtx = db.NewContext();

        var save = CheckpointService(saveCtx).SaveAsync(id, Q1At9(), CheckpointSource.Manual);
        await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var edit = await SessionService(editCtx).UpdateAsync(id, Details(FourByEight));
        Assert.Equal(GameSessionUpdateStatus.Updated, edit.Status);

        pause.Release.SetResult();

        var result = await save;
        Assert.Equal(CheckpointSaveStatus.InvalidTiming, result.Status);
        Assert.Equal((8, false, 0), await StateAsync(db, id));
    }

    // The format edit read the game while it was still unlocked; the first
    // checkpoint commits before the edit writes. The edit's write must fail its
    // FormatLocked check, and the re-check rejects the format change.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstCheckpointCommitsBetweenEditReadAndWrite_FormatEditIsRejected(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var id = await NewSessionAsync(db);

        var pause = new PauseInterceptor(PauseInterceptor.IsSessionDetailsUpdate, pauseAfterExecute: false);
        await using var editCtx = db.NewContext(pause);
        await using var saveCtx = db.NewContext();

        var edit = SessionService(editCtx).UpdateAsync(id, Details(FourByEight));
        await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(CheckpointSaveStatus.Created, (await CheckpointService(saveCtx).SaveAsync(id, Q1At9(), CheckpointSource.Manual)).Status);

        pause.Release.SetResult();

        Assert.Equal(GameSessionUpdateStatus.FormatLocked, (await edit).Status);
        Assert.Equal((10, true, 1), await StateAsync(db, id));
    }

    // Same interleaving, but the edit only changes ordinary metadata: it is retried
    // against the locked game and saved.
    [SqlServerFact]
    public async Task FirstCheckpointCommitsBetweenEditReadAndWrite_MetadataEditIsStillSaved()
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot: true);
        var id = await NewSessionAsync(db);

        var pause = new PauseInterceptor(PauseInterceptor.IsSessionDetailsUpdate, pauseAfterExecute: false);
        await using var editCtx = db.NewContext(pause);
        await using var saveCtx = db.NewContext();

        var edit = SessionService(editCtx).UpdateAsync(id, Details(FourByTen) with { City = "Stockholm", GameFormat = FourByTen with { Name = "FIBA" } });
        await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await CheckpointService(saveCtx).SaveAsync(id, Q1At9(), CheckpointSource.Manual);
        pause.Release.SetResult();

        var result = await edit;
        Assert.Equal(GameSessionUpdateStatus.Updated, result.Status);
        Assert.Equal("Stockholm", await db.ScalarAsync($"SELECT City FROM GameSessions WHERE Id = '{id}'"));
        Assert.Equal((10, true, 1), await StateAsync(db, id));
    }

    // Unforced races: many rounds of "first checkpoint vs format edit" started
    // together. Whatever the order, the outcome must be one of the two consistent
    // ones - never both, and never a checkpoint stored under a format it does not fit.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstCheckpointVersusFormatEdit_RepeatedRaces_AlwaysConsistent(bool readCommittedSnapshot)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot);
        var outcomes = new Dictionary<string, int>();

        for (var round = 0; round < 25; round++)
        {
            var id = await NewSessionAsync(db);
            await using var saveCtx = db.NewContext();
            await using var editCtx = db.NewContext();
            using var start = new Barrier(2);

            var save = Task.Run(async () => { start.SignalAndWait(); return await CheckpointService(saveCtx).SaveAsync(id, Q1At9(), CheckpointSource.Manual); });
            var edit = Task.Run(async () => { start.SignalAndWait(); return await SessionService(editCtx).UpdateAsync(id, Details(FourByEight)); });

            var (saveStatus, editStatus) = ((await save).Status, (await edit).Status);
            var state = await StateAsync(db, id);

            if (saveStatus == CheckpointSaveStatus.Created)
            {
                Assert.Equal(GameSessionUpdateStatus.FormatLocked, editStatus);
                Assert.Equal((10, true, 1), state);
            }
            else
            {
                Assert.Equal(CheckpointSaveStatus.InvalidTiming, saveStatus);
                Assert.Equal(GameSessionUpdateStatus.Updated, editStatus);
                Assert.Equal((8, false, 0), state);
            }

            var key = $"{saveStatus}/{editStatus}";
            outcomes[key] = outcomes.GetValueOrDefault(key) + 1;
        }

        output.WriteLine($"RCSI={readCommittedSnapshot}: " + string.Join(", ", outcomes.Select(o => $"{o.Key} x{o.Value}")));
        Assert.Equal(25, outcomes.Values.Sum());
    }

    // Two requests save the same moment at once, both past their "is it free?"
    // check: the unique index lets one commit; the other is a safe retry when its
    // data is equal, a conflict when it differs - never a second row.
    [SqlServerTheory]
    [InlineData(44, CheckpointSaveStatus.AlreadySaved)]
    [InlineData(46, CheckpointSaveStatus.MomentOccupied)]
    public async Task ConcurrentSavesOfOneMoment_StoreExactlyOneCheckpoint(int secondHomeScore, CheckpointSaveStatus expectedLoser)
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot: true);
        var id = await NewSessionAsync(db);

        var pauseA = new PauseInterceptor(PauseInterceptor.IsCheckpointClaim, pauseAfterExecute: false);
        var pauseB = new PauseInterceptor(PauseInterceptor.IsCheckpointClaim, pauseAfterExecute: false);
        await using var ctxA = db.NewContext(pauseA);
        await using var ctxB = db.NewContext(pauseB);

        var a = CheckpointService(ctxA).SaveAsync(id, Q1At9(home: 44), CheckpointSource.Manual);
        var b = CheckpointService(ctxB).SaveAsync(id, Q1At9(home: secondHomeScore), CheckpointSource.Manual);
        await Task.WhenAll(pauseA.Reached.Task, pauseB.Reached.Task).WaitAsync(TimeSpan.FromSeconds(30));

        pauseA.Release.SetResult();
        pauseB.Release.SetResult();
        var statuses = new[] { (await a).Status, (await b).Status };

        Assert.Single(statuses, CheckpointSaveStatus.Created);
        Assert.Single(statuses, expectedLoser);
        Assert.Equal(1, (await StateAsync(db, id)).Checkpoints);
    }

    // AddGameCheckpoints on a database that already has M4A games: existing games get
    // period-end capture enabled (the default) and an unlocked format.
    [SqlServerFact]
    public async Task Migration_ExistingGamesGetPeriodEndCaptureEnabled_AndAnUnlockedFormat()
    {
        await using var db = await SqlServerTestDatabase.CreateAsync(readCommittedSnapshot: false, migrateTo: "20261120171329_AddGameSessions");
        var id = Guid.NewGuid();
        await db.ExecuteAsync(
            "INSERT INTO GameSessions (Id, CreatedUtc, UpdatedUtc, HomeTeamName, AwayTeamName, MyTeamSide, GameDate, " +
            "RegulationPeriods, RegulationPeriodMinutes, OvertimePeriodMinutes, NeutralSite, Officials) " +
            $"VALUES ('{id}', SYSUTCDATETIME(), SYSUTCDATETIME(), 'Falcons', 'Hawks', 'Home', '2026-11-20', 4, 10, 5, 'Unknown', '[]')");

        await using (var ctx = db.NewContext())
            await ctx.Database.MigrateAsync();

        await using var readCtx = db.NewContext();
        var session = await new GameSessionRepository(readCtx).GetByIdAsync(id);
        Assert.NotNull(session);
        Assert.True(session!.Details.PeriodEndCaptureEnabled);
        Assert.False(session.FormatLocked);
        Assert.Empty(await readCtx.Database.GetPendingMigrationsAsync());
    }
}
