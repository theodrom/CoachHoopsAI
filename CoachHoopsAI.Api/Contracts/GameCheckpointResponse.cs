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
    }
}
