using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSummaries;

namespace CoachHoopsAI.Application.Interfaces
{
    // Saved post-game summaries: at most one per game (a unique index), replaced only by
    // a save that names the version it replaces.
    //
    // Both writes are guarded by the summary's evidence: in one transaction the
    // repository first claims the game's session row (the row every supported writer of
    // that evidence - checkpoint saves and corrections, game-detail updates - claims or
    // updates before it commits), then re-reads the game and its checkpoints, re-derives
    // the evidence with GameSummaryEvidence.For, and writes only if its fingerprint is
    // still summary.EvidenceFingerprint. So a change to the evidence either commits
    // before the write (EvidenceChanged, nothing written) or waits until it commits (the
    // saved summary is then reported as stale).
    public interface IGameSummaryRepository
    {
        Task<GameSummary?> GetAsync(Guid gameSessionId);

        // Inserts the first version. SummaryExists when the game already has one (also
        // when a concurrent save created it first); EvidenceChanged or GameNotFound per
        // the evidence guard; nothing is written then.
        Task<GameSummaryWriteStatus> CreateAsync(GameSummary summary);

        // Replaces the stored summary's content (Id, game and CreatedUtc never change),
        // atomically and only if the stored version is still expectedVersion (otherwise
        // VersionChanged) and the evidence guard passes. Otherwise nothing is written.
        Task<GameSummaryWriteStatus> UpdateAsync(GameSummary summary, int expectedVersion);
    }
}
