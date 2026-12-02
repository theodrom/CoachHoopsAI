using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameReview;

namespace CoachHoopsAI.Api.Contracts
{
    // Pure projections of the Domain review results. No calculation happens here.
    public static class GameReviewMappings
    {
        public static GameReviewResponse ToResponse(this GameReviewResult review)
        {
            ArgumentNullException.ThrowIfNull(review);

            return new GameReviewResponse
            {
                Game = review.Session.ToResponse(),
                Timeline = review.Timeline.Select(t => new ReviewTimelineEntryResponse
                {
                    Checkpoint = t.Checkpoint.ToResponse(),
                    ElapsedGameSeconds = Seconds(t.ElapsedGameTime),
                    SincePreviousSeconds = t.SincePrevious is { } gap ? Seconds(gap) : null,
                    MyTeamMargin = t.MyTeamMargin,
                    ScoreDecreasedSincePrevious = t.ScoreDecreasedSincePrevious
                }).ToList(),
                CanCompare = review.CanCompare,
                Verification = new VerificationSummaryResponse
                {
                    Total = review.Verification.Total,
                    Verified = review.Verification.Verified,
                    NotVerified = review.Verification.NotVerified,
                    ChangedSinceVerified = review.Verification.ChangedSinceVerified,
                    NeedsVerification = review.Verification.NeedsVerification,
                    AllVerified = review.Verification.AllVerified
                }
            };
        }

        public static CheckpointComparisonResponse ToResponse(this CheckpointComparison c)
        {
            ArgumentNullException.ThrowIfNull(c);

            return new CheckpointComparisonResponse
            {
                From = c.From.ToResponse(),
                To = c.To.ToResponse(),
                FromElapsedGameSeconds = Seconds(c.FromElapsedGameTime),
                ToElapsedGameSeconds = Seconds(c.ToElapsedGameTime),
                ElapsedGameSeconds = Seconds(c.ElapsedGameTime),
                MyTeam = c.MyTeam.ToString(),
                ScoresConsistent = c.ScoresConsistent,
                DecreasedScoreSides = c.DecreasedScoreSides.Select(s => s.ToString()).ToList(),
                HomePoints = c.HomePoints,
                AwayPoints = c.AwayPoints,
                MyTeamPoints = c.MyTeamPoints,
                OpponentPoints = c.OpponentPoints,
                FromMyTeamMargin = c.FromMyTeamMargin,
                ToMyTeamMargin = c.ToMyTeamMargin,
                MyTeamMarginChange = c.MyTeamMarginChange,
                HomeStats = ToResponse(c.HomeStats),
                AwayStats = ToResponse(c.AwayStats)
            };
        }

        private static IntervalTeamStatsResponse ToResponse(IntervalTeamStats stats) => new()
        {
            Counts = stats.Counts.Select(count => new IntervalCountResponse
            {
                Stat = count.Stat,
                From = count.From,
                To = count.To,
                Value = count.Value,
                Status = count.Status.ToString()
            }).ToList(),
            FieldGoalPercentage = ToResponse(stats.FieldGoalPercentage),
            ThreePointPercentage = ToResponse(stats.ThreePointPercentage),
            FreeThrowPercentage = ToResponse(stats.FreeThrowPercentage)
        };

        private static IntervalPercentageResponse ToResponse(IntervalPercentage p) =>
            new() { Status = p.Status.ToString(), Value = p.Value };

        // Clocks are whole seconds and period lengths whole minutes, so game times are
        // exact whole seconds - this conversion loses nothing.
        private static int Seconds(TimeSpan time) => (int)time.TotalSeconds;
    }
}
