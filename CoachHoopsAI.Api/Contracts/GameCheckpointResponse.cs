namespace CoachHoopsAI.Api.Contracts
{
    public class GameCheckpointResponse
    {
        public Guid Id { get; set; }
        public Guid GameSessionId { get; set; }

        public GameTimingDto Timing { get; set; } = new();

        public int HomeScore { get; set; }
        public int AwayScore { get; set; }

        // Every field is present; null means "not recorded".
        public CheckpointTeamStatsDto HomeStats { get; set; } = new();
        public CheckpointTeamStatsDto AwayStats { get; set; } = new();

        // "Manual" or "PeriodEnd" - how the checkpoint was first captured.
        public string Source { get; set; } = "";

        public DateTime CreatedUtc { get; set; }

        // Null until the checkpoint is corrected.
        public DateTime? CorrectedUtc { get; set; }

        // Staff review: the version of the recorded data (1 when saved, +1 per
        // correction). Send it back to verify exactly this version.
        public int Revision { get; set; }

        public CheckpointVerificationResponse Verification { get; set; } = new();
    }

    // Staff verification of a checkpoint's recorded data. Not the same as a
    // "PeriodEnd" Source, which only says how the checkpoint was captured.
    public class CheckpointVerificationResponse
    {
        // "NotVerified", "Verified" (the current revision was checked), or
        // "ChangedSinceVerified" (corrected after an earlier revision was checked).
        public string Status { get; set; } = "";

        // The revision the latest verification checked, and when; null if never
        // verified. Who verified is not recorded (no staff sign-in yet).
        public int? VerifiedRevision { get; set; }
        public DateTime? VerifiedUtc { get; set; }
    }

    // PUT /api/game-sessions/{sessionId}/checkpoints/{checkpointId}/verification
    public class CheckpointVerificationRequest
    {
        // The revision the staff member checked (GameCheckpointResponse.Revision).
        public int? Revision { get; set; }
    }
}
