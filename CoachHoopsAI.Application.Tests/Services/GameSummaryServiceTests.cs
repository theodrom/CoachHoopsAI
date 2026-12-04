using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Application.Tests.TestDoubles;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.GameSummaries;

namespace CoachHoopsAI.Application.Tests.Services;

public class GameSummaryServiceTests
{
    private readonly FakeGameSessionRepository _sessions = new();
    private readonly FakeGameCheckpointRepository _checkpoints;
    private readonly FakeGameSummaryRepository _summaries = new();
    private readonly GameCheckpointService _checkpointService;
    private readonly GameSummaryService _sut;
    private readonly Guid _game;

    public GameSummaryServiceTests()
    {
        _checkpoints = new FakeGameCheckpointRepository(_sessions);
        _checkpointService = new GameCheckpointService(_sessions, _checkpoints);
        _sut = new GameSummaryService(_sessions, _checkpoints, _summaries);
        _summaries.EvidenceGuard = GuardFromStoredData;

        var session = new GameSession
        {
            Id = Guid.NewGuid(),
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow,
            Details = new GameSessionDetails
            {
                HomeTeamName = "Harbor Hawks",
                AwayTeamName = "Riverside Lions",
                MyTeam = TeamSide.Away,
                GameDate = new DateOnly(2026, 11, 28),
                GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
            }
        };
        _sessions.Store.Add(session.Id, session);
        _game = session.Id;
    }

    // The real repository re-derives the evidence from the stored data inside its write.
    private GameSummaryWriteStatus GuardFromStoredData(GameSummary summary)
    {
        var session = _sessions.Store[summary.GameSessionId];
        var stored = _checkpoints.Store.Where(c => c.GameSessionId == summary.GameSessionId).ToList();
        return stored.Count > 0 && GameSummaryEvidence.For(session.Details, stored).Fingerprint() == summary.EvidenceFingerprint
            ? GameSummaryWriteStatus.Written
            : GameSummaryWriteStatus.EvidenceChanged;
    }

    private static CheckpointEntry Entry(int period, int clockSeconds, int home, int away,
        CheckpointTeamStats? homeStats = null, CheckpointTeamStats? awayStats = null) => new()
    {
        Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.FromSeconds(clockSeconds) },
        HomeScore = home,
        AwayScore = away,
        HomeStats = homeStats ?? CheckpointTeamStats.Unknown,
        AwayStats = awayStats ?? CheckpointTeamStats.Unknown
    };

    private async Task<GameCheckpoint> RecordAsync(CheckpointEntry entry)
    {
        var saved = await _checkpointService.SaveAsync(_game, entry, entry.Timing.ClockRemaining == TimeSpan.Zero ? CheckpointSource.PeriodEnd : CheckpointSource.Manual);
        Assert.Equal(CheckpointSaveStatus.Created, saved.Status);
        return saved.Checkpoint!;
    }

    private async Task<GameCheckpoint> CorrectAsync(GameCheckpoint checkpoint, CheckpointEntry entry)
    {
        var current = _checkpoints.Store.Single(c => c.Id == checkpoint.Id);
        var corrected = await _checkpointService.CorrectAsync(_game, checkpoint.Id, current.Revision, entry);
        Assert.Equal(CheckpointSaveStatus.Corrected, corrected.Status);
        return corrected.Checkpoint!;
    }

    private async Task VerifyAsync(GameCheckpoint checkpoint)
    {
        var current = _checkpoints.Store.Single(c => c.Id == checkpoint.Id);
        Assert.Equal(CheckpointVerifyStatus.Verified, (await _checkpointService.VerifyAsync(_game, checkpoint.Id, current.Revision)).Status);
    }

    // The partial Q4 record (see the Domain tests): End of Q1 and End of Q2 verified.
    private async Task<List<GameCheckpoint>> RecordPartialQ4Async()
    {
        var list = new List<GameCheckpoint>
        {
            await RecordAsync(Entry(1, 0, 14, 18)),
            await RecordAsync(Entry(2, 0, 30, 35, new CheckpointTeamStats { Turnovers = 6, PersonalFouls = 9 }, new CheckpointTeamStats { Turnovers = 7, PersonalFouls = 11 })),
            await RecordAsync(Entry(3, 300, 43, 38)),
            await RecordAsync(Entry(3, 0, 50, 49)),
            await RecordAsync(Entry(4, 72, 61, 64,
                new CheckpointTeamStats { Turnovers = 10, PersonalFouls = 17 },
                new CheckpointTeamStats
                {
                    FieldGoalsMade = 23, FieldGoalsAttempted = 55, ThreePointsMade = 7, ThreePointsAttempted = 21,
                    FreeThrowsMade = 11, FreeThrowsAttempted = 16, Turnovers = 13, PersonalFouls = 19
                }))
        };
        await VerifyAsync(list[0]);
        await VerifyAsync(list[1]);
        return list;
    }

    private static string Line(GameSummary summary, string section, string key) =>
        summary.Document.Section(section)!.Lines.Single(l => l.Key == key).Text;

    [Fact]
    public async Task Get_WithoutASummary_SaysWhetherOneCanBeCreated()
    {
        var empty = await _sut.GetAsync(_game);
        Assert.Equal((GameSummaryStatus.None, false, 0), (empty!.Status, empty.CanCreate, empty.CheckpointCount));

        await RecordAsync(Entry(2, 220, 22, 25));
        var one = await _sut.GetAsync(_game);
        Assert.Equal((GameSummaryStatus.None, true), (one!.Status, one.CanCreate));

        Assert.Null(await _sut.GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Save_WithoutCheckpoints_WritesNothing()
    {
        var result = await _sut.SaveAsync(_game, Guid.NewGuid(), null);
        Assert.Equal(GameSummarySaveStatus.NoCheckpoints, result.Status);
        Assert.Empty(_summaries.Store);
    }

    [Fact]
    public async Task Save_FromOneCheckpoint_CreatesVersionOne()
    {
        await RecordAsync(Entry(2, 220, 22, 25));

        var result = await _sut.SaveAsync(_game, Guid.NewGuid(), null);

        Assert.Equal(GameSummarySaveStatus.Created, result.Status);
        Assert.Equal(1, result.Summary!.Version);
        Assert.Null(result.Summary.ChangeNote);
        Assert.Equal(GameSummaryWriter.Generator, result.Summary.Generator);
        Assert.Equal("1 checkpoint, at Q2 3:40. How the score developed before or after it is not recorded.", Line(result.Summary, "coverage", "checkpoints"));
        Assert.Equal(GameSummaryStatus.UpToDate, (await _sut.GetAsync(_game))!.Status);
    }

    [Fact]
    public async Task PartialQ4_SavedSummary_LeadsWithTheLatestScore_AndSnapshotsVerification()
    {
        var checkpoints = await RecordPartialQ4Async();

        var saved = (await _sut.SaveAsync(_game, Guid.NewGuid(), null)).Summary!;

        Assert.Equal("Latest recorded score: Harbor Hawks 61, Riverside Lions 64 at Q4 1:12 (game time 38:48 of 40:00).", Line(saved, "coverage", "latest"));
        Assert.Equal(2, saved.Document.Section("margin-changes")!.Lines.Count);
        Assert.Equal(
            [CheckpointVerificationStatus.Verified, CheckpointVerificationStatus.Verified, CheckpointVerificationStatus.NotVerified,
             CheckpointVerificationStatus.NotVerified, CheckpointVerificationStatus.NotVerified],
            saved.VerificationAtSave.Select(v => v.Status));
        Assert.Equal(checkpoints.Select(c => c.Id), saved.Evidence.Checkpoints.Select(c => c.Id));
        Assert.All(saved.Evidence.Checkpoints, c => Assert.Equal(1, c.Revision));

        // Verification is never part of the saved text.
        Assert.DoesNotContain(saved.Document.Sections.SelectMany(s => s.Lines), l => l.Text.Contains("verif", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task VerificationAfterSave_KeepsTheSummaryUpToDate_AndShowsTheCurrentVerification()
    {
        var checkpoints = await RecordPartialQ4Async();
        var saved = (await _sut.SaveAsync(_game, Guid.NewGuid(), null)).Summary!;

        await VerifyAsync(checkpoints[4]);
        var state = (await _sut.GetAsync(_game))!;

        Assert.Equal(GameSummaryStatus.UpToDate, state.Status);
        Assert.Empty(state.ChangesSinceSaved);
        Assert.Equal(1, state.Saved!.Version);
        Assert.True(state.Saved.Document.SameAs(saved.Document));
        Assert.Equal(GameSummaryVerificationState.Verified, state.Verification[4].State);
        Assert.Equal(3, state.Verification.Count(v => v.State == GameSummaryVerificationState.Verified));

        // The snapshot keeps what was true when the summary was prepared.
        Assert.Equal(CheckpointVerificationStatus.NotVerified, state.Saved.VerificationAtSave[4].Status);

        // A refresh has nothing to do: same version, nothing written.
        var writes = _summaries.Writes;
        var refresh = await _sut.SaveAsync(_game, Guid.NewGuid(), 1);
        Assert.Equal(GameSummarySaveStatus.Unchanged, refresh.Status);
        Assert.Equal(writes, _summaries.Writes);
    }

    [Fact]
    public async Task VerifyingACorrectedRevision_NeverMakesTheOlderSavedTextVerified()
    {
        var checkpoints = await RecordPartialQ4Async();
        await _sut.SaveAsync(_game, Guid.NewGuid(), null);

        await CorrectAsync(checkpoints[2], Entry(3, 300, 41, 38));
        await VerifyAsync(checkpoints[2]);
        var state = (await _sut.GetAsync(_game))!;

        Assert.Equal(GameSummaryStatus.DataChanged, state.Status);
        var q3 = state.Verification[2];
        Assert.Equal((GameSummaryVerificationState.ChangedSinceSummary, 1, 2), (q3.State, q3.Revision, q3.CurrentRevision));
    }

    [Fact]
    public async Task CorrectionThenRefresh_KeepsTheOldTextUntilRefresh_ThenLeavesAChangeNote()
    {
        var checkpoints = await RecordPartialQ4Async();
        var v1 = (await _sut.SaveAsync(_game, Guid.NewGuid(), null)).Summary!;

        await CorrectAsync(checkpoints[2], Entry(3, 300, 41, 38));

        // Stale: the saved text is still version 1's, and the change is listed.
        var stale = (await _sut.GetAsync(_game))!;
        Assert.Equal(GameSummaryStatus.DataChanged, stale.Status);
        Assert.True(stale.Saved!.Document.SameAs(v1.Document));
        Assert.Equal("Q3 5:00 corrected (revision 1 → 2): Harbor Hawks 43 → 41.", Assert.Single(stale.ChangesSinceSaved).Text);

        var refreshed = await _sut.SaveAsync(_game, Guid.NewGuid(), 1);
        Assert.Equal(GameSummarySaveStatus.Updated, refreshed.Status);
        var v2 = refreshed.Summary!;
        Assert.Equal(2, v2.Version);
        Assert.Equal(v1.CreatedUtc, v2.CreatedUtc);
        Assert.Equal("End of Q2 → Q3 5:00 (5:00): Harbor Hawks 11, Riverside Lions 3. Riverside Lions up 5 → down 3 (-8).", Line(v2, "development", "step-2"));
        Assert.Equal("Largest Riverside Lions deficit at a checkpoint: 3 (Q3 5:00).", Line(v2, "extremes", "largest-deficit"));
        Assert.Equal(2, v2.Evidence.Checkpoints[2].Revision);

        var note = v2.ChangeNote!;
        Assert.Equal((1, true), (note.FromVersion, note.TextChanged));
        Assert.Equal("Q3 5:00 corrected (revision 1 → 2): Harbor Hawks 43 → 41.", Assert.Single(note.Lines).Text);

        // A refresh with nothing new leaves version 2 and its note intact.
        var again = await _sut.SaveAsync(_game, Guid.NewGuid(), 2);
        Assert.Equal(GameSummarySaveStatus.Unchanged, again.Status);
        var reopened = (await _sut.GetAsync(_game))!;
        Assert.Equal((GameSummaryStatus.UpToDate, 2), (reopened.Status, reopened.Saved!.Version));
        Assert.Equal(note.Lines, reopened.Saved.ChangeNote!.Lines);
    }

    [Fact]
    public async Task ACorrectionThatLeavesTheTextAlone_StillMakesItStale_AndTheNoteSaysSo()
    {
        var checkpoints = await RecordPartialQ4Async();
        var v1 = (await _sut.SaveAsync(_game, Guid.NewGuid(), null)).Summary!;

        // A box-score count of an earlier checkpoint: not shown in the summary.
        await CorrectAsync(checkpoints[1], Entry(2, 0, 30, 35, new CheckpointTeamStats { Turnovers = 6, PersonalFouls = 10 }, new CheckpointTeamStats { Turnovers = 7, PersonalFouls = 11 }));
        Assert.Equal(GameSummaryStatus.DataChanged, (await _sut.GetAsync(_game))!.Status);

        var v2 = (await _sut.SaveAsync(_game, Guid.NewGuid(), 1)).Summary!;
        Assert.Equal(2, v2.Version);
        Assert.True(v2.Document.SameAs(v1.Document));
        Assert.False(v2.ChangeNote!.TextChanged);
        Assert.Equal("End of Q2 corrected (revision 1 → 2): the score and moment are unchanged; its box score or other recorded details changed.",
            Assert.Single(v2.ChangeNote.Lines).Text);
    }

    [Fact]
    public async Task ANewCheckpoint_MakesTheSummaryStale()
    {
        await RecordPartialQ4Async();
        await _sut.SaveAsync(_game, Guid.NewGuid(), null);

        await RecordAsync(Entry(4, 0, 66, 68));
        var state = (await _sut.GetAsync(_game))!;

        Assert.Equal(GameSummaryStatus.DataChanged, state.Status);
        Assert.Equal("End of Q4 added: Harbor Hawks 66, Riverside Lions 68.", Assert.Single(state.ChangesSinceSaved).Text);

        var v2 = (await _sut.SaveAsync(_game, Guid.NewGuid(), 1)).Summary!;
        Assert.Equal("Nothing is recorded after End of Q4. A checkpoint does not establish that the game ended, so this is not a final score.",
            Line(v2, "coverage", "not-final"));
    }

    [Fact]
    public async Task ARefreshFromAnOlderVersion_IsAConflict_AndWritesNothing()
    {
        var checkpoints = await RecordPartialQ4Async();
        await _sut.SaveAsync(_game, Guid.NewGuid(), null);
        await CorrectAsync(checkpoints[2], Entry(3, 300, 41, 38));
        await _sut.SaveAsync(_game, Guid.NewGuid(), 1);

        await CorrectAsync(checkpoints[3], Entry(3, 0, 50, 50));
        var writes = _summaries.Writes;
        var stale = await _sut.SaveAsync(_game, Guid.NewGuid(), 1);

        Assert.Equal(GameSummarySaveStatus.SummaryConflict, stale.Status);
        Assert.Equal(2, stale.Summary!.Version);
        Assert.Equal(writes, _summaries.Writes);

        // A first save when one already exists is a conflict too.
        Assert.Equal(GameSummarySaveStatus.SummaryConflict, (await _sut.SaveAsync(_game, Guid.NewGuid(), null)).Status);
    }

    [Fact]
    public async Task ARetryOfAnAppliedSave_ReturnsThatVersion()
    {
        await RecordPartialQ4Async();
        var operation = Guid.NewGuid();
        var first = await _sut.SaveAsync(_game, operation, null);

        var retry = await _sut.SaveAsync(_game, operation, null);

        Assert.Equal(GameSummarySaveStatus.AlreadySaved, retry.Status);
        Assert.Equal(first.Summary!.Id, retry.Summary!.Id);
        Assert.Single(_summaries.Store);
    }

    [Fact]
    public async Task AChangeBetweenTheReadAndTheWrite_IsCaughtByTheWrite_AndTheSaveStartsAgain()
    {
        var checkpoints = await RecordPartialQ4Async();
        await _sut.SaveAsync(_game, Guid.NewGuid(), null);
        await CorrectAsync(checkpoints[3], Entry(3, 0, 50, 50));

        // Another correction commits after the service read the data, before the write.
        _summaries.BeforeWrite.Enqueue(() =>
            _checkpoints.Store[_checkpoints.Store.FindIndex(c => c.Id == checkpoints[2].Id)] =
                _checkpoints.Store.Single(c => c.Id == checkpoints[2].Id).Corrected(Entry(3, 300, 41, 38), DateTime.UtcNow));

        var result = await _sut.SaveAsync(_game, Guid.NewGuid(), 1);

        Assert.Equal(GameSummarySaveStatus.Updated, result.Status);
        Assert.Equal(2, result.Summary!.Evidence.Checkpoints[2].Revision);
        Assert.Equal(GameSummaryStatus.UpToDate, (await _sut.GetAsync(_game))!.Status);
        Assert.Equal(3, _summaries.WriteAttempts); // the create, the refused refresh, the retried refresh
    }

    [Fact]
    public async Task DataThatKeepsChanging_IsReported_AndNothingIsWritten()
    {
        var checkpoints = await RecordPartialQ4Async();
        var target = checkpoints[2].Id;
        for (var i = 0; i < GameSummaryService.MaxSaveAttempts; i++)
            _summaries.BeforeWrite.Enqueue(() =>
            {
                var index = _checkpoints.Store.FindIndex(c => c.Id == target);
                var current = _checkpoints.Store[index];
                _checkpoints.Store[index] = current.Corrected(current.Entry with { HomeScore = current.Entry.HomeScore + 1 }, DateTime.UtcNow);
            });

        var result = await _sut.SaveAsync(_game, Guid.NewGuid(), null);

        Assert.Equal(GameSummarySaveStatus.EvidenceKeptChanging, result.Status);
        Assert.Empty(_summaries.Store);
    }

    [Fact]
    public async Task AConcurrentRefreshCommittingFirst_IsReportedAsAConflict()
    {
        var checkpoints = await RecordPartialQ4Async();
        await _sut.SaveAsync(_game, Guid.NewGuid(), null);
        await CorrectAsync(checkpoints[2], Entry(3, 300, 41, 38));

        // Another coach's refresh commits between this one's checks and its write.
        _summaries.BeforeWrite.Enqueue(() =>
        {
            var stored = _summaries.Store.Single();
            _summaries.Store[0] = stored with { Version = 2, LastOperationId = Guid.NewGuid() };
        });

        var result = await _sut.SaveAsync(_game, Guid.NewGuid(), 1);

        Assert.Equal(GameSummarySaveStatus.SummaryConflict, result.Status);
        Assert.Equal(2, result.Summary!.Version);
    }
}
