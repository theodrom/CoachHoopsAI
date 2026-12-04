using CoachHoopsAI.Domain.GameCheckpoints;

namespace CoachHoopsAI.Domain.GameSummaries
{
    // The saved post-game summary of one game: at most one per game. It holds the
    // evidence it was written from (with its fingerprint), the text exactly as written,
    // a reference snapshot of the checkpoints' verification captured while it was
    // prepared, and the note of what changed since the previous version.
    //
    // There is no author and no approval status. Version starts at 1 and increases with
    // every refresh; a refresh names the version it replaces, so it never overwrites a
    // version it did not see. LastOperationId is the client-generated id of the save
    // that wrote this version: a retry of that save is recognized and changes nothing.
    public sealed record GameSummary
    {
        public const int FirstVersion = 1;

        public required Guid Id { get; init; }
        public required Guid GameSessionId { get; init; }
        public required int Version { get; init; }

        // Which writer produced Document (GameSummaryWriter.Generator).
        public required string Generator { get; init; }

        public required GameSummaryEvidence Evidence { get; init; }
        public required string EvidenceFingerprint { get; init; }
        public required GameSummaryDocument Document { get; init; }

        // The verification of each checkpoint the summary used, captured while the
        // summary was prepared (the service's read, before the write transaction). The
        // write re-checks the revisions, not verification, so a verification committed
        // in between is not in it. Reference only: it is not part of the text or the
        // fingerprint, and the verification shown to coaches is always read from the
        // current data against the revision the summary used
        // (GameSummaryVerification.Current).
        public required IReadOnlyList<GameSummaryVerificationAtSave> VerificationAtSave { get; init; }

        // What changed in the recorded data since the previous version. Null for the
        // first version. Replaced only by the next successful refresh.
        public GameSummaryChangeNote? ChangeNote { get; init; }

        public required DateTime CreatedUtc { get; init; }
        public required DateTime SavedUtc { get; init; }
        public required Guid LastOperationId { get; init; }
    }

    public sealed record GameSummaryVerificationAtSave
    {
        public required Guid CheckpointId { get; init; }
        public required int Revision { get; init; }
        public required CheckpointVerificationStatus Status { get; init; }

        // The revision the latest verification had checked, if any.
        public int? VerifiedRevision { get; init; }

        public static GameSummaryVerificationAtSave Of(GameCheckpoint checkpoint)
        {
            ArgumentNullException.ThrowIfNull(checkpoint);
            return new GameSummaryVerificationAtSave
            {
                CheckpointId = checkpoint.Id,
                Revision = checkpoint.Revision,
                Status = checkpoint.VerificationStatus,
                VerifiedRevision = checkpoint.Verification?.Revision
            };
        }
    }

    // What changed between the evidence of the previous version and this one, in words.
    // TextChanged is false when a checkpoint was corrected but the summary reads the
    // same (e.g. a box-score count of an earlier checkpoint).
    public sealed record GameSummaryChangeNote
    {
        public required int FromVersion { get; init; }
        public required bool TextChanged { get; init; }
        public required IReadOnlyList<GameSummaryLine> Lines { get; init; }
    }

    // How a checkpoint the summary used relates to the data now, for verification.
    public enum GameSummaryVerificationState
    {
        // The checkpoint still has the revision the summary used, and staff verified
        // that revision.
        Verified,

        // The checkpoint still has the revision the summary used, and that revision has
        // not been verified (an earlier revision may have been).
        NotVerified,

        // The checkpoint was corrected after the summary was saved. The summary's text
        // shows an older revision, so no verification of the current data applies to it.
        ChangedSinceSummary,

        // The checkpoint no longer exists.
        NoLongerRecorded
    }

    public sealed record GameSummaryCheckpointVerification
    {
        public required Guid CheckpointId { get; init; }

        // The revision the summary used.
        public required int Revision { get; init; }

        public required GameSummaryVerificationState State { get; init; }

        // The checkpoint's current revision; null when it no longer exists.
        public int? CurrentRevision { get; init; }
    }

    public static class GameSummaryVerification
    {
        // The current verification of every checkpoint the summary used, in the
        // summary's game order. "Verified" requires that the checkpoint still has the
        // revision the summary used AND that exactly that revision was verified, so
        // verifying a newer revision can never make the older saved text look verified.
        public static IReadOnlyList<GameSummaryCheckpointVerification> Current(
            GameSummaryEvidence used, IEnumerable<GameCheckpoint> current)
        {
            ArgumentNullException.ThrowIfNull(used);
            ArgumentNullException.ThrowIfNull(current);

            var byId = current.ToDictionary(c => c.Id);
            return used.Checkpoints.Select(c =>
            {
                if (!byId.TryGetValue(c.Id, out var now))
                    return new GameSummaryCheckpointVerification
                    {
                        CheckpointId = c.Id, Revision = c.Revision, State = GameSummaryVerificationState.NoLongerRecorded
                    };

                var state = now.Revision != c.Revision ? GameSummaryVerificationState.ChangedSinceSummary
                    : now.Verification?.Revision == c.Revision ? GameSummaryVerificationState.Verified
                    : GameSummaryVerificationState.NotVerified;
                return new GameSummaryCheckpointVerification
                {
                    CheckpointId = c.Id, Revision = c.Revision, State = state, CurrentRevision = now.Revision
                };
            }).ToList();
        }
    }
}
