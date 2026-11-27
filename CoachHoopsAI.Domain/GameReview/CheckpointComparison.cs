using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Domain.GameReview
{
    // Two checkpoints of one game compared in game order (From is earlier). Scores are
    // the designated Home/Away sides; the My-team figures are the coach's perspective.
    public sealed record CheckpointComparison
    {
        public required GameCheckpoint From { get; init; }
        public required GameCheckpoint To { get; init; }

        // Game time between the two moments under the game's format, from
        // GameTiming.ElapsedGameTime. Zero for end of a period vs start of the next.
        public required TimeSpan FromElapsedGameTime { get; init; }
        public required TimeSpan ToElapsedGameTime { get; init; }
        public TimeSpan ElapsedGameTime => ToElapsedGameTime - FromElapsedGameTime;

        public required TeamSide MyTeam { get; init; }

        // Sides whose cumulative score is lower at To than at From. Non-empty means
        // the entries need review: the interval points and margin swing are withheld.
        public required IReadOnlyList<TeamSide> DecreasedScoreSides { get; init; }
        public bool ScoresConsistent => DecreasedScoreSides.Count == 0;

        // Points scored in the interval; null while the scores are inconsistent.
        public int? HomePoints => ScoresConsistent ? To.Entry.HomeScore - From.Entry.HomeScore : null;
        public int? AwayPoints => ScoresConsistent ? To.Entry.AwayScore - From.Entry.AwayScore : null;
        public int? MyTeamPoints => MyTeam == TeamSide.Home ? HomePoints : AwayPoints;
        public int? OpponentPoints => MyTeam == TeamSide.Home ? AwayPoints : HomePoints;

        // My team's score minus the opponent's, as recorded at each endpoint (always
        // shown), and its change (withheld while the scores are inconsistent).
        public int FromMyTeamMargin => GameReviewCalculator.MyTeamMargin(From.Entry, MyTeam);
        public int ToMyTeamMargin => GameReviewCalculator.MyTeamMargin(To.Entry, MyTeam);
        public int? MyTeamMarginChange => ScoresConsistent ? ToMyTeamMargin - FromMyTeamMargin : null;

        public required IntervalTeamStats HomeStats { get; init; }
        public required IntervalTeamStats AwayStats { get; init; }
    }
}
