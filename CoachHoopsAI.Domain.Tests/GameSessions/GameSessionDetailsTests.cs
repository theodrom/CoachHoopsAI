using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Domain.Tests.GameSessions;

public class GameSessionDetailsTests
{
    private static GameSessionDetails Details(TeamSide myTeam) => new()
    {
        HomeTeamName = "Falcons",
        AwayTeamName = "Hawks",
        MyTeam = myTeam,
        GameDate = new DateOnly(2026, 11, 20),
        GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
    };

    [Fact]
    public void MyTeamHome_NamesFollowHomeSide()
    {
        var d = Details(TeamSide.Home);

        Assert.Equal(TeamSide.Away, d.OpponentSide);
        Assert.Equal("Falcons", d.MyTeamName);
        Assert.Equal("Hawks", d.OpponentTeamName);
    }

    [Fact]
    public void MyTeamAway_NamesFollowAwaySide()
    {
        var d = Details(TeamSide.Away);

        Assert.Equal(TeamSide.Home, d.OpponentSide);
        Assert.Equal("Hawks", d.MyTeamName);
        Assert.Equal("Falcons", d.OpponentTeamName);
    }

    [Fact]
    public void EditingMyTeamName_KeepsSideAndUpdatesDerivedName()
    {
        var edited = Details(TeamSide.Away) with { AwayTeamName = "Hawks U18" };

        Assert.Equal(TeamSide.Away, edited.MyTeam);
        Assert.Equal("Hawks U18", edited.MyTeamName);
        Assert.Equal("Falcons", edited.OpponentTeamName);
    }

    [Fact]
    public void IdenticalTeamNames_SideStillDeterminesRoles()
    {
        var d = Details(TeamSide.Away) with { HomeTeamName = "Falcons", AwayTeamName = "Falcons" };

        Assert.Equal(TeamSide.Away, d.MyTeam);
        Assert.Equal(TeamSide.Home, d.OpponentSide);
        Assert.Equal("Falcons", d.MyTeamName);
        Assert.Equal("Falcons", d.OpponentTeamName);
    }

    [Fact]
    public void Defaults_NeutralSiteUnknownAndNoOfficials()
    {
        var d = Details(TeamSide.Home);

        Assert.Equal(NeutralSiteStatus.Unknown, d.NeutralSite);
        Assert.Empty(d.Officials);
    }
}
