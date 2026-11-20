using CoachHoopsAI.Domain.GameContext;

namespace CoachHoopsAI.Domain.GameCheckpoints
{
    // Rules for checkpoints that need the session's GameFormat. Format-independent
    // input checks (non-negative scores, box-score consistency) are made at the API
    // boundary, like every other request.
    public static class CheckpointRules
    {
        // A period-end confirmation is always captured at 0:00.
        public static readonly TimeSpan PeriodEndClock = TimeSpan.Zero;

        // Returns null when the period and clock describe a real moment in a game
        // with this format, otherwise a coach-readable reason. Overtime is sequential
        // and open-ended (OT1, OT2, ... as GameTiming defines it); an overtime clock is
        // capped by the overtime length, a regulation clock by the period length.
        public static string? ValidateTiming(GameTiming timing, GameFormat format)
        {
            ArgumentNullException.ThrowIfNull(timing);
            ArgumentNullException.ThrowIfNull(format);

            if (timing.CurrentPeriod < 1)
                return "Period must be 1 or later.";

            if (timing.ClockRemaining < TimeSpan.Zero)
                return "Clock remaining cannot be negative.";

            if (timing.ClockRemaining.Ticks % TimeSpan.TicksPerSecond != 0)
                return "Clock remaining must be a whole number of seconds.";

            var periodLength = timing.CurrentPeriodLength(format);
            if (timing.ClockRemaining > periodLength)
            {
                var kind = timing.IsOvertime(format) ? "an overtime period" : "a regulation period";
                return $"Clock remaining ({FormatClock(timing.ClockRemaining)}) cannot exceed the length of " +
                       $"{kind} in this game ({FormatClock(periodLength)}).";
            }

            return null;
        }

        // Game order: by period, then by clock remaining descending (the clock counts
        // down). One checkpoint per moment makes this a total order; CreatedUtc and
        // Id only keep the sort deterministic for unexpected input.
        public static IReadOnlyList<GameCheckpoint> InGameOrder(IEnumerable<GameCheckpoint> checkpoints)
        {
            ArgumentNullException.ThrowIfNull(checkpoints);
            return checkpoints
                .OrderBy(c => c.Entry.Timing.CurrentPeriod)
                .ThenByDescending(c => c.Entry.Timing.ClockRemaining)
                .ThenBy(c => c.CreatedUtc)
                .ThenBy(c => c.Id)
                .ToList();
        }

        private static string FormatClock(TimeSpan clock) =>
            $"{(int)clock.TotalMinutes}:{clock.Seconds:00}";
    }
}
