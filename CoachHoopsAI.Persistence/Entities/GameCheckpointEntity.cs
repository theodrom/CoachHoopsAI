using CoachHoopsAI.Domain.GameCheckpoints;

namespace CoachHoopsAI.Persistence.Entities
{
    // One row per checkpoint (M4B). A unique index on (GameSessionId, Period,
    // ClockRemainingSeconds) enforces one checkpoint per moment, including under
    // concurrent saves. Scores and stats are stored against Home and Away; the
    // coach's side lives on the session only.
    public sealed class GameCheckpointEntity
    {
        public Guid Id { get; set; }
        public Guid GameSessionId { get; set; }

        // Sequential period (regulation, then OT1, OT2, ...) and whole seconds left.
        public int Period { get; set; }
        public int ClockRemainingSeconds { get; set; }

        public int HomeScore { get; set; }
        public int AwayScore { get; set; }

        // Stored as "Manual"/"PeriodEnd".
        public CheckpointSource Source { get; set; }

        public DateTime CreatedUtc { get; set; }
        public DateTime? CorrectedUtc { get; set; }

        // Staff review. Revision is the version of the recorded data (1 when saved,
        // +1 per correction; a concurrency token). VerifiedRevision/VerifiedUtc record
        // the latest staff verification; it is current only while VerifiedRevision
        // equals Revision. Corrections never write these two columns.
        public int Revision { get; set; }
        public int? VerifiedRevision { get; set; }
        public DateTime? VerifiedUtc { get; set; }

        // Optional cumulative box-score counts, flattened into nullable columns
        // (EF Core complex types: HomeStats_Points, AwayStats_Fouls, ...). Null
        // columns mean "not recorded".
        public CheckpointStatsColumns HomeStats { get; set; } = new();
        public CheckpointStatsColumns AwayStats { get; set; } = new();
    }

    public sealed class CheckpointStatsColumns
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
