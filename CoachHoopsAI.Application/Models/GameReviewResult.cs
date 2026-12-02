using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameReview;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Models
{
    // M4C: a game and its checkpoint timeline (in game order). Staff review: plus how
    // much of the recorded data staff have verified (each timeline checkpoint carries
    // its own verification status).
    public sealed record GameReviewResult(GameSession Session, IReadOnlyList<ReviewTimelineEntry> Timeline)
    {
        public CheckpointVerificationSummary Verification { get; } =
            CheckpointVerificationSummary.Of(Timeline.Select(t => t.Checkpoint));

        // A comparison needs two saved checkpoints.
        public bool CanCompare => Timeline.Count >= 2;
    }

    public enum CheckpointComparisonStatus
    {
        Compared,
        SessionNotFound,

        // One of the checkpoints does not exist or belongs to another game.
        CheckpointNotFound,

        // The same checkpoint was given twice; a comparison needs two distinct ones.
        SameCheckpoint
    }

    // Session and Comparison are set only when Status is Compared.
    public sealed record CheckpointComparisonResult(
        CheckpointComparisonStatus Status,
        GameSession? Session = null,
        CheckpointComparison? Comparison = null);
}
