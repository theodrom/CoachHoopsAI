using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Tests.TestDoubles;

// In-memory stand-in for the EF repository. Mirrors its contract: Update never
// changes Id or CreatedUtc, and returns false for an unknown Id.
public class FakeGameSessionRepository : IGameSessionRepository
{
    public Dictionary<Guid, GameSession> Store { get; } = new();

    public Task AddAsync(GameSession session)
    {
        Store.Add(session.Id, session);
        return Task.CompletedTask;
    }

    public Task<GameSession?> GetByIdAsync(Guid id) =>
        Task.FromResult(Store.TryGetValue(id, out var s) ? s : null);

    public Task<bool> UpdateAsync(GameSession session)
    {
        if (!Store.TryGetValue(session.Id, out var existing))
            return Task.FromResult(false);

        Store[session.Id] = existing with { Details = session.Details, UpdatedUtc = session.UpdatedUtc };
        return Task.FromResult(true);
    }

    public Task<PagedResult<GameSession>> ListAsync(int page, int pageSize) =>
        Task.FromResult(new PagedResult<GameSession>
        {
            Page = page,
            PageSize = pageSize,
            Total = Store.Count,
            Items = Store.Values.ToList()
        });
}
