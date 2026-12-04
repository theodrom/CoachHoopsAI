using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameReview;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Domain.GameSummaries
{
    // What a post-game summary is based on: the game's recorded checkpoints, taken
    // through the existing Game review calculations (GameReviewCalculator.Timeline for
    // elapsed game time and margins, GameReviewCalculator.Compare for every interval).
    // It is derived on the server from the stored data and saved with the summary, so a
    // reopened summary shows what it was written from even after the record changed.
    //
    // It holds recorded facts only: no cause, no judgment, and no completion state. A
    // checkpoint at the end of regulation is the end of that period, not a final score.
    //
    // Verification is deliberately NOT part of the evidence or its fingerprint. Staff
    // verification never changes a checkpoint's revision or data, so verifying never
    // makes a summary stale; the current verification is shown next to the summary,
    // against the revision each checkpoint had when the summary was saved.
    public sealed record GameSummaryEvidence
    {
        // "How the margin changed" needs at least this many checkpoints: with fewer, there
        // is at most one interval and the latest score already says all it can.
        public const int MinimumCheckpointsForMarginChanges = 3;

        // At most this many margin changes are highlighted.
        public const int MaxMarginChanges = 2;

        public required GameSummaryGame Game { get; init; }

        // In game order (period, then clock descending). Never empty.
        public required IReadOnlyList<GameSummaryCheckpoint> Checkpoints { get; init; }

        // Each pair of consecutive checkpoints, in game order.
        public required IReadOnlyList<GameSummaryStep> Steps { get; init; }

        // Up to MaxMarginChanges of the largest margin changes, in game order.
        public required IReadOnlyList<GameSummaryMarginChange> MarginChanges { get; init; }

        // Points by period, only where the period's start and its end (or its latest
        // checkpoint, for a partial period) are recorded.
        public required IReadOnlyList<GameSummaryPeriodTotal> PeriodTotals { get; init; }

        // My team's largest lead and deficit at a recorded checkpoint (earliest on a tie);
        // null when My team was never ahead / never behind at a checkpoint.
        public GameSummaryMarginAtCheckpoint? LargestLead { get; init; }
        public GameSummaryMarginAtCheckpoint? LargestDeficit { get; init; }

        // The longest stretch of game time with no checkpoint, from the start of the game
        // to the latest checkpoint (earliest on a tie).
        public required GameSummaryGap LongestGap { get; init; }

        public required int RegulationSeconds { get; init; }

        // The cumulative box score at the latest checkpoint exactly as recorded there:
        // unknown counts stay unknown, never borrowed from an earlier checkpoint.
        public required GameSummaryBoxScore BoxScore { get; init; }

        public GameSummaryCheckpoint LatestCheckpoint() => Checkpoints[^1];

        public GameSummaryCheckpoint? FindCheckpoint(Guid id) => Checkpoints.FirstOrDefault(c => c.Id == id);

        public static GameSummaryEvidence For(GameSessionDetails details, IEnumerable<GameCheckpoint> checkpoints)
        {
            ArgumentNullException.ThrowIfNull(details);
            ArgumentNullException.ThrowIfNull(checkpoints);

            var timeline = GameReviewCalculator.Timeline(details, checkpoints);
            if (timeline.Count == 0)
                throw new ArgumentException("A game summary needs at least one recorded checkpoint.", nameof(checkpoints));

            var format = details.GameFormat;
            var recorded = timeline.Select(t => new GameSummaryCheckpoint
            {
                Id = t.Checkpoint.Id,
                Revision = t.Checkpoint.Revision,
                CurrentPeriod = t.Checkpoint.Entry.Timing.CurrentPeriod,
                ClockRemainingSeconds = Seconds(t.Checkpoint.Entry.Timing.ClockRemaining),
                ElapsedGameSeconds = Seconds(t.ElapsedGameTime),
                HomeScore = t.Checkpoint.Entry.HomeScore,
                AwayScore = t.Checkpoint.Entry.AwayScore,
                MyTeamMargin = t.MyTeamMargin
            }).ToList();

            var steps = new List<GameSummaryStep>();
            for (var i = 1; i < timeline.Count; i++)
                steps.Add(GameSummaryStep.Of(GameReviewCalculator.Compare(details, timeline[i - 1].Checkpoint, timeline[i].Checkpoint)));

            var latest = timeline[^1].Checkpoint;
            return new GameSummaryEvidence
            {
                Game = new GameSummaryGame
                {
                    HomeTeamName = details.HomeTeamName,
                    AwayTeamName = details.AwayTeamName,
                    MyTeam = details.MyTeam,
                    RegulationPeriods = format.RegulationPeriods,
                    RegulationPeriodMinutes = format.RegulationPeriodMinutes,
                    OvertimePeriodMinutes = format.OvertimePeriodMinutes
                },
                Checkpoints = recorded,
                Steps = steps,
                MarginChanges = MarginChangesOf(recorded, steps),
                PeriodTotals = PeriodTotalsOf(details, timeline),
                LargestLead = recorded.Where(c => c.MyTeamMargin > 0)
                    .OrderByDescending(c => c.MyTeamMargin).Select(Extreme).FirstOrDefault(),
                LargestDeficit = recorded.Where(c => c.MyTeamMargin < 0)
                    .OrderBy(c => c.MyTeamMargin).Select(Extreme).FirstOrDefault(),
                LongestGap = LongestGapOf(recorded),
                RegulationSeconds = Seconds(format.RegulationDuration),
                BoxScore = new GameSummaryBoxScore
                {
                    CheckpointId = latest.Id,
                    Home = latest.Entry.HomeStats,
                    Away = latest.Entry.AwayStats
                }
            };
        }

        // A deterministic digest of what the summary is written from: the game details it
        // names, every checkpoint's id, revision, moment and score, and the latest
        // checkpoint's box score. Everything else in the evidence is calculated from
        // these. A checkpoint correction always raises its revision, so any correction
        // changes the fingerprint (the summary becomes stale) even if the summary text
        // would read the same. Verification is not included. Built from an explicit
        // canonical text, like StretchEvidence.Fingerprint.
        public string Fingerprint()
        {
            var text = new StringBuilder();
            void Add(object? value)
            {
                var s = value switch
                {
                    null => "~",
                    IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                    _ => value.ToString() ?? "~"
                };
                text.Append(s.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(s).Append('|');
            }

            Add(Game.HomeTeamName); Add(Game.AwayTeamName); Add(Game.MyTeam);
            Add(Game.RegulationPeriods); Add(Game.RegulationPeriodMinutes); Add(Game.OvertimePeriodMinutes);
            Add(Checkpoints.Count);
            foreach (var c in Checkpoints)
            {
                Add(c.Id); Add(c.Revision); Add(c.CurrentPeriod); Add(c.ClockRemainingSeconds); Add(c.HomeScore); Add(c.AwayScore);
            }
            Add(BoxScore.CheckpointId);
            foreach (var stats in new[] { BoxScore.Home, BoxScore.Away })
            {
                Add(stats.Points);
                Add(stats.FieldGoalsMade); Add(stats.FieldGoalsAttempted);
                Add(stats.ThreePointsMade); Add(stats.ThreePointsAttempted);
                Add(stats.FreeThrowsMade); Add(stats.FreeThrowsAttempted);
                Add(stats.OffensiveRebounds); Add(stats.DefensiveRebounds);
                Add(stats.Assists); Add(stats.Turnovers); Add(stats.Steals); Add(stats.Blocks); Add(stats.PersonalFouls);
            }

            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        }

        // The margin changes worth highlighting, chosen the same way every time:
        //  1. Walk the intervals in game order and group them into runs in which My team's
        //     margin moves in one direction. An interval with no margin change neither
        //     ends nor extends a run. An interval whose scores are inconsistent (a
        //     recorded score goes down) ends the run, because its change is withheld.
        //  2. A run goes from the latest checkpoint at its starting margin to the first
        //     checkpoint that reaches its final margin.
        //  3. Keep the MaxMarginChanges runs with the largest absolute change (on a tie,
        //     the earlier run), then list them in game order.
        // No threshold is applied: this ranks the recorded changes, it does not judge them.
        // With fewer than MinimumCheckpointsForMarginChanges checkpoints there are none.
        private static IReadOnlyList<GameSummaryMarginChange> MarginChangesOf(
            IReadOnlyList<GameSummaryCheckpoint> checkpoints, IReadOnlyList<GameSummaryStep> steps)
        {
            if (checkpoints.Count < MinimumCheckpointsForMarginChanges)
                return [];

            var runs = new List<(int From, int To)>();
            int? runStart = null;
            var runEnd = 0;
            var direction = 0;

            void Close()
            {
                if (runStart is int start)
                    runs.Add((start, runEnd));
                runStart = null;
                direction = 0;
            }

            for (var i = 0; i < steps.Count; i++)
            {
                var change = steps[i].MyTeamMarginChange;
                if (change is null)
                {
                    Close();
                    continue;
                }
                if (change == 0)
                    continue;

                var sign = Math.Sign(change.Value);
                if (runStart is not null && sign == direction)
                {
                    runEnd = i + 1;
                    continue;
                }

                Close();
                runStart = i;
                runEnd = i + 1;
                direction = sign;
            }
            Close();

            return runs
                .Select(r => new GameSummaryMarginChange
                {
                    FromCheckpointId = checkpoints[r.From].Id,
                    ToCheckpointId = checkpoints[r.To].Id,
                    FromMyTeamMargin = checkpoints[r.From].MyTeamMargin,
                    ToMyTeamMargin = checkpoints[r.To].MyTeamMargin,
                    Order = r.From
                })
                .OrderByDescending(c => Math.Abs(c.ToMyTeamMargin - c.FromMyTeamMargin))
                .ThenBy(c => c.Order)
                .Take(MaxMarginChanges)
                .OrderBy(c => c.Order)
                .ToList();
        }

        // Points by period. A period's start is the start of the game (Q1, 0-0) or a
        // checkpoint at the period's starting game time (end of the previous period, or
        // the period at its full clock - the latest of these in game order). Its end is
        // its 0:00 checkpoint (complete) or else its latest checkpoint in the period
        // (partial: "Q4 through 1:12 remaining"). Points come from GameReviewCalculator.Compare
        // and are withheld (null) when a recorded score goes down.
        private static IReadOnlyList<GameSummaryPeriodTotal> PeriodTotalsOf(
            GameSessionDetails details, IReadOnlyList<ReviewTimelineEntry> timeline)
        {
            var format = details.GameFormat;
            var totals = new List<GameSummaryPeriodTotal>();
            var lastPeriod = timeline[^1].Checkpoint.Entry.Timing.CurrentPeriod;

            for (var period = 1; period <= lastPeriod; period++)
            {
                var periodStart = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.Zero };
                periodStart = periodStart with { ClockRemaining = periodStart.CurrentPeriodLength(format) };
                var startElapsed = periodStart.ElapsedGameTime(format);
                var fullClock = Seconds(periodStart.ClockRemaining);

                var end = timeline
                    .Where(t => t.Checkpoint.Entry.Timing.CurrentPeriod == period
                                && Seconds(t.Checkpoint.Entry.Timing.ClockRemaining) < fullClock)
                    .Select(t => t.Checkpoint)
                    .LastOrDefault();
                if (end == null)
                    continue;

                var start = timeline
                    .Where(t => t.ElapsedGameTime == startElapsed && t.Checkpoint.Id != end.Id)
                    .Select(t => t.Checkpoint)
                    .LastOrDefault();
                if (start == null && period != 1)
                    continue;

                var endClock = Seconds(end.Entry.Timing.ClockRemaining);
                if (start == null)
                {
                    // Q1 from the start of the game: cumulative scores start at 0-0, so the
                    // points are the recorded score.
                    totals.Add(new GameSummaryPeriodTotal
                    {
                        Period = period,
                        StartCheckpointId = null,
                        EndCheckpointId = end.Id,
                        EndClockRemainingSeconds = endClock,
                        HomePoints = end.Entry.HomeScore,
                        AwayPoints = end.Entry.AwayScore,
                        DecreasedScoreSides = []
                    });
                    continue;
                }

                var comparison = GameReviewCalculator.Compare(details, start, end);
                totals.Add(new GameSummaryPeriodTotal
                {
                    Period = period,
                    StartCheckpointId = start.Id,
                    EndCheckpointId = end.Id,
                    EndClockRemainingSeconds = endClock,
                    HomePoints = comparison.HomePoints,
                    AwayPoints = comparison.AwayPoints,
                    DecreasedScoreSides = comparison.DecreasedScoreSides.ToList()
                });
            }

            return totals;
        }

        private static GameSummaryGap LongestGapOf(IReadOnlyList<GameSummaryCheckpoint> checkpoints)
        {
            var longest = new GameSummaryGap
            {
                FromCheckpointId = null,
                ToCheckpointId = checkpoints[0].Id,
                Seconds = checkpoints[0].ElapsedGameSeconds
            };
            for (var i = 1; i < checkpoints.Count; i++)
            {
                var seconds = checkpoints[i].ElapsedGameSeconds - checkpoints[i - 1].ElapsedGameSeconds;
                if (seconds > longest.Seconds)
                    longest = new GameSummaryGap { FromCheckpointId = checkpoints[i - 1].Id, ToCheckpointId = checkpoints[i].Id, Seconds = seconds };
            }
            return longest;
        }

        private static GameSummaryMarginAtCheckpoint Extreme(GameSummaryCheckpoint c) =>
            new() { CheckpointId = c.Id, MyTeamMargin = c.MyTeamMargin };

        private static int Seconds(TimeSpan time) => (int)time.TotalSeconds;
    }

    public sealed record GameSummaryGame
    {
        public required string HomeTeamName { get; init; }
        public required string AwayTeamName { get; init; }
        public required TeamSide MyTeam { get; init; }
        public required int RegulationPeriods { get; init; }
        public required int RegulationPeriodMinutes { get; init; }
        public required int OvertimePeriodMinutes { get; init; }

        public string TeamName(TeamSide side) => side == TeamSide.Home ? HomeTeamName : AwayTeamName;
        public string MyTeamName() => TeamName(MyTeam);
    }

    // One recorded checkpoint as the summary used it.
    public sealed record GameSummaryCheckpoint
    {
        public required Guid Id { get; init; }

        // The revision of the checkpoint's data the summary was written from.
        public required int Revision { get; init; }

        public required int CurrentPeriod { get; init; }
        public required int ClockRemainingSeconds { get; init; }
        public required int ElapsedGameSeconds { get; init; }
        public required int HomeScore { get; init; }
        public required int AwayScore { get; init; }

        // My team's score minus the opponent's.
        public required int MyTeamMargin { get; init; }
    }

    // Two consecutive checkpoints, from GameReviewCalculator.Compare.
    public sealed record GameSummaryStep
    {
        public required Guid FromCheckpointId { get; init; }
        public required Guid ToCheckpointId { get; init; }
        public required int ElapsedGameSeconds { get; init; }

        // Sides whose recorded score is lower at the later checkpoint: the points and the
        // margin change are then withheld (null).
        public required IReadOnlyList<TeamSide> DecreasedScoreSides { get; init; }
        public required int? HomePoints { get; init; }
        public required int? AwayPoints { get; init; }
        public required int FromMyTeamMargin { get; init; }
        public required int ToMyTeamMargin { get; init; }
        public required int? MyTeamMarginChange { get; init; }

        public static GameSummaryStep Of(CheckpointComparison comparison)
        {
            ArgumentNullException.ThrowIfNull(comparison);
            return new GameSummaryStep
            {
                FromCheckpointId = comparison.From.Id,
                ToCheckpointId = comparison.To.Id,
                ElapsedGameSeconds = (int)comparison.ElapsedGameTime.TotalSeconds,
                DecreasedScoreSides = comparison.DecreasedScoreSides.ToList(),
                HomePoints = comparison.HomePoints,
                AwayPoints = comparison.AwayPoints,
                FromMyTeamMargin = comparison.FromMyTeamMargin,
                ToMyTeamMargin = comparison.ToMyTeamMargin,
                MyTeamMarginChange = comparison.MyTeamMarginChange
            };
        }
    }

    // A run of intervals in which My team's margin moved one way (see MarginChangesOf).
    public sealed record GameSummaryMarginChange
    {
        public required Guid FromCheckpointId { get; init; }
        public required Guid ToCheckpointId { get; init; }
        public required int FromMyTeamMargin { get; init; }
        public required int ToMyTeamMargin { get; init; }

        // Position of the starting checkpoint in game order (for ordering only).
        public required int Order { get; init; }
    }

    public sealed record GameSummaryPeriodTotal
    {
        public required int Period { get; init; }

        // Null: the start of the game (period 1 only).
        public required Guid? StartCheckpointId { get; init; }
        public required Guid EndCheckpointId { get; init; }

        // 0 for a complete period; otherwise the clock the partial period runs to.
        public required int EndClockRemainingSeconds { get; init; }

        public required int? HomePoints { get; init; }
        public required int? AwayPoints { get; init; }
        public required IReadOnlyList<TeamSide> DecreasedScoreSides { get; init; }
    }

    public sealed record GameSummaryMarginAtCheckpoint
    {
        public required Guid CheckpointId { get; init; }
        public required int MyTeamMargin { get; init; }
    }

    public sealed record GameSummaryGap
    {
        // Null: the start of the game.
        public required Guid? FromCheckpointId { get; init; }
        public required Guid ToCheckpointId { get; init; }
        public required int Seconds { get; init; }
    }

    public sealed record GameSummaryBoxScore
    {
        public required Guid CheckpointId { get; init; }
        public required CheckpointTeamStats Home { get; init; }
        public required CheckpointTeamStats Away { get; init; }
    }
}
