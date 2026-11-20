using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Tests.TestDoubles;

// In-memory stand-in for the EF repository. Mirrors its contract: Update never
// changes Id, CreatedUtc, or FormatLocked, returns NotFound for an unknown Id, and
// returns Conflict when the stored FormatLocked differs from the caller's value.
public class FakeGameSessionRepository : IGameSessionRepository
{
    public Dictionary<Guid, GameSession> Store { get; } = new();

    // Runs at the start of each UpdateAsync - lets a test simulate a first
    // checkpoint locking the format between the service's read and its write.
    public Action<FakeGameSessionRepository, GameSession>? BeforeUpdate { get; set; }

    public int UpdateCalls { get; private set; }

    public Task AddAsync(GameSession session)
    {
        Store.Add(session.Id, session);
        return Task.CompletedTask;
    }

    public Task<GameSession?> GetByIdAsync(Guid id) =>
        Task.FromResult(Store.TryGetValue(id, out var s) ? s : null);

    public Task<GameSessionWriteStatus> UpdateAsync(GameSession session)
    {
        UpdateCalls++;
        BeforeUpdate?.Invoke(this, session);

        if (!Store.TryGetValue(session.Id, out var existing))
            return Task.FromResult(GameSessionWriteStatus.NotFound);

        if (existing.FormatLocked != session.FormatLocked)
            return Task.FromResult(GameSessionWriteStatus.Conflict);

        Store[session.Id] = existing with { Details = session.Details, UpdatedUtc = session.UpdatedUtc };
        return Task.FromResult(GameSessionWriteStatus.Updated);
    }

    public void LockFormat(Guid id) => Store[id] = Store[id] with { FormatLocked = true };

    public Task<PagedResult<GameSession>> ListAsync(int page, int pageSize) =>
        Task.FromResult(new PagedResult<GameSession>
        {
            Page = page,
            PageSize = pageSize,
            Total = Store.Count,
            Items = Store.Values.ToList()
        });
}
