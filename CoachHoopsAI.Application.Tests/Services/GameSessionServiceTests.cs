using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Application.Tests.TestDoubles;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Tests.Services;

public class GameSessionServiceTests
{
    private static GameSessionDetails MinimalDetails(TeamSide myTeam = TeamSide.Home) => new()
    {
        HomeTeamName = "Falcons",
        AwayTeamName = "Hawks",
        MyTeam = myTeam,
        GameDate = new DateOnly(2026, 11, 20),
        GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
    };

    [Fact]
    public async Task CreateAsync_MinimalDetails_AssignsIdAndStoresSession()
    {
        var repo = new FakeGameSessionRepository();
        var sut = new GameSessionService(repo);

        var created = await sut.CreateAsync(MinimalDetails());

        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Equal(created.CreatedUtc, created.UpdatedUtc);
        Assert.Same(created, repo.Store[created.Id]);
    }

    [Fact]
    public async Task CreateAsync_SameTeamsAndDateTwice_ProducesDistinctIds()
    {
        var repo = new FakeGameSessionRepository();
        var sut = new GameSessionService(repo);

        var first = await sut.CreateAsync(MinimalDetails());
        var second = await sut.CreateAsync(MinimalDetails());

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, repo.Store.Count);
    }

    [Fact]
    public async Task UpdateAsync_AddingOptionalMetadata_PreservesIdAndCreatedUtc()
    {
        var repo = new FakeGameSessionRepository();
        var sut = new GameSessionService(repo);
        var created = await sut.CreateAsync(MinimalDetails());

        var updated = await sut.UpdateAsync(created.Id, MinimalDetails() with
        {
            VenueName = "Main Arena",
            Competition = "Division 1",
            Season = "2026/2027",
            Officials = new[] { "A. Ref", "B. Ref" }
        });

        Assert.NotNull(updated);
        Assert.Equal(created.Id, updated!.Id);
        Assert.Equal(created.CreatedUtc, updated.CreatedUtc);
        Assert.True(updated.UpdatedUtc >= created.UpdatedUtc);

        var reloaded = await sut.GetAsync(created.Id);
        Assert.Equal("Main Arena", reloaded!.Details.VenueName);
        Assert.Equal("Division 1", reloaded.Details.Competition);
        Assert.Equal("2026/2027", reloaded.Details.Season);
        Assert.Equal(new[] { "A. Ref", "B. Ref" }, reloaded.Details.Officials);
    }

    [Fact]
    public async Task UpdateAsync_MyTeamAwayThenTeamNameEdited_KeepsAwayPerspective()
    {
        var repo = new FakeGameSessionRepository();
        var sut = new GameSessionService(repo);
        var created = await sut.CreateAsync(MinimalDetails(TeamSide.Away));

        await sut.UpdateAsync(created.Id, MinimalDetails(TeamSide.Away) with { AwayTeamName = "Hawks U18" });
        var reloaded = await sut.GetAsync(created.Id);

        Assert.Equal(TeamSide.Away, reloaded!.Details.MyTeam);
        Assert.Equal("Hawks U18", reloaded.Details.MyTeamName);
        Assert.Equal("Falcons", reloaded.Details.OpponentTeamName);
    }

    [Fact]
    public async Task UpdateAsync_UnknownId_ReturnsNullAndStoresNothing()
    {
        var repo = new FakeGameSessionRepository();
        var sut = new GameSessionService(repo);

        var result = await sut.UpdateAsync(Guid.NewGuid(), MinimalDetails());

        Assert.Null(result);
        Assert.Empty(repo.Store);
    }

    [Fact]
    public async Task GetAsync_UnknownId_ReturnsNull()
    {
        var sut = new GameSessionService(new FakeGameSessionRepository());

        Assert.Null(await sut.GetAsync(Guid.NewGuid()));
    }
}
