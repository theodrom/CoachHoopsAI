using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;

namespace CoachHoopsAI.Application.Interfaces
{
    public interface IGameCheckpointService
    {
        // In game order. Null when the session does not exist.
        Task<IReadOnlyList<GameCheckpoint>?> ListAsync(Guid gameSessionId);

        Task<GameCheckpoint?> GetAsync(Guid gameSessionId, Guid checkpointId);

        // Saves a new checkpoint. Saving the same entry again at the same moment is
        // safe (AlreadySaved); a different entry at an occupied moment is
        // MomentOccupied and points at the checkpoint to edit instead.
        Task<CheckpointSaveResult> SaveAsync(Guid gameSessionId, CheckpointEntry entry, CheckpointSource source);

        // Explicit correction of a saved checkpoint, including moving it to another
        // (free) moment. Keeps Id, Source, and CreatedUtc.
        Task<CheckpointSaveResult> CorrectAsync(Guid gameSessionId, Guid checkpointId, CheckpointEntry entry);
    }
}
