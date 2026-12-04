using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.GameSummaries;

namespace CoachHoopsAI.Application.Models
{
    // Result of IGameSummaryRepository.CreateAsync / UpdateAsync.
    public enum GameSummaryWriteStatus
    {
        Written,

        // Create: the game already has a summary (unique index). Nothing was written.
        SummaryExists,

        // Update: the stored version is no longer the expected one. Nothing was written.
        VersionChanged,

        // The write re-derived the evidence while holding the game's session row and its
        // fingerprint differed: the data changed after the service read it. Nothing was
        // written.
        EvidenceChanged,

        // The game no longer exists. Nothing was written.
        GameNotFound
    }

    // How the saved summary relates to the game's data now.
    public enum GameSummaryStatus
    {
        // No summary is saved for the game.
        None,

        // The current data gives exactly the evidence the summary was saved with.
        UpToDate,

        // A checkpoint was added, corrected or is gone, or the team details changed. The
        // saved text stays readable until a refresh replaces it.
        DataChanged
    }

    // GET: the game's saved summary (if any) and how it relates to the data now.
    public sealed record GameSummaryState(
        GameSession Session,
        int CheckpointCount,
        GameSummary? Saved,
        GameSummaryStatus Status,
        IReadOnlyList<GameSummaryLine> ChangesSinceSaved,
        IReadOnlyList<GameSummaryCheckpointVerification> Verification)
    {
        // A summary needs at least one recorded checkpoint.
        public bool CanCreate => CheckpointCount > 0;
    }

    public enum GameSummarySaveStatus
    {
        // The first summary of the game was saved (version 1).
        Created,

        // The summary was refreshed: a new version replaced the stored one.
        Updated,

        // This save was already applied (a retry after a lost response). Nothing new
        // was written; Summary is that version.
        AlreadySaved,

        // The stored summary already reflects the current data. Nothing was written: the
        // version and its change note stay as they are.
        Unchanged,

        // Another save committed after the version the coach opened. Nothing was
        // written; Summary is the newer version.
        SummaryConflict,

        // The game has no checkpoint, so there is nothing to summarize.
        NoCheckpoints,

        // The recorded data changed during every attempt to save. Nothing was written.
        EvidenceKeptChanging,

        SessionNotFound
    }

    public sealed record GameSummarySaveResult(GameSummarySaveStatus Status, GameSummary? Summary = null);
}
