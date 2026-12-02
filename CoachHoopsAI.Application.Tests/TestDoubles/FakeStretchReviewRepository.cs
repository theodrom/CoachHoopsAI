using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.StretchReviews;

namespace CoachHoopsAI.Application.Tests.TestDoubles;

// In-memory stand-in for the EF repository, including its unique (game, pair) index,
// the conditional update on the expected version, and (when EvidenceGuard is set) the
// evidence re-check the real write makes while it holds the evidence rows.
public class FakeStretchReviewRepository : IStretchReviewRepository
{
    public List<StretchReviewDraft> Store { get; } = new();

    // Runs once at the start of the next CreateAsync/UpdateAsync, after the service
    // checked - lets a test simulate a concurrent save committing first.
    public Action<FakeStretchReviewRepository>? BeforeWrite { get; set; }

    // The real write's evidence guard: re-derives the draft's evidence from the stored
    // data and returns Written when its fingerprint is unchanged, otherwise
    // EvidenceChanged, CheckpointMissing or GameNotFound. Runs after BeforeWrite, before
    // the write. Null: always Written.
    public Func<StretchReviewDraft, StretchReviewWriteStatus>? EvidenceGuard { get; set; }

    public int Writes { get; private set; }

    public Task<StretchReviewDraft?> GetAsync(Guid gameSessionId, StretchPair pair) =>
        Task.FromResult(Store.SingleOrDefault(d => d.GameSessionId == gameSessionId && d.Pair == pair));

    public Task<IReadOnlyList<StretchReviewDraft>> ListAsync(Guid gameSessionId) =>
        Task.FromResult<IReadOnlyList<StretchReviewDraft>>(Store
            .Where(d => d.GameSessionId == gameSessionId)
            .OrderByDescending(d => d.SavedUtc)
            .ToList());

    public Task<StretchReviewWriteStatus> CreateAsync(StretchReviewDraft draft)
    {
        RunBeforeWrite();
        if (Guard(draft) is { } refused)
            return Task.FromResult(refused);
        if (Store.Any(d => d.GameSessionId == draft.GameSessionId && d.Pair == draft.Pair))
            return Task.FromResult(StretchReviewWriteStatus.PairExists);

        Store.Add(draft);
        Writes++;
        return Task.FromResult(StretchReviewWriteStatus.Written);
    }

    public Task<StretchReviewWriteStatus> UpdateAsync(StretchReviewDraft draft, int expectedVersion)
    {
        RunBeforeWrite();
        if (Guard(draft) is { } refused)
            return Task.FromResult(refused);
        var index = Store.FindIndex(d => d.Id == draft.Id && d.GameSessionId == draft.GameSessionId && d.Version == expectedVersion);
        if (index < 0)
            return Task.FromResult(StretchReviewWriteStatus.VersionChanged);

        // Id, game, pair and CreatedUtc never change.
        var stored = Store[index];
        Store[index] = draft with { Id = stored.Id, GameSessionId = stored.GameSessionId, Pair = stored.Pair, CreatedUtc = stored.CreatedUtc };
        Writes++;
        return Task.FromResult(StretchReviewWriteStatus.Written);
    }

    private StretchReviewWriteStatus? Guard(StretchReviewDraft draft) =>
        EvidenceGuard?.Invoke(draft) is { } status && status != StretchReviewWriteStatus.Written ? status : null;

    private void RunBeforeWrite()
    {
        var hook = BeforeWrite;
        BeforeWrite = null;
        hook?.Invoke(this);
    }
}
