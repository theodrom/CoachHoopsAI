using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using FluentValidation.Results;

namespace CoachHoopsAI.Api.Tests.Validators;

public class GameCheckpointRequestValidatorTests
{
    private static readonly GameCheckpointRequestValidator EntryValidator =
        new(new GameTimingDtoValidator(), new CheckpointTeamStatsDtoValidator());

    private readonly CreateGameCheckpointRequestValidator _createValidator = new(EntryValidator);

    // Period, clock, and both scores - all a checkpoint needs.
    private static CreateGameCheckpointRequest ScoreOnly(string? source = null, int clockSeconds = 240) => new()
    {
        Timing = new GameTimingDto { CurrentPeriod = 3, ClockRemainingSeconds = clockSeconds },
        HomeScore = 44,
        AwayScore = 44,
        Source = source
    };

    private static bool HasErrorFor(ValidationResult result, string property) =>
        result.Errors.Any(e => e.PropertyName == property);

    [Fact]
    public void Validate_ScoreOnly_Passes()
    {
        Assert.True(_createValidator.Validate(ScoreOnly()).IsValid);
    }

    [Fact]
    public void Validate_ZeroZeroAtTipOff_Passes()
    {
        var request = ScoreOnly();
        request.Timing = new GameTimingDto { CurrentPeriod = 1, ClockRemainingSeconds = 600 };
        request.HomeScore = 0;
        request.AwayScore = 0;

        Assert.True(_createValidator.Validate(request).IsValid);
    }

    [Fact]
    public void Validate_MissingTimingAndScores_Fails()
    {
        var result = _createValidator.Validate(new CreateGameCheckpointRequest());

        Assert.True(HasErrorFor(result, "Timing"));
        Assert.True(HasErrorFor(result, "HomeScore"));
        Assert.True(HasErrorFor(result, "AwayScore"));
    }

    [Fact]
    public void Validate_NegativeScore_Fails()
    {
        var request = ScoreOnly();
        request.AwayScore = -1;

        Assert.True(HasErrorFor(_createValidator.Validate(request), "AwayScore"));
    }

    [Fact]
    public void Validate_PeriodZeroOrNegativeClock_ReusesGameTimingRules()
    {
        var request = ScoreOnly();
        request.Timing = new GameTimingDto { CurrentPeriod = 0, ClockRemainingSeconds = -5 };

        var result = _createValidator.Validate(request);

        Assert.True(HasErrorFor(result, "Timing.CurrentPeriod"));
        Assert.True(HasErrorFor(result, "Timing.ClockRemainingSeconds"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Manual")]
    [InlineData("manual")]
    [InlineData("PeriodEnd")]
    [InlineData("periodend")]
    public void Validate_KnownSource_Passes(string? source)
    {
        Assert.True(_createValidator.Validate(ScoreOnly(source, clockSeconds: 0)).IsValid);
    }

    [Theory]
    [InlineData("Live")]
    [InlineData("1")]
    public void Validate_UnknownSource_Fails(string source)
    {
        Assert.True(HasErrorFor(_createValidator.Validate(ScoreOnly(source)), "Source"));
    }

    [Fact]
    public void Validate_PeriodEndAwayFromZero_Fails()
    {
        var result = _createValidator.Validate(ScoreOnly("PeriodEnd", clockSeconds: 30));

        Assert.True(HasErrorFor(result, "Timing.ClockRemainingSeconds"));
    }

    [Fact]
    public void Validate_OptionalStatsForBothSides_Pass()
    {
        var request = ScoreOnly();
        request.HomeStats = new CheckpointTeamStatsDto { Points = 44, PersonalFouls = 11 };
        request.AwayStats = new CheckpointTeamStatsDto { Turnovers = 8 };

        Assert.True(_createValidator.Validate(request).IsValid);
    }

    [Fact]
    public void Validate_InvalidStats_AreReportedUnderTheirSide()
    {
        var request = ScoreOnly();
        request.AwayStats = new CheckpointTeamStatsDto { FieldGoalsMade = 20, FieldGoalsAttempted = 10 };

        Assert.True(HasErrorFor(_createValidator.Validate(request), "AwayStats.FieldGoalsMade"));
    }

    [Fact]
    public void Validate_BoxScorePointsDisagreeWithScore_Fails()
    {
        var request = ScoreOnly();
        request.HomeStats = new CheckpointTeamStatsDto { Points = 42 };

        var result = _createValidator.Validate(request);

        Assert.True(HasErrorFor(result, "HomeStats.Points"));
        Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("authoritative"));
    }

    [Fact]
    public void Validate_MadeShotsAddUpToTheScore_Passes()
    {
        var request = ScoreOnly(); // 44
        // 2 x 15 + 4 + 10 = 44
        request.HomeStats = new CheckpointTeamStatsDto { FieldGoalsMade = 15, ThreePointsMade = 4, FreeThrowsMade = 10 };

        Assert.True(_createValidator.Validate(request).IsValid);
    }

    [Fact]
    public void Validate_MadeShotsDisagreeWithScore_Fails()
    {
        var request = ScoreOnly(); // 44
        // 2 x 15 + 4 + 8 = 42
        request.AwayStats = new CheckpointTeamStatsDto { FieldGoalsMade = 15, ThreePointsMade = 4, FreeThrowsMade = 8 };

        var result = _createValidator.Validate(request);

        Assert.True(HasErrorFor(result, "AwayStats"));
        Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("add up to 42"));
    }

    [Fact]
    public void Validate_PartialMakes_AreNotCheckedAgainstTheScore()
    {
        var request = ScoreOnly();
        request.HomeStats = new CheckpointTeamStatsDto { FieldGoalsMade = 15, FreeThrowsMade = 8 }; // 3PM unknown

        Assert.True(_createValidator.Validate(request).IsValid);
    }

    [Fact]
    public void CorrectionValidator_HasNoSourceButSameEntryRules()
    {
        var request = new GameCheckpointRequest
        {
            Timing = new GameTimingDto { CurrentPeriod = 3, ClockRemainingSeconds = 360 },
            HomeScore = 40,
            AwayScore = 30,
            HomeStats = new CheckpointTeamStatsDto { Points = 41 }
        };

        var result = EntryValidator.Validate(request);

        Assert.False(result.IsValid);
        Assert.True(HasErrorFor(result, "HomeStats.Points"));
    }
}
