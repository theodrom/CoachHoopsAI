namespace CoachHoopsAI.Domain.GameSessions
{
    // A single game a coach is tracking (M4A). It has a stable Id from the moment it
    // is created - before any analysis or checkpoint exists - and that Id never
    // changes when the details are completed or corrected later.
    public sealed record GameSession
    {
        public required Guid Id { get; init; }
        public required DateTime CreatedUtc { get; init; }
        public required DateTime UpdatedUtc { get; init; }
        public required GameSessionDetails Details { get; init; }
    }
}
