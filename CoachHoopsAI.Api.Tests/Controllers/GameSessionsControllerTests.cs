using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Controllers;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSessions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Tests.Controllers;

// The M4B format lock surfaces as 409 on PUT /api/game-sessions/{id}.
public class GameSessionsControllerTests
{
    private sealed class FakeSessionService : IGameSessionService
    {
        public GameSessionUpdateResult Next { get; set; } = new(GameSessionUpdateStatus.NotFound, null);

        public Task<GameSession> CreateAsync(GameSessionDetails details) => throw new NotSupportedException();
        public Task<GameSession?> GetAsync(Guid id) => throw new NotSupportedException();
        public Task<PagedResult<GameSession>> ListAsync(int page, int pageSize) => throw new NotSupportedException();
        public Task<GameSessionUpdateResult> UpdateAsync(Guid id, GameSessionDetails details) => Task.FromResult(Next);
    }

    private readonly FakeSessionService _service = new();
    private readonly GameSessionsController _sut;

    public GameSessionsControllerTests()
    {
        _sut = new GameSessionsController(_service, new GameSessionRequestValidator(new GameFormatDtoValidator()))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
    }

    private static GameSessionRequest Request() => new()
    {
        HomeTeamName = "Falcons",
        AwayTeamName = "Hawks",
        MyTeam = "Home",
        GameDate = new DateOnly(2026, 11, 20),
        GameFormat = new GameFormatDto { RegulationPeriods = 4, RegulationPeriodMinutes = 12, OvertimePeriodMinutes = 5 }
    };

    [Fact]
    public async Task Update_FormatLocked_Returns409ProblemDetails()
    {
        var stored = new GameSession
        {
            Id = Guid.NewGuid(), CreatedUtc = DateTime.UtcNow, UpdatedUtc = DateTime.UtcNow, FormatLocked = true,
            Details = Request().ToGameSessionDetails()
        };
        _service.Next = new GameSessionUpdateResult(GameSessionUpdateStatus.FormatLocked, stored);

        var result = (await _sut.Update(stored.Id, Request())).Result;

        var problem = Assert.IsType<ProblemDetails>(Assert.IsType<ConflictObjectResult>(result).Value);
        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Contains("locked", problem.Title);
    }

    [Fact]
    public async Task Update_NotFound_Returns404()
    {
        _service.Next = new GameSessionUpdateResult(GameSessionUpdateStatus.NotFound, null);

        Assert.IsType<NotFoundResult>((await _sut.Update(Guid.NewGuid(), Request())).Result);
    }
}
