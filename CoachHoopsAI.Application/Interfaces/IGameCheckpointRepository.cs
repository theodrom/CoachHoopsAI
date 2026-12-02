using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;

namespace CoachHoopsAI.Application.Interfaces
{
    public interface IGameCheckpointRepository
    {
        // All checkpoints of one session, in game order (period, then clock remaining
        // descending).
        Task<IReadOnlyList<GameCheckpoint>> ListAsync(Guid gameSessionId);

        Task<GameCheckpoint?> GetAsync(Guid gameSessionId, Guid checkpointId);

        // The checkpoint at exactly this period and clock, if any.
        Task<GameCheckpoint?> GetAtAsync(Guid gameSessionId, GameTiming timing);

        // Inserts the checkpoint and locks the session's format, atomically and only
        // if the session's current format still has the same time structure as
        // validatedFormat - the format the caller validated the period and clock
        // against. A checkpoint can therefore never commit under a different format.
        Task<CheckpointWriteStatus> AddAsync(GameCheckpoint checkpoint, GameFormat validatedFormat);

        // Replaces the stored checkpoint's Entry, CorrectedUtc, and Revision (Id,
        // session, Source, CreatedUtc, and the recorded Verification never change),
        // under the same format guarantee as AddAsync. Writes only if the stored
        // revision is checkpoint.Revision - 1, i.e. the revision the correction was
        // made from; otherwise nothing is written (RevisionChanged).
        Task<CheckpointWriteStatus> UpdateAsync(GameCheckpoint checkpoint, GameFormat validatedFormat);

        // Records a staff verification of the given revision, atomically and only if
        // that revision is still the stored one. A correction committing first makes
        // this RevisionChanged, so a verification can never attach to data the staff
        // member did not see.
        Task<CheckpointVerifyWriteStatus> VerifyAsync(Guid gameSessionId, Guid checkpointId, CheckpointVerification verification);
    }
}
