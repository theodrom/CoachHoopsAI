using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;

namespace CoachHoopsAI.Api.Tests.Validators;

public class GameSessionRequestValidatorTests
{
    private readonly GameSessionRequestValidator _validator = new(new GameFormatDtoValidator());

    // Only the required fields - the minimal tip-off entry.
    private static GameSessionRequest MinimalRequest() => new()
    {
        HomeTeamName = "Falcons",
        AwayTeamName = "Hawks",
        MyTeam = "Away",
        GameDate = new DateOnly(2026, 11, 20),
        GameFormat = new GameFormatDto { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
    };

    private static bool HasErrorFor(FluentValidation.Results.ValidationResult result, string property) =>
        result.Errors.Any(e => e.PropertyName == property);

    [Fact]
    public void Validate_MinimalRequiredFields_Passes()
    {
        Assert.True(_validator.Validate(MinimalRequest()).IsValid);
    }

    [Fact]
    public void Validate_AllOptionalFields_Passes()
    {
        var request = MinimalRequest();
        request.Competition = "Division 1";
        request.Season = "2026/2027";
        request.VenueName = "Main Arena";
        request.City = "Stockholm";
        request.NeutralSite = "Yes";
        request.Officials = new List<string> { "A. Ref", "B. Ref", "C. Ref" };

        Assert.True(_validator.Validate(request).IsValid);
    }

    [Fact]
    public void Validate_PastGameDate_Passes()
    {
        var request = MinimalRequest();
        request.GameDate = new DateOnly(2019, 3, 1);

        Assert.True(_validator.Validate(request).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingHomeTeamName_Fails(string? name)
    {
        var request = MinimalRequest();
        request.HomeTeamName = name;

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.True(HasErrorFor(result, nameof(GameSessionRequest.HomeTeamName)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingAwayTeamName_Fails(string? name)
    {
        var request = MinimalRequest();
        request.AwayTeamName = name;

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.True(HasErrorFor(result, nameof(GameSessionRequest.AwayTeamName)));
    }

    [Fact]
    public void Validate_TeamNameTooLong_Fails()
    {
        var request = MinimalRequest();
        request.HomeTeamName = new string('x', GameSessionRequestValidator.TeamNameMaxLength + 1);

        Assert.True(HasErrorFor(_validator.Validate(request), nameof(GameSessionRequest.HomeTeamName)));
    }

    // Regression: identical Home and Away display names are allowed (the sides are
    // distinguished by role, not name), including case/whitespace variants.
    [Theory]
    [InlineData("Falcons")]
    [InlineData(" falcons ")]
    public void Validate_SameHomeAndAwayName_Passes(string away)
    {
        var request = MinimalRequest();
        request.AwayTeamName = away;

        Assert.True(_validator.Validate(request).IsValid);
    }

    [Theory]
    [InlineData("Home")]
    [InlineData("Away")]
    [InlineData("home")]
    [InlineData(" AWAY ")]
    public void Validate_ValidMyTeam_Passes(string side)
    {
        var request = MinimalRequest();
        request.MyTeam = side;

        Assert.True(_validator.Validate(request).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Neutral")]
    [InlineData("Falcons")] // a team name is not a side
    [InlineData("0")]       // numeric enum values are not accepted
    [InlineData("1")]
    public void Validate_InvalidMyTeam_Fails(string? side)
    {
        var request = MinimalRequest();
        request.MyTeam = side;

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.True(HasErrorFor(result, nameof(GameSessionRequest.MyTeam)));
    }

    [Fact]
    public void Validate_MissingGameDate_Fails()
    {
        var request = MinimalRequest();
        request.GameDate = null;

        Assert.True(HasErrorFor(_validator.Validate(request), nameof(GameSessionRequest.GameDate)));
    }

    [Fact]
    public void Validate_GameDateBefore1900_Fails()
    {
        var request = MinimalRequest();
        request.GameDate = new DateOnly(1899, 12, 31);

        Assert.True(HasErrorFor(_validator.Validate(request), nameof(GameSessionRequest.GameDate)));
    }

    [Fact]
    public void Validate_MissingGameFormat_Fails()
    {
        var request = MinimalRequest();
        request.GameFormat = null;

        Assert.True(HasErrorFor(_validator.Validate(request), nameof(GameSessionRequest.GameFormat)));
    }

    [Theory]
    [InlineData(0, 10, 5, "GameFormat.RegulationPeriods")]
    [InlineData(4, 0, 5, "GameFormat.RegulationPeriodMinutes")]
    [InlineData(4, 10, 0, "GameFormat.OvertimePeriodMinutes")]
    public void Validate_InvalidGameFormat_ReusesGameFormatValidation(int periods, int minutes, int otMinutes, string expectedProperty)
    {
        var request = MinimalRequest();
        request.GameFormat = new GameFormatDto
        {
            RegulationPeriods = periods,
            RegulationPeriodMinutes = minutes,
            OvertimePeriodMinutes = otMinutes
        };

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.True(HasErrorFor(result, expectedProperty));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Unknown")]
    [InlineData("Yes")]
    [InlineData("No")]
    [InlineData("no")]
    public void Validate_ValidNeutralSite_Passes(string? value)
    {
        var request = MinimalRequest();
        request.NeutralSite = value;

        Assert.True(_validator.Validate(request).IsValid);
    }

    [Theory]
    [InlineData("Maybe")]
    [InlineData("true")]
    [InlineData("0")]
    public void Validate_InvalidNeutralSite_Fails(string value)
    {
        var request = MinimalRequest();
        request.NeutralSite = value;

        Assert.True(HasErrorFor(_validator.Validate(request), nameof(GameSessionRequest.NeutralSite)));
    }

    [Fact]
    public void Validate_OfficialNameTooLong_Fails()
    {
        var request = MinimalRequest();
        request.Officials = new List<string> { new string('x', GameSessionRequestValidator.OfficialNameMaxLength + 1) };

        Assert.False(_validator.Validate(request).IsValid);
    }

    [Fact]
    public void Validate_TooManyOfficials_Fails()
    {
        var request = MinimalRequest();
        request.Officials = Enumerable.Range(1, GameSessionRequestValidator.MaxOfficials + 1)
            .Select(i => $"Official {i}")
            .ToList();

        Assert.True(HasErrorFor(_validator.Validate(request), nameof(GameSessionRequest.Officials)));
    }

    [Theory]
    [InlineData(nameof(GameSessionRequest.Competition), 121)]
    [InlineData(nameof(GameSessionRequest.Season), 21)]
    [InlineData(nameof(GameSessionRequest.VenueName), 121)]
    [InlineData(nameof(GameSessionRequest.City), 81)]
    public void Validate_OptionalTextTooLong_Fails(string property, int length)
    {
        var request = MinimalRequest();
        var value = new string('x', length);
        typeof(GameSessionRequest).GetProperty(property)!.SetValue(request, value);

        Assert.True(HasErrorFor(_validator.Validate(request), property));
    }
}
