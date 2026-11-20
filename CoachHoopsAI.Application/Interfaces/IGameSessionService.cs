using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Interfaces
{
    public interface IGameSessionService
    {
        // Always generates a new Id, even for a game with the same teams and date as
        // an existing one - two such games are distinct sessions.
        Task<GameSession> CreateAsync(GameSessionDetails details);

        Task<GameSession?> GetAsync(Guid id);

        Task<PagedResult<GameSession>> ListAsync(int page, int pageSize);

        // Replaces the session's details, keeping its Id and CreatedUtc.
        // Returns null when no session has that Id.
        Task<GameSession?> UpdateAsync(Guid id, GameSessionDetails details);
    }
}
