namespace CoachHoopsAI.Domain.GameCheckpoints
{
    // Optional cumulative box-score counts for one side at a checkpoint. Mirrors
    // CoachHoopsAI.Domain.Entities.TeamStats field-for-field, but every count is
    // nullable: null means "not recorded" and is never treated as zero. A coach can
    // record some counts (say, fouls only) and leave the rest unknown.
    //
    // The checkpoint's own score is authoritative. Points here, when known, is a
    // box-score count that must agree with that score.
    public sealed record CheckpointTeamStats
    {
        public static CheckpointTeamStats Unknown { get; } = new();

        public int? Points { get; init; }

        public int? FieldGoalsMade { get; init; }
        public int? FieldGoalsAttempted { get; init; }

        public int? ThreePointsMade { get; init; }
        public int? ThreePointsAttempted { get; init; }

        public int? FreeThrowsMade { get; init; }
        public int? FreeThrowsAttempted { get; init; }

        public int? OffensiveRebounds { get; init; }
        public int? DefensiveRebounds { get; init; }

        public int? Assists { get; init; }
        public int? Turnovers { get; init; }

        public int? Steals { get; init; }
        public int? Blocks { get; init; }

        public int? PersonalFouls { get; init; }

        public bool IsUnknown => this == Unknown;
    }
}
