using CoachHoopsAI.Application.Models;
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

        var result = await sut.UpdateAsync(created.Id, MinimalDetails() with
        {
            VenueName = "Main Arena",
            Competition = "Division 1",
            Season = "2026/2027",
            Officials = new[] { "A. Ref", "B. Ref" }
        });

        Assert.Equal(GameSessionUpdateStatus.Updated, result.Status);
        var updated = result.Session!;
        Assert.Equal(created.Id, updated.Id);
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
    public async Task UpdateAsync_UnknownId_ReturnsNotFoundAndStoresNothing()
    {
        var repo = new FakeGameSessionRepository();
        var sut = new GameSessionService(repo);

        var result = await sut.UpdateAsync(Guid.NewGuid(), MinimalDetails());

        Assert.Equal(GameSessionUpdateStatus.NotFound, result.Status);
        Assert.Null(result.Session);
        Assert.Empty(repo.Store);
    }

    [Fact]
    public async Task GetAsync_UnknownId_ReturnsNull()
    {
        var sut = new GameSessionService(new FakeGameSessionRepository());

        Assert.Null(await sut.GetAsync(Guid.NewGuid()));
    }

    // ---- M4B: format lock and period-end setting

    private static GameSession Seed(FakeGameSessionRepository repo, bool formatLocked)
    {
        var session = new GameSession
        {
            Id = Guid.NewGuid(),
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow,
            FormatLocked = formatLocked,
            Details = MinimalDetails()
        };
        repo.Store.Add(session.Id, session);
        return session;
    }

    [Fact]
    public async Task UpdateAsync_NoCheckpoints_FormatCanChange()
    {
        var repo = new FakeGameSessionRepository();
        var session = Seed(repo, formatLocked: false);

        var result = await new GameSessionService(repo).UpdateAsync(session.Id, MinimalDetails() with
        {
            GameFormat = MinimalDetails().GameFormat with { RegulationPeriodMinutes = 12 }
        });

        Assert.Equal(GameSessionUpdateStatus.Updated, result.Status);
        Assert.Equal(12, repo.Store[session.Id].Details.GameFormat.RegulationPeriodMinutes);
    }

    [Theory]
    [InlineData(2, 10, 5)]
    [InlineData(4, 12, 5)]
    [InlineData(4, 10, 3)]
    public async Task UpdateAsync_FormatLocked_TimeStructureChange_IsRejected_AndNothingIsStored(int periods, int minutes, int otMinutes)
    {
        var repo = new FakeGameSessionRepository();
        var session = Seed(repo, formatLocked: true);

        var result = await new GameSessionService(repo).UpdateAsync(session.Id, MinimalDetails() with
        {
            VenueName = "Main Arena",
            GameFormat = new GameFormat { RegulationPeriods = periods, RegulationPeriodMinutes = minutes, OvertimePeriodMinutes = otMinutes }
        });

        Assert.Equal(GameSessionUpdateStatus.FormatLocked, result.Status);
        Assert.Equal(0, repo.UpdateCalls);
        Assert.Same(session, repo.Store[session.Id]);
    }

    [Fact]
    public async Task UpdateAsync_FormatLocked_MetadataAndFormatNameStillEditable()
    {
        var repo = new FakeGameSessionRepository();
        var session = Seed(repo, formatLocked: true);

        var result = await new GameSessionService(repo).UpdateAsync(session.Id, MinimalDetails(TeamSide.Away) with
        {
            AwayTeamName = "Hawks U18",
            VenueName = "Main Arena",
            PeriodEndCaptureEnabled = false,
            GameFormat = MinimalDetails().GameFormat with { Name = "FIBA" }
        });

        Assert.Equal(GameSessionUpdateStatus.Updated, result.Status);
        var stored = repo.Store[session.Id];
        Assert.True(stored.FormatLocked);
        Assert.Equal(TeamSide.Away, stored.Details.MyTeam);
        Assert.Equal("Main Arena", stored.Details.VenueName);
        Assert.Equal("FIBA", stored.Details.GameFormat.Name);
        Assert.False(stored.Details.PeriodEndCaptureEnabled);
    }

    [Fact]
    public async Task UpdateAsync_FirstCheckpointLandsBeforeTheWrite_FormatChangeIsRecheckedAndRejected()
    {
        var repo = new FakeGameSessionRepository();
        var session = Seed(repo, formatLocked: false);
        repo.BeforeUpdate = (r, _) => r.LockFormat(session.Id);

        var result = await new GameSessionService(repo).UpdateAsync(session.Id, MinimalDetails() with
        {
            GameFormat = MinimalDetails().GameFormat with { RegulationPeriodMinutes = 12 }
        });

        Assert.Equal(GameSessionUpdateStatus.FormatLocked, result.Status);
        Assert.Equal(1, repo.UpdateCalls);
        Assert.Equal(10, repo.Store[session.Id].Details.GameFormat.RegulationPeriodMinutes);
    }

    [Fact]
    public async Task UpdateAsync_FirstCheckpointLandsBeforeTheWrite_MetadataEditIsRetriedAndSaved()
    {
        var repo = new FakeGameSessionRepository();
        var session = Seed(repo, formatLocked: false);
        repo.BeforeUpdate = (r, _) => r.LockFormat(session.Id);

        var result = await new GameSessionService(repo).UpdateAsync(session.Id, MinimalDetails() with { City = "Stockholm" });

        Assert.Equal(GameSessionUpdateStatus.Updated, result.Status);
        Assert.Equal(2, repo.UpdateCalls);
        Assert.Equal("Stockholm", repo.Store[session.Id].Details.City);
        Assert.True(result.Session!.FormatLocked);
    }
}
