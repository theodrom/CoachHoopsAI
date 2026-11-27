using CoachHoopsAI.Domain.GameCheckpoints;

namespace CoachHoopsAI.Domain.GameReview
{
    // Box-score counts for one side across an interval: every TeamStats count, each
    // computed only from that same side's two endpoint values.
    public sealed record IntervalTeamStats
    {
        // Box-score order, matching CheckpointTeamStats.
        private static readonly (string Stat, Func<CheckpointTeamStats, int?> Get)[] Fields =
        [
            (nameof(CheckpointTeamStats.Points), s => s.Points),
            (nameof(CheckpointTeamStats.FieldGoalsMade), s => s.FieldGoalsMade),
            (nameof(CheckpointTeamStats.FieldGoalsAttempted), s => s.FieldGoalsAttempted),
            (nameof(CheckpointTeamStats.ThreePointsMade), s => s.ThreePointsMade),
            (nameof(CheckpointTeamStats.ThreePointsAttempted), s => s.ThreePointsAttempted),
            (nameof(CheckpointTeamStats.FreeThrowsMade), s => s.FreeThrowsMade),
            (nameof(CheckpointTeamStats.FreeThrowsAttempted), s => s.FreeThrowsAttempted),
            (nameof(CheckpointTeamStats.OffensiveRebounds), s => s.OffensiveRebounds),
            (nameof(CheckpointTeamStats.DefensiveRebounds), s => s.DefensiveRebounds),
            (nameof(CheckpointTeamStats.Assists), s => s.Assists),
            (nameof(CheckpointTeamStats.Turnovers), s => s.Turnovers),
            (nameof(CheckpointTeamStats.Steals), s => s.Steals),
            (nameof(CheckpointTeamStats.Blocks), s => s.Blocks),
            (nameof(CheckpointTeamStats.PersonalFouls), s => s.PersonalFouls)
        ];

        public required IReadOnlyList<IntervalCount> Counts { get; init; }

        public IntervalCount this[string stat] => Counts.Single(c => c.Stat == stat);

        public IntervalPercentage FieldGoalPercentage =>
            IntervalPercentage.From(this[nameof(CheckpointTeamStats.FieldGoalsMade)], this[nameof(CheckpointTeamStats.FieldGoalsAttempted)]);

        public IntervalPercentage ThreePointPercentage =>
            IntervalPercentage.From(this[nameof(CheckpointTeamStats.ThreePointsMade)], this[nameof(CheckpointTeamStats.ThreePointsAttempted)]);

        public IntervalPercentage FreeThrowPercentage =>
            IntervalPercentage.From(this[nameof(CheckpointTeamStats.FreeThrowsMade)], this[nameof(CheckpointTeamStats.FreeThrowsAttempted)]);

        public bool HasAnyKnownCount => Counts.Any(c => c.Status == IntervalCountStatus.Known);

        public bool HasDecreasedCount => Counts.Any(c => c.Status == IntervalCountStatus.Decreased);

        public static IntervalTeamStats Between(CheckpointTeamStats from, CheckpointTeamStats to)
        {
            ArgumentNullException.ThrowIfNull(from);
            ArgumentNullException.ThrowIfNull(to);

            return new IntervalTeamStats
            {
                Counts = Fields.Select(f => new IntervalCount(f.Stat, f.Get(from), f.Get(to))).ToList()
            };
        }
    }
}
