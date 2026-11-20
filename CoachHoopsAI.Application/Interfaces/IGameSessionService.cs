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

        // Replaces the session's details, keeping its Id and CreatedUtc. Once the game
        // has checkpoints, a change to the format's time structure is rejected
        // (FormatLocked) while every other detail stays editable.
        Task<GameSessionUpdateResult> UpdateAsync(Guid id, GameSessionDetails details);
    }
}
