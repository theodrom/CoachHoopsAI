using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;

namespace CoachHoopsAI.Api.Tests.Validators;

public class CheckpointTeamStatsDtoValidatorTests
{
    private readonly CheckpointTeamStatsDtoValidator _validator = new();
    private readonly TeamStatsDtoValidator _teamStatsValidator = new();

    [Fact]
    public void Validate_AllCountsUnknown_Passes()
    {
        Assert.True(_validator.Validate(new CheckpointTeamStatsDto()).IsValid);
    }

    [Fact]
    public void Validate_FoulsOnly_Passes()
    {
        Assert.True(_validator.Validate(new CheckpointTeamStatsDto { PersonalFouls = 9 }).IsValid);
    }

    [Fact]
    public void Validate_NegativeKnownCount_Fails()
    {
        var result = _validator.Validate(new CheckpointTeamStatsDto { Turnovers = -1 });

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CheckpointTeamStatsDto.Turnovers));
    }

    [Fact]
    public void Validate_MadeWithoutAttempts_IsNotComparedAgainstAnUnknownCount()
    {
        // 12 made with attempts unknown is fine; unknown is never treated as zero.
        Assert.True(_validator.Validate(new CheckpointTeamStatsDto { FieldGoalsMade = 12, ThreePointsMade = 3 }).IsValid);
    }

    [Fact]
    public void Validate_MadeExceedsKnownAttempts_Fails()
    {
        var result = _validator.Validate(new CheckpointTeamStatsDto { FreeThrowsMade = 8, FreeThrowsAttempted = 6 });

        Assert.Contains(result.Errors, e => e.ErrorMessage == "FreeThrowsMade cannot exceed FreeThrowsAttempted.");
    }

    // With every count known, the checkpoint validator must agree with the existing
    // TeamStatsDtoValidator - same verdict, same messages.
    public static TheoryData<TeamStatsDto> FullyKnownCases() => new()
    {
        Full(),
        Full(s => s.FieldGoalsMade = 40),               // FGM > FGA
        Full(s => s.ThreePointsMade = 12),              // 3PM > 3PA
        Full(s => s.FreeThrowsMade = 20),               // FTM > FTA
        Full(s => { s.ThreePointsMade = 9; s.ThreePointsAttempted = 30; s.FieldGoalsMade = 8; }), // 3PM > FGM
        Full(s => s.ThreePointsAttempted = 40),         // 3PA > FGA
        Full(s => s.Blocks = -2),
        Full(s => s.Points = -1)
    };

    [Theory]
    [MemberData(nameof(FullyKnownCases))]
    public void Validate_EveryCountKnown_MatchesTeamStatsDtoValidator(TeamStatsDto full)
    {
        var expected = _teamStatsValidator.Validate(full);
        var actual = _validator.Validate(ToCheckpointStats(full));

        Assert.Equal(expected.IsValid, actual.IsValid);
        Assert.Equal(
            expected.Errors.Select(e => (e.PropertyName, e.ErrorMessage)).OrderBy(x => x),
            actual.Errors.Select(e => (e.PropertyName, e.ErrorMessage)).OrderBy(x => x));
    }

    private static TeamStatsDto Full(Action<TeamStatsDto>? change = null)
    {
        var s = new TeamStatsDto
        {
            Points = 50, FieldGoalsMade = 18, FieldGoalsAttempted = 38, ThreePointsMade = 6, ThreePointsAttempted = 16,
            FreeThrowsMade = 8, FreeThrowsAttempted = 11, OffensiveRebounds = 7, DefensiveRebounds = 15, Assists = 10,
            Turnovers = 9, Steals = 4, Blocks = 2, PersonalFouls = 12
        };
        change?.Invoke(s);
        return s;
    }

    private static CheckpointTeamStatsDto ToCheckpointStats(TeamStatsDto s) => new()
    {
        Points = s.Points, FieldGoalsMade = s.FieldGoalsMade, FieldGoalsAttempted = s.FieldGoalsAttempted,
        ThreePointsMade = s.ThreePointsMade, ThreePointsAttempted = s.ThreePointsAttempted,
        FreeThrowsMade = s.FreeThrowsMade, FreeThrowsAttempted = s.FreeThrowsAttempted,
        OffensiveRebounds = s.OffensiveRebounds, DefensiveRebounds = s.DefensiveRebounds, Assists = s.Assists,
        Turnovers = s.Turnovers, Steals = s.Steals, Blocks = s.Blocks, PersonalFouls = s.PersonalFouls
    };
}
