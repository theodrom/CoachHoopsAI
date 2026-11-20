namespace CoachHoopsAI.Domain.GameCheckpoints
{
    // A saved checkpoint (M4B): the cumulative state of one game session at one
    // moment. There is at most one checkpoint per session, period, and clock.
    // Checkpoints can be added in any order (e.g. filling gaps after the game) and
    // corrected explicitly; a correction replaces the Entry but keeps Id, Source,
    // and CreatedUtc.
    public sealed record GameCheckpoint
    {
        public required Guid Id { get; init; }
        public required Guid GameSessionId { get; init; }
        public required CheckpointSource Source { get; init; }
        public required DateTime CreatedUtc { get; init; }

        // Null until the checkpoint is first corrected.
        public DateTime? CorrectedUtc { get; init; }

        public required CheckpointEntry Entry { get; init; }
    }
}
