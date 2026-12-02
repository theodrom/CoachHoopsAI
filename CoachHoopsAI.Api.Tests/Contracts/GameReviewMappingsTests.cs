using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameReview;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Api.Tests.Contracts;

public class GameReviewMappingsTests
{
    private static readonly Guid GameId = Guid.NewGuid();

    private static GameSession Session() => new()
    {
        Id = GameId,
        CreatedUtc = DateTime.UtcNow,
        UpdatedUtc = DateTime.UtcNow,
        FormatLocked = true,
        Details = new GameSessionDetails
        {
            HomeTeamName = "Falcons",
            AwayTeamName = "Hawks",
            MyTeam = TeamSide.Away,
            GameDate = new DateOnly(2026, 11, 20),
            GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
        }
    };

    private static GameCheckpoint Checkpoint(int period, int minutes, int home, int away, CheckpointTeamStats? homeStats = null) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = GameId,
        Source = CheckpointSource.Manual,
        CreatedUtc = DateTime.UtcNow,
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.FromMinutes(minutes) },
            HomeScore = home,
            AwayScore = away,
            HomeStats = homeStats ?? CheckpointTeamStats.Unknown
        }
    };

    [Fact]
    public void Comparison_AcceptanceCase_MapsSecondsPointsAndMargins()
    {
        var q3At6 = Checkpoint(3, 6, 50, 40);
        var q3At4 = Checkpoint(3, 4, 52, 52);

        var r = GameReviewCalculator.Compare(Session().Details, q3At4, q3At6).ToResponse();

        Assert.Equal(q3At6.Id, r.From.Id);
        Assert.Equal(q3At4.Id, r.To.Id);
        Assert.Equal(24 * 60, r.FromElapsedGameSeconds);
        Assert.Equal(26 * 60, r.ToElapsedGameSeconds);
        Assert.Equal(120, r.ElapsedGameSeconds);
        Assert.Equal("Away", r.MyTeam);
        Assert.True(r.ScoresConsistent);
        Assert.Empty(r.DecreasedScoreSides);
        Assert.Equal((2, 12, 12, 2), (r.HomePoints, r.AwayPoints, r.MyTeamPoints, r.OpponentPoints));
        Assert.Equal((-10, 0, 10), (r.FromMyTeamMargin, r.ToMyTeamMargin, r.MyTeamMarginChange));
    }

    [Fact]
    public void Comparison_DecreasingScore_MapsNullsAndTheSide()
    {
        var r = GameReviewCalculator.Compare(Session().Details, Checkpoint(3, 6, 50, 40), Checkpoint(3, 4, 48, 52)).ToResponse();

        Assert.False(r.ScoresConsistent);
        Assert.Equal(new[] { "Home" }, r.DecreasedScoreSides);
        Assert.Null(r.HomePoints);
        Assert.Null(r.AwayPoints);
        Assert.Null(r.MyTeamMarginChange);
        Assert.Equal(50, r.From.HomeScore);
        Assert.Equal(48, r.To.HomeScore);
    }

    [Fact]
    public void Comparison_MapsIntervalCountsAndPercentagesWithStatuses()
    {
        var r = GameReviewCalculator.Compare(Session().Details,
            Checkpoint(3, 6, 50, 40, new CheckpointTeamStats { FieldGoalsMade = 18, FieldGoalsAttempted = 40, PersonalFouls = 9, ThreePointsMade = 3, ThreePointsAttempted = 9 }),
            Checkpoint(3, 4, 52, 52, new CheckpointTeamStats { FieldGoalsMade = 19, FieldGoalsAttempted = 42, PersonalFouls = 8, ThreePointsMade = 3, ThreePointsAttempted = 9 }))
            .ToResponse();

        Assert.Equal(14, r.HomeStats.Counts.Count);
        Assert.Equal("Points", r.HomeStats.Counts[0].Stat); // box-score order
        var fgm = r.HomeStats.Counts.Single(c => c.Stat == "FieldGoalsMade");
        Assert.Equal((18, 19, 1, "Known"), (fgm.From, fgm.To, fgm.Value, fgm.Status));
        var fouls = r.HomeStats.Counts.Single(c => c.Stat == "PersonalFouls");
        Assert.Equal((9, 8, (int?)null, "Decreased"), (fouls.From, fouls.To, fouls.Value, fouls.Status));
        var steals = r.HomeStats.Counts.Single(c => c.Stat == "Steals");
        Assert.Equal(((int?)null, (int?)null, (int?)null, "Unknown"), (steals.From, steals.To, steals.Value, steals.Status));
        Assert.Equal("Available", r.HomeStats.FieldGoalPercentage.Status);
        Assert.Equal(0.5, r.HomeStats.FieldGoalPercentage.Value);
        Assert.Equal("NoAttempts", r.HomeStats.ThreePointPercentage.Status);
        Assert.Null(r.HomeStats.ThreePointPercentage.Value);
        Assert.Equal("Unknown", r.AwayStats.FreeThrowPercentage.Status);
    }

    [Fact]
    public void Review_MapsGameAndTimeline()
    {
        var endQ2 = Checkpoint(2, 0, 44, 36);
        var startQ3 = Checkpoint(3, 10, 44, 36);
        var session = Session();
        var review = new GameReviewResult(session, GameReviewCalculator.Timeline(session.Details, new[] { startQ3, endQ2 }));

        var r = review.ToResponse();

        Assert.Equal(GameId, r.Game.Id);
        Assert.True(r.Game.FormatLocked);
        Assert.True(r.CanCompare);
        Assert.Equal(new[] { endQ2.Id, startQ3.Id }, r.Timeline.Select(t => t.Checkpoint.Id));
        Assert.Equal(new[] { 1200, 1200 }, r.Timeline.Select(t => t.ElapsedGameSeconds));
        Assert.Equal(new int?[] { null, 0 }, r.Timeline.Select(t => t.SincePreviousSeconds));
        Assert.Equal(new[] { -8, -8 }, r.Timeline.Select(t => t.MyTeamMargin));
    }

    [Fact]
    public void Review_WithoutCheckpoints_CannotCompare()
    {
        var session = Session();

        var r = new GameReviewResult(session, GameReviewCalculator.Timeline(session.Details, Array.Empty<GameCheckpoint>())).ToResponse();

        Assert.False(r.CanCompare);
        Assert.Empty(r.Timeline);
    }

    // ---- Staff review

    [Fact]
    public void Review_MapsVerificationSummary_AndEachCheckpointsStatus()
    {
        var session = Session();
        var verifiedUtc = new DateTime(2026, 12, 2, 19, 0, 0, DateTimeKind.Utc);
        var unverified = Checkpoint(3, 6, 50, 40);
        var verified = Checkpoint(3, 4, 52, 52).Verified(verifiedUtc);
        var changed = Checkpoint(4, 0, 70, 70).Verified(verifiedUtc).Corrected(Checkpoint(4, 0, 70, 71).Entry, verifiedUtc.AddMinutes(1));

        var r = new GameReviewResult(session, GameReviewCalculator.Timeline(session.Details, new[] { unverified, verified, changed })).ToResponse();

        Assert.Equal(3, r.Verification.Total);
        Assert.Equal(1, r.Verification.Verified);
        Assert.Equal(1, r.Verification.NotVerified);
        Assert.Equal(1, r.Verification.ChangedSinceVerified);
        Assert.Equal(2, r.Verification.NeedsVerification);
        Assert.False(r.Verification.AllVerified);

        var byId = r.Timeline.ToDictionary(t => t.Checkpoint.Id, t => t.Checkpoint);
        Assert.Equal("NotVerified", byId[unverified.Id].Verification.Status);
        Assert.Null(byId[unverified.Id].Verification.VerifiedRevision);
        Assert.Equal(1, byId[unverified.Id].Revision);

        Assert.Equal("Verified", byId[verified.Id].Verification.Status);
        Assert.Equal(1, byId[verified.Id].Verification.VerifiedRevision);
        Assert.Equal(verifiedUtc, byId[verified.Id].Verification.VerifiedUtc);

        Assert.Equal("ChangedSinceVerified", byId[changed.Id].Verification.Status);
        Assert.Equal(2, byId[changed.Id].Revision);
        Assert.Equal(1, byId[changed.Id].Verification.VerifiedRevision);
    }

    [Fact]
    public void Comparison_CarriesEachEndpointsVerificationStatus()
    {
        var from = Checkpoint(3, 6, 50, 40).Verified(DateTime.UtcNow);
        var to = Checkpoint(3, 4, 52, 52);

        var r = GameReviewCalculator.Compare(Session().Details, from, to).ToResponse();

        Assert.Equal("Verified", r.From.Verification.Status);
        Assert.Equal("NotVerified", r.To.Verification.Status);
    }
}
