using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Controllers;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Tests.Controllers;

// Calls the controller actions directly (no HTTP server) with a hand-written fake
// service, to pin how each save/correct outcome maps to a status code and body.
public class GameCheckpointsControllerTests
{
    private static readonly Guid SessionId = Guid.NewGuid();

    private sealed class FakeCheckpointService : IGameCheckpointService
    {
        public CheckpointSaveResult Next { get; set; } = new(CheckpointSaveStatus.Created);
        public IReadOnlyList<GameCheckpoint>? List { get; set; } = Array.Empty<GameCheckpoint>();
        public CheckpointSource? LastSource { get; private set; }
        public int Calls { get; private set; }

        public Task<IReadOnlyList<GameCheckpoint>?> ListAsync(Guid gameSessionId) => Task.FromResult(List);

        public Task<GameCheckpoint?> GetAsync(Guid gameSessionId, Guid checkpointId) =>
            Task.FromResult(List?.FirstOrDefault(c => c.Id == checkpointId));

        public Task<CheckpointSaveResult> SaveAsync(Guid gameSessionId, CheckpointEntry entry, CheckpointSource source)
        {
            Calls++;
            LastSource = source;
            return Task.FromResult(Next);
        }

        public Task<CheckpointSaveResult> CorrectAsync(Guid gameSessionId, Guid checkpointId, CheckpointEntry entry)
        {
            Calls++;
            return Task.FromResult(Next);
        }
    }

    private readonly FakeCheckpointService _service = new();
    private readonly GameCheckpointsController _sut;

    public GameCheckpointsControllerTests()
    {
        var entryValidator = new GameCheckpointRequestValidator(new GameTimingDtoValidator(), new CheckpointTeamStatsDtoValidator());
        _sut = new GameCheckpointsController(_service, new CreateGameCheckpointRequestValidator(entryValidator), entryValidator)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
    }

    private static CreateGameCheckpointRequest Request(string? source = null) => new()
    {
        Timing = new GameTimingDto { CurrentPeriod = 3, ClockRemainingSeconds = 240 },
        HomeScore = 44,
        AwayScore = 44,
        Source = source
    };

    private static GameCheckpoint Checkpoint(int home = 44) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = SessionId,
        Source = CheckpointSource.Manual,
        CreatedUtc = DateTime.UtcNow,
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(4) },
            HomeScore = home,
            AwayScore = 44
        }
    };

    [Fact]
    public async Task Save_Created_Returns201WithLocation()
    {
        var checkpoint = Checkpoint();
        _service.Next = new CheckpointSaveResult(CheckpointSaveStatus.Created, checkpoint);

        var result = (await _sut.Save(SessionId, Request())).Result;

        var created = Assert.IsType<CreatedAtActionResult>(result);
        Assert.Equal(nameof(GameCheckpointsController.GetById), created.ActionName);
        Assert.Equal(checkpoint.Id, Assert.IsType<GameCheckpointResponse>(created.Value).Id);
    }

    [Fact]
    public async Task Save_AlreadySaved_Returns200WithTheExistingCheckpoint()
    {
        var existing = Checkpoint();
        _service.Next = new CheckpointSaveResult(CheckpointSaveStatus.AlreadySaved, existing);

        var result = (await _sut.Save(SessionId, Request())).Result;

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(existing.Id, Assert.IsType<GameCheckpointResponse>(ok.Value).Id);
    }

    [Fact]
    public async Task Save_MomentOccupied_Returns409WithTheCheckpointToEdit()
    {
        var existing = Checkpoint(home: 46);
        _service.Next = new CheckpointSaveResult(CheckpointSaveStatus.MomentOccupied, existing);

        var result = (await _sut.Save(SessionId, Request())).Result;

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Contains("3 at 4:00", problem.Detail);
        var body = Assert.IsType<GameCheckpointResponse>(problem.Extensions["existingCheckpoint"]);
        Assert.Equal(existing.Id, body.Id);
        Assert.Equal(46, body.HomeScore);
    }

    [Fact]
    public async Task Save_PeriodEndCaptureDisabled_Returns409()
    {
        _service.Next = new CheckpointSaveResult(CheckpointSaveStatus.PeriodEndCaptureDisabled);
        var request = Request("PeriodEnd");
        request.Timing!.ClockRemainingSeconds = 0;

        var result = (await _sut.Save(SessionId, request)).Result;

        var problem = Assert.IsType<ProblemDetails>(Assert.IsType<ConflictObjectResult>(result).Value);
        Assert.Contains("turned off", problem.Title);
        Assert.Equal(CheckpointSource.PeriodEnd, _service.LastSource);
    }

    [Fact]
    public async Task Save_InvalidTiming_Returns400KeyedOnTiming()
    {
        _service.Next = new CheckpointSaveResult(CheckpointSaveStatus.InvalidTiming, Error: "Clock remaining (11:00) cannot exceed ...");

        var result = (await _sut.Save(SessionId, Request())).Result;

        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
        Assert.Contains("Timing", problem.Errors.Keys);
    }

    [Fact]
    public async Task Save_InvalidRequest_Returns400WithoutCallingTheService()
    {
        var request = Request();
        request.HomeScore = null;

        var result = (await _sut.Save(SessionId, request)).Result;

        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.Contains("HomeScore", problem.Errors.Keys);
        Assert.Equal(0, _service.Calls);
    }

    [Fact]
    public async Task Save_SessionNotFound_Returns404()
    {
        _service.Next = new CheckpointSaveResult(CheckpointSaveStatus.SessionNotFound);

        Assert.IsType<NotFoundResult>((await _sut.Save(SessionId, Request())).Result);
    }

    [Fact]
    public async Task Save_FormatChanged_Returns409()
    {
        _service.Next = new CheckpointSaveResult(CheckpointSaveStatus.FormatChanged);

        Assert.IsType<ConflictObjectResult>((await _sut.Save(SessionId, Request())).Result);
    }

    [Theory]
    [InlineData(CheckpointSaveStatus.Corrected)]
    [InlineData(CheckpointSaveStatus.Unchanged)]
    public async Task Correct_Success_Returns200(CheckpointSaveStatus status)
    {
        var checkpoint = Checkpoint();
        _service.Next = new CheckpointSaveResult(status, checkpoint);

        var result = (await _sut.Correct(SessionId, checkpoint.Id, Request())).Result;

        Assert.Equal(checkpoint.Id, Assert.IsType<GameCheckpointResponse>(Assert.IsType<OkObjectResult>(result).Value).Id);
    }

    [Fact]
    public async Task Correct_CheckpointNotFound_Returns404()
    {
        _service.Next = new CheckpointSaveResult(CheckpointSaveStatus.CheckpointNotFound);

        Assert.IsType<NotFoundResult>((await _sut.Correct(SessionId, Guid.NewGuid(), Request())).Result);
    }

    [Fact]
    public async Task List_UnknownSession_Returns404()
    {
        _service.List = null;

        Assert.IsType<NotFoundResult>((await _sut.List(SessionId)).Result);
    }
}
