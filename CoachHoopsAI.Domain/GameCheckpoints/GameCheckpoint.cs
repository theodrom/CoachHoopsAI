namespace CoachHoopsAI.Domain.GameCheckpoints
{
    // A saved checkpoint (M4B): the cumulative state of one game session at one
    // moment. There is at most one checkpoint per session, period, and clock.
    // Checkpoints can be added in any order (e.g. filling gaps after the game) and
    // corrected explicitly; a correction replaces the Entry but keeps Id, Source,
    // and CreatedUtc.
    //
    // Staff review: Revision identifies the version of the recorded data. It starts
    // at 1 and every correction that changes the entry creates the next revision.
    // A staff verification records the revision that was actually checked, so a
    // correction after it automatically leaves the checkpoint "changed since
    // verified" - nothing has to remember to clear the verification. Staff
    // verification is unrelated to Source: "Confirm period end" is a capture action.
    public sealed record GameCheckpoint
    {
        public required Guid Id { get; init; }
        public required Guid GameSessionId { get; init; }
        public required CheckpointSource Source { get; init; }
        public required DateTime CreatedUtc { get; init; }

        // Null until the checkpoint is first corrected.
        public DateTime? CorrectedUtc { get; init; }

        public required CheckpointEntry Entry { get; init; }

        // The version of Entry. 1 when first saved; +1 per correction.
        public int Revision { get; init; } = FirstRevision;

        // The latest staff verification, if any. It stays recorded after a
        // correction, but then refers to an earlier revision and is no longer current.
        public CheckpointVerification? Verification { get; init; }

        public const int FirstRevision = 1;

        public CheckpointVerificationStatus VerificationStatus =>
            Verification == null ? CheckpointVerificationStatus.NotVerified
            : Verification.Revision == Revision ? CheckpointVerificationStatus.Verified
            : CheckpointVerificationStatus.ChangedSinceVerified;

        // A correction: the new entry becomes the next revision.
        public GameCheckpoint Corrected(CheckpointEntry entry, DateTime correctedUtc)
        {
            ArgumentNullException.ThrowIfNull(entry);
            return this with { Entry = entry, CorrectedUtc = correctedUtc, Revision = Revision + 1 };
        }

        // Records that staff checked the current revision.
        public GameCheckpoint Verified(DateTime verifiedUtc) =>
            this with { Verification = new CheckpointVerification { Revision = Revision, VerifiedUtc = verifiedUtc } };
    }
}
