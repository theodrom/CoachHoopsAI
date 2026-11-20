using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Services
{
    // M4A: create, reopen, and correct game sessions. Validation happens at the API
    // boundary; this service owns identity (a new Id per create, never changed by an
    // update) and timestamps.
    public sealed class GameSessionService(IGameSessionRepository repository) : IGameSessionService
    {
        public async Task<GameSession> CreateAsync(GameSessionDetails details)
        {
            ArgumentNullException.ThrowIfNull(details);

            var now = DateTime.UtcNow;
            var session = new GameSession
            {
                Id = Guid.NewGuid(),
                CreatedUtc = now,
                UpdatedUtc = now,
                Details = details
            };

            await repository.AddAsync(session);
            return session;
        }

        public Task<GameSession?> GetAsync(Guid id) => repository.GetByIdAsync(id);

        public Task<PagedResult<GameSession>> ListAsync(int page, int pageSize) =>
            repository.ListAsync(page, pageSize);

        public async Task<GameSession?> UpdateAsync(Guid id, GameSessionDetails details)
        {
            ArgumentNullException.ThrowIfNull(details);

            var existing = await repository.GetByIdAsync(id);
            if (existing == null)
                return null;

            var updated = existing with
            {
                Details = details,
                UpdatedUtc = DateTime.UtcNow
            };

            return await repository.UpdateAsync(updated) ? updated : null;
        }
    }
}
