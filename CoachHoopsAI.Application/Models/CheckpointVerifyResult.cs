using CoachHoopsAI.Domain.GameCheckpoints;

namespace CoachHoopsAI.Application.Models
{
    // Result of IGameCheckpointRepository.VerifyAsync.
    public enum CheckpointVerifyWriteStatus
    {
        Written,
        CheckpointNotFound,

        // The stored revision is no longer the one being verified. Nothing was written.
        RevisionChanged
    }

    public enum CheckpointVerifyStatus
    {
        // The revision was verified now.
        Verified,

        // That revision was already verified; nothing changed (a safe retry).
        AlreadyVerified,

        SessionNotFound,
        CheckpointNotFound,

        // The checkpoint was corrected after the staff member loaded it: the data they
        // checked is no longer current, so nothing was verified. Checkpoint is the
        // current version, to be checked instead.
        RevisionChanged
    }

    public sealed record CheckpointVerifyResult(CheckpointVerifyStatus Status, GameCheckpoint? Checkpoint = null);
}
