using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameObservations;

namespace CoachHoopsAI.Application.Services
{
    // Staff review: append-only observations about a game. Format-independent input
    // checks (required, lengths) happen at the API boundary; this service owns
    // identity and timestamps and never edits an existing observation, so differing
    // views stay side by side.
    public sealed class GameObservationService(
        IGameSessionRepository sessions,
        IGameObservationRepository observations) : IGameObservationService
    {
        public async Task<IReadOnlyList<GameObservation>?> ListAsync(Guid gameSessionId)
        {
            if (await sessions.GetByIdAsync(gameSessionId) == null)
                return null;

            return (await observations.ListAsync(gameSessionId))
                .OrderBy(o => o.CreatedUtc)
                .ThenBy(o => o.Id)
                .ToList();
        }

        // A retry of a submission (same operationId) returns the stored original. The
        // unique (game, operationId) index decides between two concurrent retries.
        public async Task<ObservationAddResult> AddAsync(Guid gameSessionId, Guid operationId, string authorName, string text)
        {
            if (operationId == Guid.Empty)
                throw new ArgumentException("An operation id is required.", nameof(operationId));
            ArgumentException.ThrowIfNullOrWhiteSpace(authorName);
            ArgumentException.ThrowIfNullOrWhiteSpace(text);

            if (await sessions.GetByIdAsync(gameSessionId) == null)
                return new ObservationAddResult(ObservationAddStatus.SessionNotFound);

            var existing = await observations.GetByOperationAsync(gameSessionId, operationId);
            if (existing != null)
                return MatchExisting(existing, authorName, text);

            var observation = new GameObservation
            {
                Id = Guid.NewGuid(),
                GameSessionId = gameSessionId,
                OperationId = operationId,
                AuthorName = authorName.Trim(),
                Text = text.Trim(),
                CreatedUtc = DateTime.UtcNow
            };

            if (await observations.AddAsync(observation) == ObservationWriteStatus.Added)
                return new ObservationAddResult(ObservationAddStatus.Added, observation);

            // A concurrent retry of the same submission stored it first.
            var winner = await observations.GetByOperationAsync(gameSessionId, operationId)
                ?? throw new InvalidOperationException("An observation with this operation id exists but could not be read.");
            return MatchExisting(winner, authorName, text);
        }

        private static ObservationAddResult MatchExisting(GameObservation existing, string authorName, string text) =>
            existing.HasSameContentAs(authorName, text)
                ? new ObservationAddResult(ObservationAddStatus.AlreadyAdded, existing)
                : new ObservationAddResult(ObservationAddStatus.OperationIdReused, existing);
    }
}
