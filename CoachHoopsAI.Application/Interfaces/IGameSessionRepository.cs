using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Interfaces
{
    public interface IGameSessionRepository
    {
        Task AddAsync(GameSession session);

        Task<GameSession?> GetByIdAsync(Guid id);

        // Overwrites the stored details and UpdatedUtc of an existing session. Id and
        // CreatedUtc are never changed. Returns false when no session has that Id.
        Task<bool> UpdateAsync(GameSession session);

        // Newest game date first, then newest created first. Page is 1-based; the
        // implementation clamps PageSize the same way analysis search does.
        Task<PagedResult<GameSession>> ListAsync(int page, int pageSize);
    }
}
