using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Controllers;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameObservations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Tests.Controllers;

// Staff review controllers called directly (no HTTP server) with hand-written fake
// services, pinning each outcome's status code and body.
public class StaffReviewControllerTests
{
    private static readonly Guid SessionId = Guid.NewGuid();

    private static GameCheckpoint Checkpoint(int revision = 1, CheckpointVerification? verification = null) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = SessionId,
        Source = CheckpointSource.Manual,
        CreatedUtc = DateTime.UtcNow,
        Revision = revision,
        Verification = verification,
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(6) },
            HomeScore = 50,
            AwayScore = 40
        }
    };

    private static ControllerContext Context() => new() { HttpContext = new DefaultHttpContext() };

    // ---- Verification

    private sealed class FakeCheckpointService : IGameCheckpointService
    {
        public CheckpointVerifyResult Next { get; set; } = new(CheckpointVerifyStatus.SessionNotFound);
        public int? LastRevision { get; private set; }

        public Task<CheckpointVerifyResult> VerifyAsync(Guid gameSessionId, Guid checkpointId, int revision)
        {
            LastRevision = revision;
            return Task.FromResult(Next);
        }

        public Task<IReadOnlyList<GameCheckpoint>?> ListAsync(Guid gameSessionId) => throw new NotSupportedException();
        public Task<GameCheckpoint?> GetAsync(Guid gameSessionId, Guid checkpointId) => throw new NotSupportedException();
        public Task<CheckpointSaveResult> SaveAsync(Guid gameSessionId, CheckpointEntry entry, CheckpointSource source) => throw new NotSupportedException();
        public Task<CheckpointSaveResult> CorrectAsync(Guid gameSessionId, Guid checkpointId, int revision, CheckpointEntry entry) => throw new NotSupportedException();
    }

    private readonly FakeCheckpointService _checkpoints = new();

    private CheckpointVerificationController VerificationController() =>
        new(_checkpoints, new CheckpointVerificationRequestValidator()) { ControllerContext = Context() };

    [Theory]
    [InlineData(CheckpointVerifyStatus.Verified)]
    [InlineData(CheckpointVerifyStatus.AlreadyVerified)]
    public async Task Verify_Success_Returns200WithVerifiedCheckpoint(CheckpointVerifyStatus status)
    {
        var verifiedUtc = new DateTime(2026, 12, 2, 19, 0, 0, DateTimeKind.Utc);
        var checkpoint = Checkpoint(2, new CheckpointVerification { Revision = 2, VerifiedUtc = verifiedUtc });
        _checkpoints.Next = new CheckpointVerifyResult(status, checkpoint);

        var result = await VerificationController().Verify(SessionId, checkpoint.Id, new CheckpointVerificationRequest { Revision = 2 });

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<GameCheckpointResponse>(ok.Value);
        Assert.Equal(2, body.Revision);
        Assert.Equal("Verified", body.Verification.Status);
        Assert.Equal(2, body.Verification.VerifiedRevision);
        Assert.Equal(verifiedUtc, body.Verification.VerifiedUtc);
        Assert.Equal(2, _checkpoints.LastRevision);
    }

    [Fact]
    public async Task Verify_RevisionChanged_Returns409WithCurrentCheckpoint()
    {
        var current = Checkpoint(revision: 3);
        _checkpoints.Next = new CheckpointVerifyResult(CheckpointVerifyStatus.RevisionChanged, current);

        var result = await VerificationController().Verify(SessionId, current.Id, new CheckpointVerificationRequest { Revision = 2 });

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Contains("Nothing was verified", problem.Detail);
        var body = Assert.IsType<GameCheckpointResponse>(problem.Extensions["currentCheckpoint"]);
        Assert.Equal(3, body.Revision);
        Assert.Equal("NotVerified", body.Verification.Status);
    }

    [Theory]
    [InlineData(CheckpointVerifyStatus.SessionNotFound)]
    [InlineData(CheckpointVerifyStatus.CheckpointNotFound)]
    public async Task Verify_NotFound_Returns404(CheckpointVerifyStatus status)
    {
        _checkpoints.Next = new CheckpointVerifyResult(status);

        var result = await VerificationController().Verify(SessionId, Guid.NewGuid(), new CheckpointVerificationRequest { Revision = 1 });

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Verify_MissingOrInvalidRevision_Returns400_WithoutCallingTheService(int? revision)
    {
        var result = await VerificationController().Verify(SessionId, Guid.NewGuid(), new CheckpointVerificationRequest { Revision = revision });

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.IsType<ValidationProblemDetails>(bad.Value);
        Assert.Null(_checkpoints.LastRevision);
    }

    // ---- Observations

    // Mirrors GameObservationService's operation-id contract in memory.
    private sealed class FakeObservationService : IGameObservationService
    {
        public List<GameObservation>? Stored { get; set; } = new();
        public int AddCalls { get; private set; }

        public Task<IReadOnlyList<GameObservation>?> ListAsync(Guid gameSessionId) =>
            Task.FromResult<IReadOnlyList<GameObservation>?>(Stored);

        public Task<ObservationAddResult> AddAsync(Guid gameSessionId, Guid operationId, string authorName, string text)
        {
            AddCalls++;
            if (Stored == null) return Task.FromResult(new ObservationAddResult(ObservationAddStatus.SessionNotFound));

            var existing = Stored.SingleOrDefault(o => o.OperationId == operationId);
            if (existing != null)
            {
                return Task.FromResult(existing.HasSameContentAs(authorName, text)
                    ? new ObservationAddResult(ObservationAddStatus.AlreadyAdded, existing)
                    : new ObservationAddResult(ObservationAddStatus.OperationIdReused, existing));
            }

            var observation = new GameObservation
            {
                Id = Guid.NewGuid(),
                GameSessionId = gameSessionId,
                OperationId = operationId,
                AuthorName = authorName.Trim(),
                Text = text.Trim(),
                CreatedUtc = DateTime.UtcNow
            };
            Stored.Add(observation);
            return Task.FromResult(new ObservationAddResult(ObservationAddStatus.Added, observation));
        }
    }

    private readonly FakeObservationService _observations = new();

    private GameObservationsController ObservationsController() =>
        new(_observations, new GameObservationRequestValidator()) { ControllerContext = Context() };

    private static GameObservationRequest Observation(string? author, string? text, Guid? operationId = null) =>
        new() { OperationId = operationId ?? Guid.NewGuid(), AuthorName = author, Text = text };

    [Fact]
    public async Task AddObservation_Returns201_WithUnverifiedAuthor_AndTheOperationId()
    {
        var operationId = Guid.NewGuid();

        var result = await ObservationsController().Add(SessionId, Observation("Maria", "Their zone stopped us.", operationId));

        var created = Assert.IsType<CreatedResult>(result.Result);
        var body = Assert.IsType<GameObservationResponse>(created.Value);
        Assert.Equal("Maria", body.AuthorName);
        Assert.False(body.AuthorVerified);
        Assert.Equal("Their zone stopped us.", body.Text);
        Assert.Equal(SessionId, body.GameSessionId);
        Assert.Equal(operationId, body.OperationId);
    }

    [Fact]
    public async Task AddObservation_Retry_Returns200_WithTheOriginal()
    {
        var operationId = Guid.NewGuid();
        var first = (CreatedResult)(await ObservationsController().Add(SessionId, Observation("Maria", "Box out.", operationId))).Result!;

        var retry = await ObservationsController().Add(SessionId, Observation("Maria", "Box out.", operationId));

        var ok = Assert.IsType<OkObjectResult>(retry.Result);
        Assert.Equal(((GameObservationResponse)first.Value!).Id, Assert.IsType<GameObservationResponse>(ok.Value).Id);
        Assert.Single(_observations.Stored!);
    }

    [Fact]
    public async Task AddObservation_OperationIdReusedForOtherContent_Returns409_WithExistingObservation()
    {
        var operationId = Guid.NewGuid();
        await ObservationsController().Add(SessionId, Observation("Maria", "Box out.", operationId));

        var result = await ObservationsController().Add(SessionId, Observation("Maria", "Something else.", operationId));

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Contains("Nothing was saved", problem.Detail);
        Assert.Equal("Box out.", Assert.IsType<GameObservationResponse>(problem.Extensions["existingObservation"]).Text);
        Assert.Single(_observations.Stored!);
    }

    [Fact]
    public async Task AddObservation_UnknownGame_Returns404()
    {
        _observations.Stored = null;

        var result = await ObservationsController().Add(SessionId, Observation("Maria", "x"));

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AddObservation_Invalid_Returns400_WithoutStoring()
    {
        var result = await ObservationsController().Add(SessionId, new GameObservationRequest { AuthorName = " ", Text = "" });

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        var problem = Assert.IsType<ValidationProblemDetails>(bad.Value);
        Assert.Contains("OperationId", problem.Errors.Keys);
        Assert.Contains("AuthorName", problem.Errors.Keys);
        Assert.Contains("Text", problem.Errors.Keys);
        Assert.Equal(0, _observations.AddCalls);
    }

    [Fact]
    public async Task ListObservations_ReturnsAllInOrder_OrNotFound()
    {
        await ObservationsController().Add(SessionId, Observation("Maria", "First view"));
        await ObservationsController().Add(SessionId, Observation("Jon", "A different view"));

        var ok = Assert.IsType<OkObjectResult>((await ObservationsController().List(SessionId)).Result);
        var list = Assert.IsType<List<GameObservationResponse>>(ok.Value);
        Assert.Equal(new[] { "Maria", "Jon" }, list.Select(o => o.AuthorName));
        Assert.All(list, o => Assert.False(o.AuthorVerified));

        _observations.Stored = null;
        Assert.IsType<NotFoundResult>((await ObservationsController().List(SessionId)).Result);
    }
}
