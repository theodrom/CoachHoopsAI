namespace CoachHoopsAI.Domain.GameSummaries
{
    // The moment and clock labels a game summary is written with. They match the labels
    // Game review already shows (Admin's DisplayFormatting): "Q3 5:00", "End of Q4",
    // "OT1 2:00", "H2 0:45", and whole-second clocks as m:ss. A 0:00 moment is the end
    // of its period only - never the end of the game.
    public static class GameSummaryLabels
    {
        public static string Period(int period, int regulationPeriods)
        {
            if (period > regulationPeriods)
                return $"OT{period - regulationPeriods}";

            var prefix = regulationPeriods switch { 4 => "Q", 2 => "H", _ => "P" };
            return $"{prefix}{period}";
        }

        // Game clock as m:ss (e.g. 245 -> "4:05").
        public static string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

        public static string Moment(int period, int clockRemainingSeconds, int regulationPeriods) =>
            clockRemainingSeconds == 0
                ? $"End of {Period(period, regulationPeriods)}"
                : $"{Period(period, regulationPeriods)} {Clock(clockRemainingSeconds)}";

        public static string Moment(GameSummaryCheckpoint checkpoint, GameSummaryGame game)
        {
            ArgumentNullException.ThrowIfNull(checkpoint);
            ArgumentNullException.ThrowIfNull(game);
            return Moment(checkpoint.CurrentPeriod, checkpoint.ClockRemainingSeconds, game.RegulationPeriods);
        }

        // A signed change: "+10", "-4", "0".
        public static string Signed(int value) => value > 0 ? $"+{value}" : value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
