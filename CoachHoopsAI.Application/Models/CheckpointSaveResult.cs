using CoachHoopsAI.Domain.GameCheckpoints;

namespace CoachHoopsAI.Application.Models
{
    // Result of IGameCheckpointRepository.AddAsync/UpdateAsync.
    public enum CheckpointWriteStatus
    {
        Written,
        SessionNotFound,
        CheckpointNotFound,

        // The session's format no longer has the time structure the checkpoint was
        // validated against. Nothing was written; the caller re-validates.
        FormatChanged,

        // Another checkpoint already holds this session, period, and clock (enforced
        // by a unique index, so this also covers concurrent saves).
        MomentOccupied,

        // Update: the stored checkpoint is no longer the revision the correction was
        // based on (another correction committed first). Nothing was written; the
        // caller re-reads, and reports a RevisionConflict.
        RevisionChanged
    }

    public enum CheckpointSaveStatus
    {
        // Save: a new checkpoint was stored.
        Created,

        // Save: an equal checkpoint already existed at that moment (e.g. a retried
        // request). Nothing new was stored; Checkpoint is the existing one.
        AlreadySaved,

        // Correct: the checkpoint was changed.
        Corrected,

        // Correct: the submitted entry equals the stored one; nothing changed.
        Unchanged,

        SessionNotFound,
        CheckpointNotFound,

        // The period/clock is not valid for this game (Error says why).
        InvalidTiming,

        // A different checkpoint already holds that moment. Checkpoint is that
        // existing checkpoint, which the coach should edit instead.
        MomentOccupied,

        // A period-end confirmation for a game with period-end capture turned off.
        PeriodEndCaptureDisabled,

        // The game format kept changing while saving; the coach can retry.
        FormatChanged,

        // Correct: the checkpoint was corrected by someone else after the coach opened
        // the revision they edited. Nothing was written; Checkpoint is the current
        // version, for the coach to review before deciding to reapply their edit.
        RevisionConflict
    }

    public sealed record CheckpointSaveResult(CheckpointSaveStatus Status, GameCheckpoint? Checkpoint = null, string? Error = null);
}
