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

        // Replaces the stored checkpoint's Entry and CorrectedUtc (Id, session, Source,
        // and CreatedUtc never change), under the same format guarantee as AddAsync.
        Task<CheckpointWriteStatus> UpdateAsync(GameCheckpoint checkpoint, GameFormat validatedFormat);
    }
}
