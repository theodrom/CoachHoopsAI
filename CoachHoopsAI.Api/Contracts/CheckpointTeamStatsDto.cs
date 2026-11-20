namespace CoachHoopsAI.Api.Contracts
{
    // Optional cumulative box-score counts for one side at a checkpoint. Same field
    // names as TeamStatsDto, but every count is nullable: an omitted or null count is
    // "not recorded" (unknown), never zero.
    public class CheckpointTeamStatsDto
    {
        public int? Points { get; set; }

        public int? FieldGoalsMade { get; set; }
        public int? FieldGoalsAttempted { get; set; }

        public int? ThreePointsMade { get; set; }
        public int? ThreePointsAttempted { get; set; }

        public int? FreeThrowsMade { get; set; }
        public int? FreeThrowsAttempted { get; set; }

        public int? OffensiveRebounds { get; set; }
        public int? DefensiveRebounds { get; set; }

        public int? Assists { get; set; }
        public int? Turnovers { get; set; }

        public int? Steals { get; set; }
        public int? Blocks { get; set; }

        public int? PersonalFouls { get; set; }
    }
}
