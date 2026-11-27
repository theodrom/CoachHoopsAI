using CoachHoopsAI.Application.Models;

namespace CoachHoopsAI.Application.Interfaces
{
    // M4C: read-only game review over saved sessions and checkpoints. Stores nothing.
    public interface IGameReviewService
    {
        // The game and its checkpoint timeline. Null when the game does not exist.
        Task<GameReviewResult?> GetAsync(Guid gameSessionId);

        // Compares two distinct checkpoints of the game, in game order whichever order
        // they are given in.
        Task<CheckpointComparisonResult> CompareAsync(Guid gameSessionId, Guid firstCheckpointId, Guid secondCheckpointId);
    }
}
