using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameObservations;

namespace CoachHoopsAI.Application.Tests.TestDoubles;

// In-memory, append-only stand-in for the EF repository, including its unique
// (game, operation id) index.
public class FakeGameObservationRepository : IGameObservationRepository
{
    public List<GameObservation> Store { get; } = new();

    // Runs once just before an insert, e.g. to let a concurrent retry win the index.
    public Action<FakeGameObservationRepository>? BeforeAdd { get; set; }

    public Task<IReadOnlyList<GameObservation>> ListAsync(Guid gameSessionId) =>
        Task.FromResult<IReadOnlyList<GameObservation>>(Store.Where(o => o.GameSessionId == gameSessionId).ToList());

    public Task<GameObservation?> GetByOperationAsync(Guid gameSessionId, Guid operationId) =>
        Task.FromResult(Store.SingleOrDefault(o => o.GameSessionId == gameSessionId && o.OperationId == operationId));

    public Task<ObservationWriteStatus> AddAsync(GameObservation observation)
    {
        BeforeAdd?.Invoke(this);

        if (Store.Any(o => o.GameSessionId == observation.GameSessionId && o.OperationId == observation.OperationId))
            return Task.FromResult(ObservationWriteStatus.OperationExists);

        Store.Add(observation);
        return Task.FromResult(ObservationWriteStatus.Added);
    }
}
