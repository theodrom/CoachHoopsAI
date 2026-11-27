using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameReview;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Domain.Tests.GameReview;

public class GameReviewCalculatorTests
{
    private static readonly Guid GameId = Guid.NewGuid();
    private static readonly GameFormat Fiba = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    private static GameSessionDetails Game(TeamSide myTeam = TeamSide.Away, GameFormat? format = null) => new()
    {
        HomeTeamName = "Falcons",
        AwayTeamName = "Hawks",
        MyTeam = myTeam,
        GameDate = new DateOnly(2026, 11, 20),
        GameFormat = format ?? Fiba
    };

    private static GameCheckpoint Checkpoint(int period, int minutes, int home, int away, int seconds = 0,
        CheckpointTeamStats? homeStats = null, CheckpointTeamStats? awayStats = null) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = GameId,
        Source = CheckpointSource.Manual,
        CreatedUtc = DateTime.UtcNow,
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = new TimeSpan(0, minutes, seconds) },
            HomeScore = home,
            AwayScore = away,
            HomeStats = homeStats ?? CheckpointTeamStats.Unknown,
            AwayStats = awayStats ?? CheckpointTeamStats.Unknown
        }
    };

    // ---- The acceptance case

    // My team = Away. Q3 6:00 Home 50 / Away 40, Q3 4:00 Home 52 / Away 52.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // selected in reverse order
    public void Acceptance_Q3_TwoMinutes_AwayScores12_Home2_MyTeamFromDown10ToTied(bool reverseSelection)
    {
        var q3At6 = Checkpoint(3, 6, home: 50, away: 40);
        var q3At4 = Checkpoint(3, 4, home: 52, away: 52);

        var c = reverseSelection
            ? GameReviewCalculator.Compare(Game(TeamSide.Away), q3At4, q3At6)
            : GameReviewCalculator.Compare(Game(TeamSide.Away), q3At6, q3At4);

        Assert.Equal(q3At6.Id, c.From.Id);
        Assert.Equal(q3At4.Id, c.To.Id);
        Assert.Equal(TimeSpan.FromMinutes(2), c.ElapsedGameTime);
        Assert.True(c.ScoresConsistent);
        Assert.Equal(12, c.AwayPoints);
        Assert.Equal(2, c.HomePoints);
        Assert.Equal(12, c.MyTeamPoints);
        Assert.Equal(2, c.OpponentPoints);
        Assert.Equal(-10, c.FromMyTeamMargin);
        Assert.Equal(0, c.ToMyTeamMargin);
        Assert.Equal(10, c.MyTeamMarginChange);
    }

    [Fact]
    public void Margin_IsAlwaysMyTeamMinusOpponent_SoMyTeamHomeFlipsTheSign()
    {
        var c = GameReviewCalculator.Compare(Game(TeamSide.Home), Checkpoint(3, 6, 50, 40), Checkpoint(3, 4, 52, 52));

        Assert.Equal(10, c.FromMyTeamMargin);
        Assert.Equal(0, c.ToMyTeamMargin);
        Assert.Equal(-10, c.MyTeamMarginChange);
        Assert.Equal(2, c.MyTeamPoints);
    }

    // ---- Timing: elapsed game time reuses GameTiming under the stored format

    [Fact]
    public void Elapsed_ComesFromGameTimingUnderTheGamesFormat()
    {
        var c = GameReviewCalculator.Compare(Game(), Checkpoint(1, 10, 0, 0), Checkpoint(3, 4, 52, 52));

        Assert.Equal(TimeSpan.Zero, c.FromElapsedGameTime);
        Assert.Equal(new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(4) }.ElapsedGameTime(Fiba), c.ToElapsedGameTime);
        Assert.Equal(TimeSpan.FromMinutes(26), c.ElapsedGameTime);
    }

    [Fact]
    public void EndOfQ2AndStartOfQ3_SameElapsedTime_StayDistinctAndOrdered()
    {
        var endQ2 = Checkpoint(2, 0, 36, 30);
        var startQ3 = Checkpoint(3, 10, 36, 30);

        var c = GameReviewCalculator.Compare(Game(), startQ3, endQ2);

        Assert.Equal(endQ2.Id, c.From.Id);
        Assert.Equal(startQ3.Id, c.To.Id);
        Assert.Equal(TimeSpan.Zero, c.ElapsedGameTime);
        Assert.Equal(0, c.HomePoints);
        Assert.Equal(0, c.MyTeamMarginChange);
    }

    [Fact]
    public void Overtime_UsesTheOvertimeLength()
    {
        // End of regulation (40:00) to OT1 2:00 (5-minute OT): 3:00 elapsed.
        var c = GameReviewCalculator.Compare(Game(), Checkpoint(4, 0, 80, 80), Checkpoint(5, 2, 86, 83));

        Assert.Equal(TimeSpan.FromMinutes(40), c.FromElapsedGameTime);
        Assert.Equal(TimeSpan.FromMinutes(43), c.ToElapsedGameTime);
        Assert.Equal(TimeSpan.FromMinutes(3), c.ElapsedGameTime);
        Assert.Equal(6, c.HomePoints);
        Assert.Equal(3, c.AwayPoints);
    }

    [Fact]
    public void AcrossOvertimes_EndOfOt1ToStartOfOt2_ZeroElapsed_ThenIntoOt2()
    {
        var game = Game();
        var endOt1 = Checkpoint(5, 0, 90, 90);
        var startOt2 = Checkpoint(6, 5, 90, 90);
        var ot2At1 = Checkpoint(6, 1, 97, 95);

        Assert.Equal(TimeSpan.Zero, GameReviewCalculator.Compare(game, endOt1, startOt2).ElapsedGameTime);
        Assert.Equal(TimeSpan.FromMinutes(4), GameReviewCalculator.Compare(game, ot2At1, endOt1).ElapsedGameTime);
    }

    [Theory]
    [InlineData(2, 20, 1, 5, 2, 15, 10)] // halves 2x20: H1 5:00 (15:00 played) -> H2 15:00 (25:00 played)
    [InlineData(8, 4, 3, 2, 6, 4, 10)]   // EasyBasket 8x4: P3 2:00 (10:00 played) -> P6 4:00 (20:00 played)
    [InlineData(8, 4, 8, 0, 9, 3, 2)]    // 8x4 with 5-min OT: end of P8 (32:00) -> OT1 3:00 (34:00)
    public void NonQuarterFormats_UseTheirOwnPeriodLengths(int periods, int minutes, int fromPeriod, int fromClock, int toPeriod, int toClock, int expectedMinutes)
    {
        var format = new GameFormat { RegulationPeriods = periods, RegulationPeriodMinutes = minutes, OvertimePeriodMinutes = 5 };

        // Passed later-first: the comparison still runs in game order.
        var c = GameReviewCalculator.Compare(Game(format: format), Checkpoint(toPeriod, toClock, 20, 20), Checkpoint(fromPeriod, fromClock, 10, 10));

        Assert.Equal(fromPeriod, c.From.Entry.Timing.CurrentPeriod);
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), c.ElapsedGameTime);
        Assert.Equal(10, c.HomePoints);
    }

    // ---- Decreasing scores

    [Fact]
    public void DecreasingScore_WithholdsPointsAndSwing_ButKeepsBothRecordedScores()
    {
        var c = GameReviewCalculator.Compare(Game(TeamSide.Away), Checkpoint(3, 6, 50, 40), Checkpoint(3, 4, 48, 52));

        Assert.False(c.ScoresConsistent);
        Assert.Equal(new[] { TeamSide.Home }, c.DecreasedScoreSides);
        Assert.Null(c.HomePoints);
        Assert.Null(c.AwayPoints);
        Assert.Null(c.MyTeamPoints);
        Assert.Null(c.MyTeamMarginChange);
        // The recorded values stay available so the coach can see what to review.
        Assert.Equal(50, c.From.Entry.HomeScore);
        Assert.Equal(48, c.To.Entry.HomeScore);
        Assert.Equal(-10, c.FromMyTeamMargin);
        Assert.Equal(4, c.ToMyTeamMargin);
    }

    [Fact]
    public void BothScoresDecreasing_ListsBothSides()
    {
        var c = GameReviewCalculator.Compare(Game(), Checkpoint(3, 6, 50, 40), Checkpoint(3, 4, 49, 39));

        Assert.Equal(new[] { TeamSide.Home, TeamSide.Away }, c.DecreasedScoreSides);
    }

    // ---- Interval box-score counts

    [Fact]
    public void NoStatsAtAll_EveryCountIsUnknown()
    {
        var c = GameReviewCalculator.Compare(Game(), Checkpoint(3, 6, 50, 40), Checkpoint(3, 4, 52, 52));

        Assert.All(c.HomeStats.Counts.Concat(c.AwayStats.Counts), count =>
        {
            Assert.Equal(IntervalCountStatus.Unknown, count.Status);
            Assert.Null(count.Value);
        });
        Assert.Equal(14, c.HomeStats.Counts.Count);
        Assert.False(c.HomeStats.HasAnyKnownCount);
    }

    [Fact]
    public void PartialStats_CountComputedOnlyWhenBothEndpointsHaveItForTheSameSide()
    {
        var from = Checkpoint(3, 6, 50, 40,
            homeStats: new CheckpointTeamStats { PersonalFouls = 8, Turnovers = 6 },
            awayStats: new CheckpointTeamStats { PersonalFouls = 5 });
        var to = Checkpoint(3, 4, 52, 52,
            homeStats: new CheckpointTeamStats { PersonalFouls = 10 },              // turnovers not recorded here
            awayStats: new CheckpointTeamStats { PersonalFouls = 5, Turnovers = 9 }); // turnovers only at the end

        var c = GameReviewCalculator.Compare(Game(), from, to);

        Assert.Equal(2, c.HomeStats["PersonalFouls"].Value);
        Assert.Equal(IntervalCountStatus.Unknown, c.HomeStats["Turnovers"].Status);
        Assert.Equal(6, c.HomeStats["Turnovers"].From);
        Assert.Null(c.HomeStats["Turnovers"].To);
        Assert.Equal(0, c.AwayStats["PersonalFouls"].Value); // a known zero, not unknown
        Assert.Equal(IntervalCountStatus.Known, c.AwayStats["PersonalFouls"].Status);
        // Away turnovers are known only at the end; Home's start value is never borrowed.
        Assert.Equal(IntervalCountStatus.Unknown, c.AwayStats["Turnovers"].Status);
        Assert.Null(c.AwayStats["Turnovers"].Value);
    }

    [Fact]
    public void DecreasingCount_IsFlaggedNotComputed_OtherCountsUnaffected()
    {
        var from = Checkpoint(3, 6, 50, 40, homeStats: new CheckpointTeamStats { PersonalFouls = 10, Assists = 7 });
        var to = Checkpoint(3, 4, 52, 52, homeStats: new CheckpointTeamStats { PersonalFouls = 9, Assists = 8 });

        var c = GameReviewCalculator.Compare(Game(), from, to);

        Assert.Equal(IntervalCountStatus.Decreased, c.HomeStats["PersonalFouls"].Status);
        Assert.Null(c.HomeStats["PersonalFouls"].Value);
        Assert.Equal((10, 9), (c.HomeStats["PersonalFouls"].From!.Value, c.HomeStats["PersonalFouls"].To!.Value));
        Assert.True(c.HomeStats.HasDecreasedCount);
        Assert.Equal(1, c.HomeStats["Assists"].Value);
        Assert.True(c.ScoresConsistent); // a count problem does not withhold the scoring summary
    }

    // ---- Shooting percentages from interval makes and attempts

    [Fact]
    public void Percentages_DerivedFromIntervalMakesAndAttempts()
    {
        var from = Checkpoint(3, 6, 50, 40, homeStats: new CheckpointTeamStats
        {
            FieldGoalsMade = 18, FieldGoalsAttempted = 40, ThreePointsMade = 4, ThreePointsAttempted = 12, FreeThrowsMade = 10, FreeThrowsAttempted = 14
        });
        var to = Checkpoint(3, 4, 56, 52, homeStats: new CheckpointTeamStats
        {
            FieldGoalsMade = 21, FieldGoalsAttempted = 44, ThreePointsMade = 4, ThreePointsAttempted = 12, FreeThrowsMade = 10, FreeThrowsAttempted = 14
        });

        var c = GameReviewCalculator.Compare(Game(), from, to);

        Assert.Equal(IntervalPercentageStatus.Available, c.HomeStats.FieldGoalPercentage.Status);
        Assert.Equal(3.0 / 4.0, c.HomeStats.FieldGoalPercentage.Value);
        // No three-point or free-throw attempts in the interval: no percentage, not 0%.
        Assert.Equal(IntervalPercentageStatus.NoAttempts, c.HomeStats.ThreePointPercentage.Status);
        Assert.Null(c.HomeStats.ThreePointPercentage.Value);
        Assert.Equal(IntervalPercentageStatus.NoAttempts, c.HomeStats.FreeThrowPercentage.Status);
        // Away recorded no shooting counts at all.
        Assert.Equal(IntervalPercentageStatus.Unknown, c.AwayStats.FieldGoalPercentage.Status);
    }

    [Fact]
    public void Percentage_KeepsFullPrecision()
    {
        var c = GameReviewCalculator.Compare(Game(),
            Checkpoint(1, 5, 0, 0, homeStats: new CheckpointTeamStats { FieldGoalsMade = 0, FieldGoalsAttempted = 0 }),
            Checkpoint(1, 2, 2, 0, homeStats: new CheckpointTeamStats { FieldGoalsMade = 1, FieldGoalsAttempted = 3 }));

        Assert.Equal(1.0 / 3.0, c.HomeStats.FieldGoalPercentage.Value);
    }

    [Fact]
    public void Percentage_UnknownWhenOnlyMakesOrAttemptsAreKnown_OrWhenACountDecreased()
    {
        var c = GameReviewCalculator.Compare(Game(),
            Checkpoint(3, 6, 50, 40,
                homeStats: new CheckpointTeamStats { FieldGoalsMade = 18 },
                awayStats: new CheckpointTeamStats { FreeThrowsMade = 6, FreeThrowsAttempted = 10 }),
            Checkpoint(3, 4, 52, 52,
                homeStats: new CheckpointTeamStats { FieldGoalsMade = 19, FieldGoalsAttempted = 41 },
                awayStats: new CheckpointTeamStats { FreeThrowsMade = 7, FreeThrowsAttempted = 9 }));

        Assert.Equal(IntervalPercentageStatus.Unknown, c.HomeStats.FieldGoalPercentage.Status);
        Assert.Equal(IntervalPercentageStatus.Unknown, c.AwayStats.FreeThrowPercentage.Status); // attempts decreased
        Assert.Equal(IntervalCountStatus.Decreased, c.AwayStats["FreeThrowsAttempted"].Status);
    }

    [Fact]
    public void Percentage_MoreIntervalMakesThanAttempts_IsInconsistent()
    {
        // Each endpoint is valid on its own (10/30, 14/32), but the interval is 4 of 2.
        var c = GameReviewCalculator.Compare(Game(),
            Checkpoint(3, 6, 50, 40, homeStats: new CheckpointTeamStats { FieldGoalsMade = 10, FieldGoalsAttempted = 30 }),
            Checkpoint(3, 4, 58, 52, homeStats: new CheckpointTeamStats { FieldGoalsMade = 14, FieldGoalsAttempted = 32 }));

        Assert.Equal(IntervalPercentageStatus.Inconsistent, c.HomeStats.FieldGoalPercentage.Status);
        Assert.Null(c.HomeStats.FieldGoalPercentage.Value);
    }

    // ---- Guard rails

    [Fact]
    public void SameCheckpointTwice_IsRejected()
    {
        var q3 = Checkpoint(3, 4, 52, 52);

        Assert.Throws<ArgumentException>(() => GameReviewCalculator.Compare(Game(), q3, q3));
    }

    [Fact]
    public void CheckpointsOfDifferentGames_AreRejected()
    {
        var other = Checkpoint(3, 4, 52, 52) with { GameSessionId = Guid.NewGuid() };

        Assert.Throws<ArgumentException>(() => GameReviewCalculator.Compare(Game(), Checkpoint(3, 6, 50, 40), other));
    }

    // ---- Timeline

    [Fact]
    public void Timeline_GameOrder_ElapsedGapsMarginsAndDecreaseFlags()
    {
        var game = Game(TeamSide.Away);
        var q3At4 = Checkpoint(3, 4, 52, 52);
        var q3At6 = Checkpoint(3, 6, 50, 40);
        var endQ2 = Checkpoint(2, 0, 44, 36);
        var startQ3 = Checkpoint(3, 10, 44, 36);
        var ot1 = Checkpoint(5, 3, 80, 78);
        var q3At2Wrong = Checkpoint(3, 2, 51, 55); // Home went down from 52

        var timeline = GameReviewCalculator.Timeline(game, new[] { q3At4, ot1, q3At6, q3At2Wrong, startQ3, endQ2 });

        Assert.Equal(new[] { endQ2.Id, startQ3.Id, q3At6.Id, q3At4.Id, q3At2Wrong.Id, ot1.Id }, timeline.Select(t => t.Checkpoint.Id));
        Assert.Equal(TimeSpan.FromMinutes(20), timeline[0].ElapsedGameTime);
        Assert.Null(timeline[0].SincePrevious);
        Assert.Equal(TimeSpan.Zero, timeline[1].SincePrevious);          // end Q2 -> start Q3: no game time
        Assert.Equal(TimeSpan.FromMinutes(4), timeline[2].SincePrevious); // unobserved play
        Assert.Equal(TimeSpan.FromMinutes(2), timeline[3].SincePrevious);
        Assert.Equal(TimeSpan.FromMinutes(42), timeline[5].ElapsedGameTime); // OT1 3:00 = 40 + 2
        Assert.Equal(new[] { -8, -8, -10, 0, 4, -2 }, timeline.Select(t => t.MyTeamMargin));
        Assert.Equal(new[] { false, false, false, false, true, false }, timeline.Select(t => t.ScoreDecreasedSincePrevious));
    }

    [Fact]
    public void Timeline_ZeroOrOneCheckpoint()
    {
        Assert.Empty(GameReviewCalculator.Timeline(Game(), Array.Empty<GameCheckpoint>()));

        var single = Assert.Single(GameReviewCalculator.Timeline(Game(), new[] { Checkpoint(1, 5, 8, 6) }));
        Assert.Equal(TimeSpan.FromMinutes(5), single.ElapsedGameTime);
        Assert.Null(single.SincePrevious);
        Assert.False(single.ScoreDecreasedSincePrevious);
    }
}
