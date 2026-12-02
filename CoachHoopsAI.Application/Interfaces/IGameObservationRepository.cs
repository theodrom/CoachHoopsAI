using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameObservations;

namespace CoachHoopsAI.Application.Interfaces
{
    // Staff observations are append-only: there is no update or delete, so no one can
    // overwrite or remove another coach's view.
    public interface IGameObservationRepository
    {
        // All observations of one game, oldest first.
        Task<IReadOnlyList<GameObservation>> ListAsync(Guid gameSessionId);

        // The observation stored by this submission, if any.
        Task<GameObservation?> GetByOperationAsync(Guid gameSessionId, Guid operationId);

        // Inserts the observation. OperationExists when the game already has an
        // observation with this OperationId (enforced by a unique index, so this also
        // covers two concurrent retries); nothing is written then.
        Task<ObservationWriteStatus> AddAsync(GameObservation observation);
    }
}
