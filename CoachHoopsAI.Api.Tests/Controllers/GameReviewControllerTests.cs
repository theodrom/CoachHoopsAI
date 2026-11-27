using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Controllers;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameReview;
using CoachHoopsAI.Domain.GameSessions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Tests.Controllers;

public class GameReviewControllerTests
{
    private sealed class FakeReviewService : IGameReviewService
    {
        public GameReviewResult? Review { get; set; }
        public CheckpointComparisonResult Comparison { get; set; } = new(CheckpointComparisonStatus.SessionNotFound);
        public int CompareCalls { get; private set; }

        public Task<GameReviewResult?> GetAsync(Guid gameSessionId) => Task.FromResult(Review);

        public Task<CheckpointComparisonResult> CompareAsync(Guid gameSessionId, Guid firstCheckpointId, Guid secondCheckpointId)
        {
            CompareCalls++;
            return Task.FromResult(Comparison);
        }
    }

    private readonly FakeReviewService _service = new();
    private readonly GameReviewController _sut;

    public GameReviewControllerTests()
    {
        _sut = new GameReviewController(_service) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
    }

    private static GameSession Session() => new()
    {
        Id = Guid.NewGuid(),
        CreatedUtc = DateTime.UtcNow,
        UpdatedUtc = DateTime.UtcNow,
        Details = new GameSessionDetails
        {
            HomeTeamName = "Falcons",
            AwayTeamName = "Hawks",
            MyTeam = TeamSide.Away,
            GameDate = new DateOnly(2026, 11, 20),
            GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
        }
    };

    private static GameCheckpoint Checkpoint(Guid gameId, int minutes, int home, int away) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = gameId,
        Source = CheckpointSource.Manual,
        CreatedUtc = DateTime.UtcNow,
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(minutes) },
            HomeScore = home,
            AwayScore = away
        }
    };

    [Fact]
    public async Task Get_UnknownGame_Returns404()
    {
        Assert.IsType<NotFoundResult>((await _sut.Get(Guid.NewGuid())).Result);
    }

    [Fact]
    public async Task Get_Found_Returns200WithTheReview()
    {
        var session = Session();
        _service.Review = new GameReviewResult(session, Array.Empty<ReviewTimelineEntry>());

        var ok = Assert.IsType<OkObjectResult>((await _sut.Get(session.Id)).Result);

        var body = Assert.IsType<GameReviewResponse>(ok.Value);
        Assert.Equal(session.Id, body.Game.Id);
        Assert.False(body.CanCompare);
    }

    [Fact]
    public async Task Compare_Compared_Returns200()
    {
        var session = Session();
        var a = Checkpoint(session.Id, 6, 50, 40);
        var b = Checkpoint(session.Id, 4, 52, 52);
        _service.Comparison = new CheckpointComparisonResult(
            CheckpointComparisonStatus.Compared, session, GameReviewCalculator.Compare(session.Details, b, a));

        var ok = Assert.IsType<OkObjectResult>((await _sut.Compare(session.Id, b.Id, a.Id)).Result);

        var body = Assert.IsType<CheckpointComparisonResponse>(ok.Value);
        Assert.Equal(a.Id, body.From.Id);
        Assert.Equal(10, body.MyTeamMarginChange);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Compare_MissingId_Returns400WithoutCallingTheService(bool hasFirst, bool hasSecond)
    {
        var result = (await _sut.Compare(Guid.NewGuid(), hasFirst ? Guid.NewGuid() : null, hasSecond ? Guid.NewGuid() : null)).Result;

        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.Equal(!hasFirst, problem.Errors.ContainsKey("first"));
        Assert.Equal(!hasSecond, problem.Errors.ContainsKey("second"));
        Assert.Equal(0, _service.CompareCalls);
    }

    [Fact]
    public async Task Compare_SameCheckpoint_Returns400()
    {
        _service.Comparison = new CheckpointComparisonResult(CheckpointComparisonStatus.SameCheckpoint);
        var id = Guid.NewGuid();

        var result = (await _sut.Compare(Guid.NewGuid(), id, id)).Result;

        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
        Assert.Contains("second", problem.Errors.Keys);
    }

    [Theory]
    [InlineData(CheckpointComparisonStatus.SessionNotFound)]
    [InlineData(CheckpointComparisonStatus.CheckpointNotFound)]
    public async Task Compare_NotFound_Returns404(CheckpointComparisonStatus status)
    {
        _service.Comparison = new CheckpointComparisonResult(status);

        Assert.IsType<NotFoundResult>((await _sut.Compare(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())).Result);
    }
}
