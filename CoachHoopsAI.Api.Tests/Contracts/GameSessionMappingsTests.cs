using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Api.Tests.Contracts;

public class GameSessionMappingsTests
{
    private static GameSessionRequest MinimalRequest() => new()
    {
        HomeTeamName = "Falcons",
        AwayTeamName = "Hawks",
        MyTeam = "Away",
        GameDate = new DateOnly(2026, 11, 20),
        GameFormat = new GameFormatDto { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5, Name = " FIBA " }
    };

    private static GameSession SessionFrom(GameSessionDetails details) => new()
    {
        Id = Guid.NewGuid(),
        CreatedUtc = DateTime.UtcNow,
        UpdatedUtc = DateTime.UtcNow,
        Details = details
    };

    [Fact]
    public void ToGameSessionDetails_MinimalRequest_MapsRequiredFields()
    {
        var details = MinimalRequest().ToGameSessionDetails();

        Assert.Equal("Falcons", details.HomeTeamName);
        Assert.Equal("Hawks", details.AwayTeamName);
        Assert.Equal(TeamSide.Away, details.MyTeam);
        Assert.Equal(new DateOnly(2026, 11, 20), details.GameDate);
        Assert.Equal(4, details.GameFormat.RegulationPeriods);
        Assert.Equal(10, details.GameFormat.RegulationPeriodMinutes);
        Assert.Equal(5, details.GameFormat.OvertimePeriodMinutes);
        Assert.Equal("FIBA", details.GameFormat.Name);
        Assert.Null(details.Competition);
        Assert.Null(details.Season);
        Assert.Null(details.VenueName);
        Assert.Null(details.City);
        Assert.Empty(details.Officials);
    }

    [Theory]
    [InlineData("home", TeamSide.Home)]
    [InlineData(" Away ", TeamSide.Away)]
    public void ToGameSessionDetails_MyTeam_ParsedCaseInsensitively(string value, TeamSide expected)
    {
        var request = MinimalRequest();
        request.MyTeam = value;

        Assert.Equal(expected, request.ToGameSessionDetails().MyTeam);
    }

    [Fact]
    public void ToGameSessionDetails_NeutralSiteOmitted_IsUnknownNotNo()
    {
        var request = MinimalRequest();
        request.NeutralSite = null;

        Assert.Equal(NeutralSiteStatus.Unknown, request.ToGameSessionDetails().NeutralSite);
    }

    [Theory]
    [InlineData("Unknown", NeutralSiteStatus.Unknown)]
    [InlineData("Yes", NeutralSiteStatus.Yes)]
    [InlineData("No", NeutralSiteStatus.No)]
    public void ToGameSessionDetails_NeutralSite_MapsEachValueDistinctly(string value, NeutralSiteStatus expected)
    {
        var request = MinimalRequest();
        request.NeutralSite = value;

        Assert.Equal(expected, request.ToGameSessionDetails().NeutralSite);
    }

    [Fact]
    public void ToGameSessionDetails_TrimsTextAndDropsBlankOptionalValues()
    {
        var request = MinimalRequest();
        request.HomeTeamName = "  Falcons  ";
        request.Competition = "  ";
        request.VenueName = " Main Arena ";
        request.Officials = new List<string> { " A. Ref ", "", "   ", "B. Ref" };

        var details = request.ToGameSessionDetails();

        Assert.Equal("Falcons", details.HomeTeamName);
        Assert.Null(details.Competition);
        Assert.Equal("Main Arena", details.VenueName);
        Assert.Equal(new[] { "A. Ref", "B. Ref" }, details.Officials);
    }

    [Fact]
    public void ToGameSessionDetails_InvalidSide_Throws()
    {
        var request = MinimalRequest();
        request.MyTeam = "Neutral";

        Assert.Throws<ArgumentException>(() => request.ToGameSessionDetails());
    }

    [Fact]
    public void ToResponse_MyTeamAway_ReportsRoleAndDerivedNames()
    {
        var response = SessionFrom(MinimalRequest().ToGameSessionDetails()).ToResponse();

        Assert.Equal("Away", response.MyTeam);
        Assert.Equal("Hawks", response.MyTeamName);
        Assert.Equal("Falcons", response.OpponentTeamName);
        Assert.Equal("Falcons", response.HomeTeamName);
        Assert.Equal("Hawks", response.AwayTeamName);
    }

    [Fact]
    public void ToResponse_IdenticalTeamNames_RoleStillComesFromMyTeam()
    {
        var request = MinimalRequest();
        request.AwayTeamName = "Falcons";

        var response = SessionFrom(request.ToGameSessionDetails()).ToResponse();

        Assert.Equal("Away", response.MyTeam);
        Assert.Equal("Falcons", response.HomeTeamName);
        Assert.Equal("Falcons", response.AwayTeamName);
    }

    [Theory]
    [InlineData(NeutralSiteStatus.Unknown, "Unknown")]
    [InlineData(NeutralSiteStatus.Yes, "Yes")]
    [InlineData(NeutralSiteStatus.No, "No")]
    public void ToResponse_NeutralSite_RoundTripsAsDistinctStrings(NeutralSiteStatus status, string expected)
    {
        var details = MinimalRequest().ToGameSessionDetails() with { NeutralSite = status };

        Assert.Equal(expected, SessionFrom(details).ToResponse().NeutralSite);
    }

    [Fact]
    public void ToResponse_MapsIdTimestampsFormatAndOptionalFields()
    {
        var details = new GameSessionDetails
        {
            HomeTeamName = "Falcons",
            AwayTeamName = "Hawks",
            MyTeam = TeamSide.Home,
            GameDate = new DateOnly(2026, 1, 2),
            GameFormat = new GameFormat { RegulationPeriods = 8, RegulationPeriodMinutes = 4, OvertimePeriodMinutes = 2, Name = "EasyBasket 8x4" },
            Competition = "Cup",
            Season = "2025/2026",
            VenueName = "Main Arena",
            City = "Uppsala",
            NeutralSite = NeutralSiteStatus.Yes,
            Officials = new[] { "A. Ref" }
        };
        var session = SessionFrom(details);

        var response = session.ToResponse();

        Assert.Equal(session.Id, response.Id);
        Assert.Equal(session.CreatedUtc, response.CreatedUtc);
        Assert.Equal(session.UpdatedUtc, response.UpdatedUtc);
        Assert.Equal(8, response.GameFormat.RegulationPeriods);
        Assert.Equal(4, response.GameFormat.RegulationPeriodMinutes);
        Assert.Equal(2, response.GameFormat.OvertimePeriodMinutes);
        Assert.Equal("EasyBasket 8x4", response.GameFormat.Name);
        Assert.Equal("Cup", response.Competition);
        Assert.Equal("2025/2026", response.Season);
        Assert.Equal("Main Arena", response.VenueName);
        Assert.Equal("Uppsala", response.City);
        Assert.Equal(new[] { "A. Ref" }, response.Officials);
    }

    // ---- M4B

    [Fact]
    public void ToGameSessionDetails_PeriodEndCaptureOmitted_IsEnabled()
    {
        Assert.True(MinimalRequest().ToGameSessionDetails().PeriodEndCaptureEnabled);
    }

    [Fact]
    public void ToGameSessionDetails_PeriodEndCaptureFalse_IsTheOptOut()
    {
        var request = MinimalRequest();
        request.PeriodEndCaptureEnabled = false;

        Assert.False(request.ToGameSessionDetails().PeriodEndCaptureEnabled);
    }

    [Fact]
    public void ToResponse_ReportsPeriodEndCaptureAndFormatLock()
    {
        var session = SessionFrom(MinimalRequest().ToGameSessionDetails() with { PeriodEndCaptureEnabled = false }) with { FormatLocked = true };

        var response = session.ToResponse();

        Assert.False(response.PeriodEndCaptureEnabled);
        Assert.True(response.FormatLocked);
    }
}
