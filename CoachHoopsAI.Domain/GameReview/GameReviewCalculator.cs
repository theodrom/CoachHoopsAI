using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Domain.GameReview
{
    // One saved checkpoint on the review timeline.
    public sealed record ReviewTimelineEntry
    {
        public required GameCheckpoint Checkpoint { get; init; }

        // Game time played up to this checkpoint, under the game's format.
        public required TimeSpan ElapsedGameTime { get; init; }

        // Game time since the previous checkpoint - the unobserved play between the
        // two observations. Null for the first checkpoint.
        public TimeSpan? SincePrevious { get; init; }

        // My team's score minus the opponent's at this checkpoint.
        public required int MyTeamMargin { get; init; }

        // Either side's cumulative score is lower than at the previous checkpoint, so
        // one of the two entries needs review.
        public required bool ScoreDecreasedSincePrevious { get; init; }
    }

    // M4C game review: the timeline of saved checkpoints and the comparison of any two.
    // Pure functions of the game's details (format and My team) and its checkpoints,
    // so every frontend gets the same numbers through the API.
    public static class GameReviewCalculator
    {
        public static int MyTeamMargin(CheckpointEntry entry, TeamSide myTeam)
        {
            ArgumentNullException.ThrowIfNull(entry);
            var opponent = myTeam == TeamSide.Home ? TeamSide.Away : TeamSide.Home;
            return entry.Score(myTeam) - entry.Score(opponent);
        }

        // The game's checkpoints in game order (period, then clock descending), with
        // elapsed game time, the gap since the previous checkpoint, and My team's margin.
        public static IReadOnlyList<ReviewTimelineEntry> Timeline(GameSessionDetails details, IEnumerable<GameCheckpoint> checkpoints)
        {
            ArgumentNullException.ThrowIfNull(details);
            ArgumentNullException.ThrowIfNull(checkpoints);

            var timeline = new List<ReviewTimelineEntry>();
            GameCheckpoint? previous = null;
            TimeSpan? previousElapsed = null;

            foreach (var checkpoint in CheckpointRules.InGameOrder(checkpoints))
            {
                var elapsed = Elapsed(checkpoint, details.GameFormat);
                timeline.Add(new ReviewTimelineEntry
                {
                    Checkpoint = checkpoint,
                    ElapsedGameTime = elapsed,
                    SincePrevious = elapsed - previousElapsed,
                    MyTeamMargin = MyTeamMargin(checkpoint.Entry, details.MyTeam),
                    ScoreDecreasedSincePrevious = previous != null && DecreasedSides(previous.Entry, checkpoint.Entry).Count > 0
                });
                previous = checkpoint;
                previousElapsed = elapsed;
            }

            return timeline;
        }

        // Compares two distinct checkpoints of one game in game order, whichever order
        // they are passed in.
        public static CheckpointComparison Compare(GameSessionDetails details, GameCheckpoint first, GameCheckpoint second)
        {
            ArgumentNullException.ThrowIfNull(details);
            ArgumentNullException.ThrowIfNull(first);
            ArgumentNullException.ThrowIfNull(second);

            if (first.Id == second.Id)
                throw new ArgumentException("A comparison needs two distinct checkpoints.", nameof(second));
            if (first.GameSessionId != second.GameSessionId)
                throw new ArgumentException("Both checkpoints must belong to the same game.", nameof(second));

            var ordered = CheckpointRules.InGameOrder(new[] { first, second });
            var (from, to) = (ordered[0], ordered[1]);

            return new CheckpointComparison
            {
                From = from,
                To = to,
                FromElapsedGameTime = Elapsed(from, details.GameFormat),
                ToElapsedGameTime = Elapsed(to, details.GameFormat),
                MyTeam = details.MyTeam,
                DecreasedScoreSides = DecreasedSides(from.Entry, to.Entry),
                HomeStats = IntervalTeamStats.Between(from.Entry.HomeStats, to.Entry.HomeStats),
                AwayStats = IntervalTeamStats.Between(from.Entry.AwayStats, to.Entry.AwayStats)
            };
        }

        // Reuses the existing GameTiming calculation under the game's stored format.
        private static TimeSpan Elapsed(GameCheckpoint checkpoint, GameFormat format) =>
            checkpoint.Entry.Timing.ElapsedGameTime(format);

        private static IReadOnlyList<TeamSide> DecreasedSides(CheckpointEntry from, CheckpointEntry to)
        {
            var sides = new List<TeamSide>();
            if (to.HomeScore < from.HomeScore) sides.Add(TeamSide.Home);
            if (to.AwayScore < from.AwayScore) sides.Add(TeamSide.Away);
            return sides;
        }
    }
}
