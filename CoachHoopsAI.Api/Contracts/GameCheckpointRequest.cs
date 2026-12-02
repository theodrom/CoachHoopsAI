namespace CoachHoopsAI.Api.Contracts
{
    // Body of PUT /api/game-sessions/{sessionId}/checkpoints/{checkpointId} (an
    // explicit correction - a full replacement of the entry), and the base of the
    // save request below.
    public class GameCheckpointRequest
    {
        // Required. Same shape as an analysis' GameTiming: sequential period
        // (regulation, then OT1, OT2, ...) and whole seconds left on the clock.
        // Validated against the game session's own GameFormat.
        public GameTimingDto? Timing { get; set; }

        // Required. Cumulative score of the designated Home and Away sides - not of
        // "my team"/"opponent". Authoritative over any box-score points.
        public int? HomeScore { get; set; }
        public int? AwayScore { get; set; }

        // Optional cumulative box-score counts per side. Omitted counts are unknown.
        public CheckpointTeamStatsDto? HomeStats { get; set; }
        public CheckpointTeamStatsDto? AwayStats { get; set; }
    }

    // Body of PUT /api/game-sessions/{sessionId}/checkpoints/{checkpointId}.
    public class CorrectGameCheckpointRequest : GameCheckpointRequest
    {
        // Required: the revision of the checkpoint the coach opened and edited
        // (GameCheckpointResponse.Revision). If the checkpoint has been corrected
        // since, the correction is refused (409 with currentCheckpoint), never
        // replayed onto the newer data.
        public int? Revision { get; set; }
    }

    // Body of POST /api/game-sessions/{sessionId}/checkpoints.
    public class CreateGameCheckpointRequest : GameCheckpointRequest
    {
        // "Manual" (default when omitted) or "PeriodEnd" (case-insensitive). A
        // period-end checkpoint must be at 0:00 and needs period-end capture enabled
        // on the game.
        public string? Source { get; set; }
    }
}
