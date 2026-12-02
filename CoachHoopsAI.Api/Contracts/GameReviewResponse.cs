namespace CoachHoopsAI.Api.Contracts
{
    // GET /api/game-sessions/{sessionId}/review (M4C).
    public class GameReviewResponse
    {
        public GameSessionResponse Game { get; set; } = new();

        // Saved checkpoints in game order. Gaps between them are unobserved play.
        public List<ReviewTimelineEntryResponse> Timeline { get; set; } = new();

        // A comparison needs two saved checkpoints.
        public bool CanCompare { get; set; }

        // Staff review: how much of the recorded data has been verified. Each
        // timeline checkpoint carries its own status.
        public VerificationSummaryResponse Verification { get; set; } = new();
    }

    public class VerificationSummaryResponse
    {
        public int Total { get; set; }
        public int Verified { get; set; }
        public int NotVerified { get; set; }
        public int ChangedSinceVerified { get; set; }

        // NotVerified + ChangedSinceVerified.
        public int NeedsVerification { get; set; }

        // False for a game without checkpoints.
        public bool AllVerified { get; set; }
    }

    public class ReviewTimelineEntryResponse
    {
        public GameCheckpointResponse Checkpoint { get; set; } = new();

        // Game time played up to this checkpoint under the game's format, in whole
        // seconds (clocks are whole seconds and period lengths whole minutes).
        public int ElapsedGameSeconds { get; set; }

        // Game time since the previous checkpoint; null for the first.
        public int? SincePreviousSeconds { get; set; }

        // My team's score minus the opponent's.
        public int MyTeamMargin { get; set; }

        // Either side's score is lower than at the previous checkpoint.
        public bool ScoreDecreasedSincePrevious { get; set; }
    }

    // GET /api/game-sessions/{sessionId}/review/comparison?first=..&second=.. (M4C).
    public class CheckpointComparisonResponse
    {
        // The two checkpoints in game order, whatever order they were requested in.
        public GameCheckpointResponse From { get; set; } = new();
        public GameCheckpointResponse To { get; set; } = new();

        public int FromElapsedGameSeconds { get; set; }
        public int ToElapsedGameSeconds { get; set; }
        public int ElapsedGameSeconds { get; set; }

        // "Home" or "Away".
        public string MyTeam { get; set; } = "";

        // False when either side's cumulative score is lower at To. The points and the
        // margin change are then null, and the entries need review.
        public bool ScoresConsistent { get; set; }
        public List<string> DecreasedScoreSides { get; set; } = new();

        public int? HomePoints { get; set; }
        public int? AwayPoints { get; set; }
        public int? MyTeamPoints { get; set; }
        public int? OpponentPoints { get; set; }

        // My team's score minus the opponent's at each endpoint (always present), and
        // its change across the interval (null when the scores are inconsistent).
        public int FromMyTeamMargin { get; set; }
        public int ToMyTeamMargin { get; set; }
        public int? MyTeamMarginChange { get; set; }

        public IntervalTeamStatsResponse HomeStats { get; set; } = new();
        public IntervalTeamStatsResponse AwayStats { get; set; } = new();
    }

    public class IntervalTeamStatsResponse
    {
        // All 14 counts in box-score order.
        public List<IntervalCountResponse> Counts { get; set; } = new();

        public IntervalPercentageResponse FieldGoalPercentage { get; set; } = new();
        public IntervalPercentageResponse ThreePointPercentage { get; set; } = new();
        public IntervalPercentageResponse FreeThrowPercentage { get; set; } = new();
    }

    public class IntervalCountResponse
    {
        // A TeamStats field name, e.g. "PersonalFouls".
        public string Stat { get; set; } = "";
        public int? From { get; set; }
        public int? To { get; set; }

        // To - From; null unless Status is "Known".
        public int? Value { get; set; }

        // "Known", "Unknown" (missing at an endpoint), or "Decreased" (inconsistent).
        public string Status { get; set; } = "";
    }

    public class IntervalPercentageResponse
    {
        // "Available", "NoAttempts", "Unknown", or "Inconsistent" (more makes than attempts).
        public string Status { get; set; } = "";

        // 0..1 at full precision; null unless Status is "Available".
        public double? Value { get; set; }
    }
}
