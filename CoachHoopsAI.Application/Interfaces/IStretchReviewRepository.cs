using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.StretchReviews;

namespace CoachHoopsAI.Application.Interfaces
{
    // Saved stretch-review drafts: at most one per game and checkpoint pair (a unique
    // index), replaced only by a save that names the version it replaces.
    //
    // Both writes are guarded by the draft's evidence: in the same transaction as the
    // write, the repository holds the game's session row and both checkpoint rows (the
    // rows every writer of that evidence must also hold), re-derives the evidence with
    // StretchEvidence.ForPair, and writes only if its fingerprint is still
    // draft.EvidenceFingerprint. So an evidence change either commits before the write
    // (EvidenceChanged/CheckpointMissing, nothing written) or waits until it commits.
    public interface IStretchReviewRepository
    {
        Task<StretchReviewDraft?> GetAsync(Guid gameSessionId, StretchPair pair);

        // The game's saved drafts, most recently saved first.
        Task<IReadOnlyList<StretchReviewDraft>> ListAsync(Guid gameSessionId);

        // Inserts a first draft. PairExists when the game already has one for the pair
        // (also when a concurrent save created it first); EvidenceChanged,
        // CheckpointMissing or GameNotFound per the evidence guard; nothing is written
        // then.
        Task<StretchReviewWriteStatus> CreateAsync(StretchReviewDraft draft);

        // Replaces the stored draft's content with draft (Id, game, pair and CreatedUtc
        // never change), atomically and only if the stored version is still
        // expectedVersion (otherwise VersionChanged) and the evidence guard passes.
        // Otherwise nothing is written.
        Task<StretchReviewWriteStatus> UpdateAsync(StretchReviewDraft draft, int expectedVersion);
    }
}
