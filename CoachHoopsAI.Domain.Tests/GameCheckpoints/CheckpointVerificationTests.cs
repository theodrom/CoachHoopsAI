using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;

namespace CoachHoopsAI.Domain.Tests.GameCheckpoints;

// Staff review: verification status is derived from the revision that was checked,
// so a correction can never leave an earlier verification looking current.
public class CheckpointVerificationTests
{
    private static readonly DateTime T0 = new(2026, 12, 2, 18, 0, 0, DateTimeKind.Utc);

    private static GameCheckpoint Checkpoint(CheckpointSource source = CheckpointSource.Manual) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = Guid.NewGuid(),
        Source = source,
        CreatedUtc = T0,
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(6) },
            HomeScore = 50,
            AwayScore = 40
        }
    };

    [Fact]
    public void NewCheckpoint_IsFirstRevision_AndNotVerified()
    {
        var checkpoint = Checkpoint();

        Assert.Equal(GameCheckpoint.FirstRevision, checkpoint.Revision);
        Assert.Null(checkpoint.Verification);
        Assert.Equal(CheckpointVerificationStatus.NotVerified, checkpoint.VerificationStatus);
    }

    [Fact]
    public void Verified_RecordsTheCurrentRevision()
    {
        var verified = Checkpoint().Verified(T0.AddHours(1));

        Assert.Equal(CheckpointVerificationStatus.Verified, verified.VerificationStatus);
        Assert.Equal(1, verified.Verification!.Revision);
        Assert.Equal(T0.AddHours(1), verified.Verification.VerifiedUtc);
    }

    [Fact]
    public void Correction_AfterVerification_IsChangedSinceVerified_AndKeepsTheOldRecord()
    {
        var verified = Checkpoint().Verified(T0.AddHours(1));

        var corrected = verified.Corrected(verified.Entry with { HomeScore = 52 }, T0.AddHours(2));

        Assert.Equal(2, corrected.Revision);
        Assert.Equal(52, corrected.Entry.HomeScore);
        Assert.Equal(T0.AddHours(2), corrected.CorrectedUtc);
        Assert.Equal(CheckpointVerificationStatus.ChangedSinceVerified, corrected.VerificationStatus);
        // The earlier verification is still visible, naming the revision it checked.
        Assert.Equal(1, corrected.Verification!.Revision);
    }

    [Fact]
    public void VerifyingAgainAfterCorrection_VerifiesTheNewRevision()
    {
        var corrected = Checkpoint().Verified(T0).Corrected(Checkpoint().Entry with { AwayScore = 41 }, T0.AddMinutes(5));

        var reverified = corrected.Verified(T0.AddMinutes(10));

        Assert.Equal(CheckpointVerificationStatus.Verified, reverified.VerificationStatus);
        Assert.Equal(2, reverified.Verification!.Revision);
    }

    [Fact]
    public void Correction_WithoutVerification_StaysNotVerified()
    {
        var corrected = Checkpoint().Corrected(Checkpoint().Entry with { HomeScore = 51 }, T0);

        Assert.Equal(2, corrected.Revision);
        Assert.Equal(CheckpointVerificationStatus.NotVerified, corrected.VerificationStatus);
    }

    [Fact]
    public void Verification_IsIndependentOfThePeriodEndCaptureSource()
    {
        // "Confirm period end" is a capture action; it does not verify anything.
        var periodEnd = Checkpoint(CheckpointSource.PeriodEnd);
        Assert.Equal(CheckpointVerificationStatus.NotVerified, periodEnd.VerificationStatus);

        var verified = periodEnd.Verified(T0).Corrected(periodEnd.Entry with { HomeScore = 49 }, T0);
        Assert.Equal(CheckpointSource.PeriodEnd, verified.Source);
        Assert.Equal(CheckpointVerificationStatus.ChangedSinceVerified, verified.VerificationStatus);
    }

    [Fact]
    public void Summary_CountsEachStatus()
    {
        var notVerified = Checkpoint();
        var verified = Checkpoint().Verified(T0);
        var changed = Checkpoint().Verified(T0).Corrected(Checkpoint().Entry with { HomeScore = 1 }, T0);

        var summary = CheckpointVerificationSummary.Of(new[] { notVerified, verified, changed, Checkpoint() });

        Assert.Equal(4, summary.Total);
        Assert.Equal(1, summary.Verified);
        Assert.Equal(2, summary.NotVerified);
        Assert.Equal(1, summary.ChangedSinceVerified);
        Assert.Equal(3, summary.NeedsVerification);
        Assert.False(summary.AllVerified);
    }

    [Fact]
    public void Summary_AllVerified_OnlyWithCheckpoints()
    {
        Assert.False(CheckpointVerificationSummary.Of(Array.Empty<GameCheckpoint>()).AllVerified);
        Assert.True(CheckpointVerificationSummary.Of(new[] { Checkpoint().Verified(T0), Checkpoint().Verified(T0) }).AllVerified);
    }
}
