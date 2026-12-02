using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Application.Tests.TestDoubles;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Tests.Services;

// Staff review: GameCheckpointService.VerifyAsync and how corrections interact with a
// recorded verification. A verification must only ever name data the staff member
// saw, and a correction must never leave an earlier verification looking current.
public class CheckpointVerificationServiceTests
{
    private static readonly GameFormat Fiba = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    private readonly FakeGameSessionRepository _sessions = new();
    private readonly FakeGameCheckpointRepository _checkpoints;
    private readonly GameCheckpointService _checkpointService;
    private readonly GameReviewService _reviewService;

    public CheckpointVerificationServiceTests()
    {
        _checkpoints = new FakeGameCheckpointRepository(_sessions);
        _checkpointService = new GameCheckpointService(_sessions, _checkpoints);
        _reviewService = new GameReviewService(_sessions, _checkpoints);
    }

    private Guid NewSession()
    {
        var session = new GameSession
        {
            Id = Guid.NewGuid(),
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow,
            Details = new GameSessionDetails
            {
                HomeTeamName = "Falcons",
                AwayTeamName = "Hawks",
                MyTeam = TeamSide.Away,
                GameDate = new DateOnly(2026, 11, 20),
                GameFormat = Fiba
            }
        };
        _sessions.Store.Add(session.Id, session);
        return session.Id;
    }

    private static CheckpointEntry Entry(int period, int minutes, int home, int away) => new()
    {
        Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.FromMinutes(minutes) },
        HomeScore = home,
        AwayScore = away
    };

    private async Task<GameCheckpoint> SaveAsync(Guid sessionId, CheckpointEntry entry, CheckpointSource source = CheckpointSource.Manual) =>
        (await _checkpointService.SaveAsync(sessionId, entry, source)).Checkpoint!;

    private GameCheckpoint Stored(Guid checkpointId) => _checkpoints.Store.Single(c => c.Id == checkpointId);

    [Fact]
    public async Task NewCheckpoint_IsRevisionOne_NotVerified()
    {
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));

        Assert.Equal(1, saved.Revision);
        Assert.Equal(CheckpointVerificationStatus.NotVerified, Stored(saved.Id).VerificationStatus);
    }

    [Fact]
    public async Task Verify_CurrentRevision_IsVerified()
    {
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));

        var result = await _checkpointService.VerifyAsync(id, saved.Id, revision: 1);

        Assert.Equal(CheckpointVerifyStatus.Verified, result.Status);
        Assert.Equal(CheckpointVerificationStatus.Verified, result.Checkpoint!.VerificationStatus);
        Assert.Equal(CheckpointVerificationStatus.Verified, Stored(saved.Id).VerificationStatus);
        Assert.Equal(1, Stored(saved.Id).Verification!.Revision);
    }

    [Fact]
    public async Task Verify_Again_IsAlreadyVerified_AndKeepsTheFirstTimestamp()
    {
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));
        await _checkpointService.VerifyAsync(id, saved.Id, 1);
        var firstVerifiedUtc = Stored(saved.Id).Verification!.VerifiedUtc;

        var again = await _checkpointService.VerifyAsync(id, saved.Id, 1);

        Assert.Equal(CheckpointVerifyStatus.AlreadyVerified, again.Status);
        Assert.Equal(firstVerifiedUtc, Stored(saved.Id).Verification!.VerifiedUtc);
    }

    [Fact]
    public async Task Correction_AfterVerification_NeedsVerificationAgain()
    {
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));
        await _checkpointService.VerifyAsync(id, saved.Id, 1);

        var corrected = await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 50, 41));

        Assert.Equal(CheckpointSaveStatus.Corrected, corrected.Status);
        Assert.Equal(2, corrected.Checkpoint!.Revision);
        Assert.Equal(CheckpointVerificationStatus.ChangedSinceVerified, corrected.Checkpoint.VerificationStatus);
        var stored = Stored(saved.Id);
        Assert.Equal(2, stored.Revision);
        Assert.Equal(CheckpointVerificationStatus.ChangedSinceVerified, stored.VerificationStatus);
        Assert.Equal(1, stored.Verification!.Revision);
    }

    [Fact]
    public async Task UnchangedCorrection_KeepsTheVerification()
    {
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));
        await _checkpointService.VerifyAsync(id, saved.Id, 1);

        var result = await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 50, 40));

        Assert.Equal(CheckpointSaveStatus.Unchanged, result.Status);
        Assert.Equal(1, Stored(saved.Id).Revision);
        Assert.Equal(CheckpointVerificationStatus.Verified, Stored(saved.Id).VerificationStatus);
    }

    [Fact]
    public async Task Verify_StaleRevision_VerifiesNothing_AndReturnsTheCurrentCheckpoint()
    {
        // The head coach loaded revision 1; the assistant then corrected it.
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));
        await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 50, 42));

        var result = await _checkpointService.VerifyAsync(id, saved.Id, revision: 1);

        Assert.Equal(CheckpointVerifyStatus.RevisionChanged, result.Status);
        Assert.Equal(2, result.Checkpoint!.Revision);
        Assert.Equal(42, result.Checkpoint.Entry.AwayScore);
        Assert.Null(Stored(saved.Id).Verification);
    }

    [Fact]
    public async Task Verify_CorrectionCommitsBetweenReadAndWrite_VerifiesNothing()
    {
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));

        // A correction commits after the service read revision 1 but before its write.
        _checkpoints.BeforeVerify = repo =>
        {
            repo.BeforeVerify = null;
            var index = repo.Store.FindIndex(c => c.Id == saved.Id);
            repo.Store[index] = repo.Store[index].Corrected(Entry(3, 6, 50, 43), DateTime.UtcNow);
        };

        var result = await _checkpointService.VerifyAsync(id, saved.Id, revision: 1);

        Assert.Equal(CheckpointVerifyStatus.RevisionChanged, result.Status);
        Assert.Equal(2, result.Checkpoint!.Revision);
        Assert.Equal(CheckpointVerificationStatus.NotVerified, Stored(saved.Id).VerificationStatus);
    }

    [Fact]
    public async Task Correction_RacingAnotherCorrection_IsAConflict_NotAReplay()
    {
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));
        await _checkpointService.VerifyAsync(id, saved.Id, 1);

        // Another correction (revision 2) commits after this one read revision 1.
        _checkpoints.BeforeWrite = repo =>
        {
            repo.BeforeWrite = null;
            var index = repo.Store.FindIndex(c => c.Id == saved.Id);
            repo.Store[index] = repo.Store[index].Corrected(Entry(3, 6, 51, 40), DateTime.UtcNow);
        };

        var result = await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 50, 44));

        // The other correction stands; this one is reported with the current data.
        Assert.Equal(CheckpointSaveStatus.RevisionConflict, result.Status);
        Assert.Equal(2, result.Checkpoint!.Revision);
        Assert.Equal(51, result.Checkpoint.Entry.HomeScore);
        var stored = Stored(saved.Id);
        Assert.Equal(2, stored.Revision);
        Assert.Equal(51, stored.Entry.HomeScore);
        Assert.Equal(40, stored.Entry.AwayScore);
        Assert.Equal(CheckpointVerificationStatus.ChangedSinceVerified, stored.VerificationStatus);
    }

    [Fact]
    public async Task Correction_FromAStaleRevision_IsAConflict_AndWritesNothing()
    {
        // Two coaches opened revision 1. The first saves; the second's edit is stale.
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));
        var first = await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 52, 40));
        Assert.Equal(CheckpointSaveStatus.Corrected, first.Status);

        var second = await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 50, 44));

        Assert.Equal(CheckpointSaveStatus.RevisionConflict, second.Status);
        Assert.Equal(2, second.Checkpoint!.Revision);
        Assert.Equal(52, second.Checkpoint.Entry.HomeScore);
        var stored = Stored(saved.Id);
        Assert.Equal(2, stored.Revision);
        Assert.Equal((52, 40), (stored.Entry.HomeScore, stored.Entry.AwayScore));
    }

    [Fact]
    public async Task Correction_StaleRevision_IsCheckedBeforeTheEntry()
    {
        // Even an entry that would be rejected reports the conflict first, so the coach
        // sees the current data before fixing anything else.
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));
        await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 52, 40));

        var result = await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(9, 6, 50, 44));

        Assert.Equal(CheckpointSaveStatus.RevisionConflict, result.Status);
    }

    [Fact]
    public async Task Correction_ReappliedOnTheCurrentRevision_IsSaved()
    {
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));
        await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 52, 40));
        var conflict = await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 50, 44));

        // The coach reviewed revision 2 and explicitly reapplied their edit to it.
        var reapplied = await _checkpointService.CorrectAsync(id, saved.Id, conflict.Checkpoint!.Revision, Entry(3, 6, 50, 44));

        Assert.Equal(CheckpointSaveStatus.Corrected, reapplied.Status);
        Assert.Equal(3, reapplied.Checkpoint!.Revision);
        Assert.Equal((50, 44), (Stored(saved.Id).Entry.HomeScore, Stored(saved.Id).Entry.AwayScore));
    }

    [Fact]
    public async Task Correction_FromAStaleRevision_ThatMatchesTheCurrentData_IsUnchanged()
    {
        // E.g. a retry of a correction whose response was lost: it already committed.
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));
        await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 52, 40));

        var retry = await _checkpointService.CorrectAsync(id, saved.Id, 1, Entry(3, 6, 52, 40));

        Assert.Equal(CheckpointSaveStatus.Unchanged, retry.Status);
        Assert.Equal(2, retry.Checkpoint!.Revision);
        Assert.Equal(2, Stored(saved.Id).Revision);
    }

    [Fact]
    public async Task Verify_UnknownSessionOrCheckpoint_IsNotFound()
    {
        var id = NewSession();
        var saved = await SaveAsync(id, Entry(3, 6, 50, 40));

        Assert.Equal(CheckpointVerifyStatus.SessionNotFound, (await _checkpointService.VerifyAsync(Guid.NewGuid(), saved.Id, 1)).Status);
        Assert.Equal(CheckpointVerifyStatus.CheckpointNotFound, (await _checkpointService.VerifyAsync(id, Guid.NewGuid(), 1)).Status);

        // A checkpoint of another game is not found through this game.
        var otherGame = NewSession();
        Assert.Equal(CheckpointVerifyStatus.CheckpointNotFound, (await _checkpointService.VerifyAsync(otherGame, saved.Id, 1)).Status);
    }

    [Fact]
    public async Task PeriodEndConfirmation_IsNotAStaffVerification()
    {
        var id = NewSession();
        var periodEnd = await SaveAsync(id, Entry(2, 0, 30, 28), CheckpointSource.PeriodEnd);

        Assert.Equal(CheckpointSource.PeriodEnd, periodEnd.Source);
        Assert.Equal(CheckpointVerificationStatus.NotVerified, Stored(periodEnd.Id).VerificationStatus);
    }

    // ---- The review reads the same statuses

    [Fact]
    public async Task Review_ExistingUnverifiedGame_IsReviewableAndComparable()
    {
        var id = NewSession();
        var a = await SaveAsync(id, Entry(3, 6, 50, 40));
        var b = await SaveAsync(id, Entry(3, 4, 52, 52));

        var review = await _reviewService.GetAsync(id);
        var comparison = await _reviewService.CompareAsync(id, b.Id, a.Id);

        Assert.NotNull(review);
        Assert.Equal(2, review!.Verification.NotVerified);
        Assert.False(review.Verification.AllVerified);
        Assert.Equal(CheckpointComparisonStatus.Compared, comparison.Status);
        Assert.Equal(10, comparison.Comparison!.MyTeamMarginChange);
    }

    [Fact]
    public async Task Review_SummaryTracksVerificationAndCorrection()
    {
        var id = NewSession();
        var a = await SaveAsync(id, Entry(3, 6, 50, 40));
        var b = await SaveAsync(id, Entry(3, 4, 52, 52));
        await _checkpointService.VerifyAsync(id, a.Id, 1);
        await _checkpointService.VerifyAsync(id, b.Id, 1);
        Assert.True((await _reviewService.GetAsync(id))!.Verification.AllVerified);

        await _checkpointService.CorrectAsync(id, b.Id, 1, Entry(3, 4, 52, 51));

        var review = (await _reviewService.GetAsync(id))!;
        Assert.False(review.Verification.AllVerified);
        Assert.Equal(1, review.Verification.Verified);
        Assert.Equal(1, review.Verification.ChangedSinceVerified);
        Assert.Equal(CheckpointVerificationStatus.ChangedSinceVerified,
            review.Timeline.Single(t => t.Checkpoint.Id == b.Id).Checkpoint.VerificationStatus);
    }
}
