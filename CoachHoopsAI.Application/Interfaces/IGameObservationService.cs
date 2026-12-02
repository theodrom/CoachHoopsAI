using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameObservations;

namespace CoachHoopsAI.Application.Interfaces
{
    // Staff review: coaches' own observations about a game, kept side by side.
    public interface IGameObservationService
    {
        // Oldest first. Null when the game does not exist.
        Task<IReadOnlyList<GameObservation>?> ListAsync(Guid gameSessionId);

        // Adds a new observation; existing ones are never changed. operationId
        // identifies this submission: retrying it returns the original (AlreadyAdded)
        // instead of storing a duplicate. authorName is self-declared (not a verified
        // identity).
        Task<ObservationAddResult> AddAsync(Guid gameSessionId, Guid operationId, string authorName, string text);
    }
}
