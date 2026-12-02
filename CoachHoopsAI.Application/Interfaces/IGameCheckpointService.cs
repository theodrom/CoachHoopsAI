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
        // (free) moment. Keeps Id, Source, and CreatedUtc. revision is the revision
        // the coach opened: if the checkpoint has been corrected since, nothing is
        // written (RevisionConflict, with the current checkpoint). A correction that
        // changes the entry creates the next revision, so a previous staff
        // verification no longer counts as current; an Unchanged correction keeps it.
        Task<CheckpointSaveResult> CorrectAsync(Guid gameSessionId, Guid checkpointId, int revision, CheckpointEntry entry);

        // Staff verification of the recorded data. revision is the revision the staff
        // member checked; if the checkpoint has been corrected since, nothing is
        // verified (RevisionChanged, with the current checkpoint). Distinct from
        // "Confirm period end", which is a capture action (CheckpointSource.PeriodEnd).
        Task<CheckpointVerifyResult> VerifyAsync(Guid gameSessionId, Guid checkpointId, int revision);
    }
}
