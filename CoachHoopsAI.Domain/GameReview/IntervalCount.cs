namespace CoachHoopsAI.Domain.GameReview
{
    public enum IntervalCountStatus
    {
        // Recorded at both endpoints and not lower at the later one.
        Known,

        // Not recorded at one or both endpoints. Never treated as zero.
        Unknown,

        // Lower at the later endpoint: cumulative counts cannot go down, so at least
        // one of the two entries is wrong. The count is flagged, not computed.
        Decreased
    }

    // One cumulative box-score count across an interval, for one side: the recorded
    // value at each endpoint and, when both are known and consistent, the difference.
    public sealed record IntervalCount(string Stat, int? From, int? To)
    {
        public IntervalCountStatus Status =>
            From is null || To is null ? IntervalCountStatus.Unknown
            : To < From ? IntervalCountStatus.Decreased
            : IntervalCountStatus.Known;

        // The count for the interval. Null unless Status is Known.
        public int? Value => Status == IntervalCountStatus.Known ? To - From : null;
    }

    public enum IntervalPercentageStatus
    {
        Available,

        // Both counts known, but no attempts in the interval: there is no percentage.
        NoAttempts,

        // The made or attempted count is unknown (or decreased) for the interval.
        Unknown,

        // Both counts known, but more makes than attempts in the interval - the
        // entries disagree with each other.
        Inconsistent
    }

    // A shooting percentage derived from an interval's makes and attempts. Value is a
    // 0..1 ratio at full precision; display owns rounding.
    public sealed record IntervalPercentage(IntervalPercentageStatus Status, double? Value)
    {
        public static IntervalPercentage From(IntervalCount made, IntervalCount attempted)
        {
            if (made.Status != IntervalCountStatus.Known || attempted.Status != IntervalCountStatus.Known)
                return new(IntervalPercentageStatus.Unknown, null);

            if (attempted.Value == 0)
                return new(IntervalPercentageStatus.NoAttempts, null);

            if (made.Value > attempted.Value)
                return new(IntervalPercentageStatus.Inconsistent, null);

            return new(IntervalPercentageStatus.Available, (double)made.Value!.Value / attempted.Value!.Value);
        }
    }
}
