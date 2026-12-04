using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSummaries;

namespace CoachHoopsAI.Application.Tests.TestDoubles;

// In-memory stand-in for the EF repository, including its unique game index, the
// conditional update on the expected version, and (when EvidenceGuard is set) the
// evidence re-check the real write makes while it holds the game's session row.
public class FakeGameSummaryRepository : IGameSummaryRepository
{
    public List<GameSummary> Store { get; } = new();

    // Runs at the start of the next CreateAsync/UpdateAsync, after the service read the
    // data - lets a test commit a concurrent change first. Each hook runs once.
    public Queue<Action> BeforeWrite { get; } = new();

    // The real write's evidence guard: re-derives the evidence from the stored data and
    // returns Written when its fingerprint is unchanged. Null: always Written.
    public Func<GameSummary, GameSummaryWriteStatus>? EvidenceGuard { get; set; }

    public int Writes { get; private set; }
    public int WriteAttempts { get; private set; }

    public Task<GameSummary?> GetAsync(Guid gameSessionId) =>
        Task.FromResult(Store.SingleOrDefault(s => s.GameSessionId == gameSessionId));

    public Task<GameSummaryWriteStatus> CreateAsync(GameSummary summary)
    {
        if (Before(summary) is { } refused)
            return Task.FromResult(refused);
        if (Store.Any(s => s.GameSessionId == summary.GameSessionId))
            return Task.FromResult(GameSummaryWriteStatus.SummaryExists);

        Store.Add(summary);
        Writes++;
        return Task.FromResult(GameSummaryWriteStatus.Written);
    }

    public Task<GameSummaryWriteStatus> UpdateAsync(GameSummary summary, int expectedVersion)
    {
        if (Before(summary) is { } refused)
            return Task.FromResult(refused);
        var index = Store.FindIndex(s => s.Id == summary.Id && s.GameSessionId == summary.GameSessionId && s.Version == expectedVersion);
        if (index < 0)
            return Task.FromResult(GameSummaryWriteStatus.VersionChanged);

        var stored = Store[index];
        Store[index] = summary with { Id = stored.Id, GameSessionId = stored.GameSessionId, CreatedUtc = stored.CreatedUtc };
        Writes++;
        return Task.FromResult(GameSummaryWriteStatus.Written);
    }

    private GameSummaryWriteStatus? Before(GameSummary summary)
    {
        WriteAttempts++;
        if (BeforeWrite.TryDequeue(out var hook))
            hook();
        return EvidenceGuard?.Invoke(summary) is { } status && status != GameSummaryWriteStatus.Written ? status : null;
    }
}
