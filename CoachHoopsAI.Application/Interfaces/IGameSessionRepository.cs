using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Interfaces
{
    public interface IGameSessionRepository
    {
        Task AddAsync(GameSession session);

        Task<GameSession?> GetByIdAsync(Guid id);

        // Overwrites the stored details and UpdatedUtc of an existing session. Id,
        // CreatedUtc, and FormatLocked are never changed. The write only happens if
        // the stored FormatLocked still equals session.FormatLocked - the value the
        // caller checked the format-lock rule against - and returns Conflict
        // otherwise, so a format edit cannot slip in after the first checkpoint.
        Task<GameSessionWriteStatus> UpdateAsync(GameSession session);

        // Newest game date first, then newest created first. Page is 1-based; the
        // implementation clamps PageSize the same way analysis search does.
        Task<PagedResult<GameSession>> ListAsync(int page, int pageSize);
    }
}
