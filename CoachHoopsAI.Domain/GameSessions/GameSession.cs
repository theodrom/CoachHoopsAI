using CoachHoopsAI.Domain.GameContext;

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

        // Set when the first checkpoint is saved (M4B) and never cleared. Every saved
        // checkpoint's period and clock were validated against the format in force,
        // so from then on the format's time structure is fixed. Owned by checkpoint
        // saves - an update of the details never writes it.
        public bool FormatLocked { get; init; }

        // The format-lock rule: once locked, the regulation periods, period length,
        // and overtime length can no longer change. The descriptive format Name and
        // every other detail stay editable.
        public bool AllowsFormatChangeTo(GameFormat newFormat)
        {
            ArgumentNullException.ThrowIfNull(newFormat);
            return !FormatLocked || Details.GameFormat.HasSameTimeStructure(newFormat);
        }
    }
}
