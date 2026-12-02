namespace CoachHoopsAI.Domain.GameCheckpoints
{
    // Staff verification of a checkpoint's recorded data: which revision was checked,
    // and when. Who checked it is not recorded yet - the app has no authenticated
    // staff identity, and a typed name must not stand in for one.
    public sealed record CheckpointVerification
    {
        public required int Revision { get; init; }
        public required DateTime VerifiedUtc { get; init; }
    }

    // Derived from a checkpoint's Revision and its Verification; never stored.
    public enum CheckpointVerificationStatus
    {
        // No staff member has verified this checkpoint (every checkpoint saved before
        // staff review existed starts here).
        NotVerified,

        // The current revision was verified.
        Verified,

        // An earlier revision was verified, then the checkpoint was corrected. The
        // current data has not been checked.
        ChangedSinceVerified
    }

    // How much of a game's recorded data staff have verified.
    public sealed record CheckpointVerificationSummary
    {
        public required int Total { get; init; }
        public required int Verified { get; init; }
        public required int NotVerified { get; init; }
        public required int ChangedSinceVerified { get; init; }

        // Checkpoints whose current data still needs checking.
        public int NeedsVerification => NotVerified + ChangedSinceVerified;

        // False for a game without checkpoints: there is nothing verified yet.
        public bool AllVerified => Total > 0 && NeedsVerification == 0;

        public static CheckpointVerificationSummary Of(IEnumerable<GameCheckpoint> checkpoints)
        {
            ArgumentNullException.ThrowIfNull(checkpoints);
            var statuses = checkpoints.Select(c => c.VerificationStatus).ToList();
            return new CheckpointVerificationSummary
            {
                Total = statuses.Count,
                Verified = statuses.Count(s => s == CheckpointVerificationStatus.Verified),
                NotVerified = statuses.Count(s => s == CheckpointVerificationStatus.NotVerified),
                ChangedSinceVerified = statuses.Count(s => s == CheckpointVerificationStatus.ChangedSinceVerified)
            };
        }
    }
}
