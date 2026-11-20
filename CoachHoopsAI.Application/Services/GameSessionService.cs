using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Services
{
    // M4A: create, reopen, and correct game sessions. Validation happens at the API
    // boundary; this service owns identity (a new Id per create, never changed by an
    // update), timestamps, and (M4B) the format-lock rule.
    public sealed class GameSessionService(IGameSessionRepository repository) : IGameSessionService
    {
        // FormatLocked only ever goes from false to true, so at most one retry is
        // needed in practice; the bound just guarantees termination.
        internal const int MaxUpdateAttempts = 3;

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

        public async Task<GameSessionUpdateResult> UpdateAsync(Guid id, GameSessionDetails details)
        {
            ArgumentNullException.ThrowIfNull(details);

            for (var attempt = 1; attempt <= MaxUpdateAttempts; attempt++)
            {
                var existing = await repository.GetByIdAsync(id);
                if (existing == null)
                    return new GameSessionUpdateResult(GameSessionUpdateStatus.NotFound, null);

                if (!existing.AllowsFormatChangeTo(details.GameFormat))
                    return new GameSessionUpdateResult(GameSessionUpdateStatus.FormatLocked, existing);

                var updated = existing with
                {
                    Details = details,
                    UpdatedUtc = DateTime.UtcNow
                };

                // The repository only writes if FormatLocked is still what this check
                // saw; a first checkpoint saved in between yields Conflict, and the
                // rule is checked again against the locked session.
                switch (await repository.UpdateAsync(updated))
                {
                    case GameSessionWriteStatus.Updated:
                        return new GameSessionUpdateResult(GameSessionUpdateStatus.Updated, updated);
                    case GameSessionWriteStatus.NotFound:
                        return new GameSessionUpdateResult(GameSessionUpdateStatus.NotFound, null);
                    case GameSessionWriteStatus.Conflict:
                        continue;
                }
            }

            throw new InvalidOperationException(
                $"Game session {id} could not be updated after {MaxUpdateAttempts} attempts because its format lock kept changing.");
        }
    }
}
