using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Controllers;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameObservations;
using CoachHoopsAI.Domain.GameReview;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.StretchReviews;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Tests.Controllers;

// StretchReviewsController called directly (no HTTP server) with a hand-written fake
// service, pinning each outcome's status code and body, plus the request validator and
// the evidence mapping.
public class StretchReviewsControllerTests
{
    private static readonly Guid SessionId = Guid.NewGuid();

    private static readonly GameSessionDetails Details = new()
    {
        HomeTeamName = "Falcons",
        AwayTeamName = "Hawks",
        MyTeam = TeamSide.Away,
        GameDate = new DateOnly(2026, 11, 20),
        GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
    };

    private static GameCheckpoint Checkpoint(int minutes, int home, int away) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = SessionId,
        Source = CheckpointSource.Manual,
        CreatedUtc = DateTime.UtcNow,
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(minutes) },
            HomeScore = home,
            AwayScore = away
        }
    };

    // The M4C acceptance case: My team = Away; Q3 6:00 50-40, Q3 4:00 52-52.
    private static readonly GameCheckpoint Q3At6 = Checkpoint(6, 50, 40);
    private static readonly GameCheckpoint Q3At4 = Checkpoint(4, 52, 52);

    private static readonly GameObservation Note = new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = SessionId,
        OperationId = Guid.NewGuid(),
        AuthorName = "Maria (head coach)",
        Text = "Their press rattled our guards.",
        CreatedUtc = new DateTime(2026, 11, 20, 20, 0, 0, DateTimeKind.Utc)
    };

    private static StretchCurrentEvidence Current()
    {
        var evidence = StretchEvidence.Create(Details, GameReviewCalculator.Compare(Details, Q3At4, Q3At6), [Note]);
        return new StretchCurrentEvidence(evidence, evidence.Fingerprint(), []);
    }

    private static StretchReviewDraft Draft(int version = 1)
    {
        var current = Current();
        return new StretchReviewDraft
        {
            Id = Guid.NewGuid(),
            GameSessionId = SessionId,
            Pair = StretchPair.Of(Q3At6.Id, Q3At4.Id),
            Version = version,
            Answers = new StretchAnswers { Choices = ["turnovers"], NotSure = true },
            Evidence = current.Evidence!,
            EvidenceFingerprint = current.Fingerprint!,
            CreatedUtc = new DateTime(2026, 12, 2, 20, 0, 0, DateTimeKind.Utc),
            SavedUtc = new DateTime(2026, 12, 2, 20, 5, 0, DateTimeKind.Utc),
            LastOperationId = Guid.NewGuid()
        };
    }

    private sealed class FakeService : IStretchReviewService
    {
        public StretchReviewPairResult NextPair { get; set; } = new(StretchReviewPairStatus.SessionNotFound);
        public StretchReviewSaveResult NextSave { get; set; } = new(StretchReviewSaveStatus.SessionNotFound);
        public IReadOnlyList<StretchReviewListItem>? NextList { get; set; }
        public StretchReviewSave? LastSave { get; private set; }
        public int Calls { get; private set; }

        public Task<IReadOnlyList<StretchReviewListItem>?> ListAsync(Guid gameSessionId) { Calls++; return Task.FromResult(NextList); }
        public Task<StretchReviewPairResult> GetPairAsync(Guid gameSessionId, Guid first, Guid second) { Calls++; return Task.FromResult(NextPair); }

        public Task<StretchReviewSaveResult> SaveAsync(Guid gameSessionId, Guid first, Guid second, StretchReviewSave save)
        {
            Calls++;
            LastSave = save;
            return Task.FromResult(NextSave);
        }
    }

    private readonly FakeService _service = new();

    private StretchReviewsController Controller() =>
        new(_service, new StretchReviewSaveRequestValidator()) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };

    private static StretchReviewSaveRequest Request(int? expectedVersion = null) => new()
    {
        OperationId = Guid.NewGuid(),
        ExpectedVersion = expectedVersion,
        ReviewedEvidenceFingerprint = new string('a', 64),
        Answers = new StretchAnswersDto { Choices = ["turnovers", "slow-back"], SlowBackWhen = "after-shots", Other = " press " }
    };

    // ---- GET pair

    [Fact]
    public async Task GetPair_Found_ReturnsSavedDraftCurrentEvidenceAndStatus()
    {
        var saved = Draft();
        _service.NextPair = new StretchReviewPairResult(StretchReviewPairStatus.Found, saved, Current());

        var result = await Controller().GetPair(SessionId, Q3At4.Id, Q3At6.Id);

        var body = Assert.IsType<StretchReviewPairResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(saved.Pair.FirstCheckpointId, body.FirstCheckpointId);
        Assert.Equal("Current", body.SavedEvidenceStatus);
        Assert.Equal(1, body.Saved!.Version);
        Assert.Equal(body.Saved.Evidence.Fingerprint, body.Current!.Fingerprint);
        Assert.Empty(body.MissingCheckpointIds);
    }

    [Fact]
    public async Task GetPair_WithoutDraft_HasNoSavedStatus()
    {
        _service.NextPair = new StretchReviewPairResult(StretchReviewPairStatus.Found, null, Current());

        var result = await Controller().GetPair(SessionId, Q3At4.Id, Q3At6.Id);

        var body = Assert.IsType<StretchReviewPairResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Null(body.Saved);
        Assert.Null(body.SavedEvidenceStatus);
        Assert.NotNull(body.Current);
    }

    [Fact]
    public async Task GetPair_MissingCheckpoint_KeepsTheSavedDraft_AndNamesTheMissingId()
    {
        var missing = new StretchCurrentEvidence(null, null, [Q3At4.Id]);
        _service.NextPair = new StretchReviewPairResult(StretchReviewPairStatus.Found, Draft(), missing);

        var result = await Controller().GetPair(SessionId, Q3At4.Id, Q3At6.Id);

        var body = Assert.IsType<StretchReviewPairResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal("CheckpointMissing", body.SavedEvidenceStatus);
        Assert.Null(body.Current);
        Assert.Equal([Q3At4.Id], body.MissingCheckpointIds);
        Assert.Equal(52, body.Saved!.Evidence.To.HomeScore);
    }

    [Theory]
    [InlineData(StretchReviewPairStatus.SessionNotFound)]
    [InlineData(StretchReviewPairStatus.CheckpointNotFound)]
    public async Task GetPair_NotFound_Returns404(StretchReviewPairStatus status)
    {
        _service.NextPair = new StretchReviewPairResult(status);
        Assert.IsType<NotFoundResult>((await Controller().GetPair(SessionId, Q3At4.Id, Q3At6.Id)).Result);
    }

    [Fact]
    public async Task GetPair_InvalidIds_Return400_WithoutCallingTheService()
    {
        Assert.IsType<BadRequestObjectResult>((await Controller().GetPair(SessionId, null, Q3At6.Id)).Result);
        Assert.IsType<BadRequestObjectResult>((await Controller().GetPair(SessionId, Q3At4.Id, Guid.Empty)).Result);
        Assert.Equal(0, _service.Calls);

        _service.NextPair = new StretchReviewPairResult(StretchReviewPairStatus.SameCheckpoint);
        Assert.IsType<BadRequestObjectResult>((await Controller().GetPair(SessionId, Q3At4.Id, Q3At4.Id)).Result);
    }

    // ---- GET list

    [Fact]
    public async Task List_ReturnsDraftsWithStatus_Or404()
    {
        _service.NextList = [new StretchReviewListItem(Draft(2), StretchEvidenceStatus.Changed)];

        var ok = Assert.IsType<OkObjectResult>((await Controller().List(SessionId)).Result);
        var item = Assert.Single(Assert.IsType<List<StretchReviewListItemResponse>>(ok.Value));
        Assert.Equal("Changed", item.EvidenceStatus);
        Assert.Equal(2, item.Draft.Version);

        _service.NextList = null;
        Assert.IsType<NotFoundResult>((await Controller().List(SessionId)).Result);
    }

    // ---- PUT pair

    [Fact]
    public async Task Save_Created_Returns201_AndPassesTheRequestThrough()
    {
        var draft = Draft();
        _service.NextSave = new StretchReviewSaveResult(StretchReviewSaveStatus.Created, draft);
        var request = Request();

        var result = await Controller().Save(SessionId, Q3At4.Id, Q3At6.Id, request);

        var created = Assert.IsType<CreatedResult>(result.Result);
        Assert.Contains($"first={draft.Pair.FirstCheckpointId}", created.Location);
        Assert.Equal(1, Assert.IsType<StretchReviewDraftResponse>(created.Value).Version);
        Assert.Equal(request.OperationId, _service.LastSave!.OperationId);
        Assert.Null(_service.LastSave.ExpectedVersion);
        Assert.Equal(request.ReviewedEvidenceFingerprint, _service.LastSave.ReviewedEvidenceFingerprint);
        Assert.Equal(["turnovers", "slow-back"], _service.LastSave.Answers.Choices);
    }

    [Theory]
    [InlineData(StretchReviewSaveStatus.Updated)]
    [InlineData(StretchReviewSaveStatus.AlreadySaved)]
    public async Task Save_UpdatedOrRetry_Returns200(StretchReviewSaveStatus status)
    {
        _service.NextSave = new StretchReviewSaveResult(status, Draft(3));

        var result = await Controller().Save(SessionId, Q3At4.Id, Q3At6.Id, Request(2));

        Assert.Equal(3, Assert.IsType<StretchReviewDraftResponse>(Assert.IsType<OkObjectResult>(result.Result).Value).Version);
    }

    [Theory]
    [InlineData(StretchReviewSaveStatus.DraftConflict, "DraftConflict")]
    [InlineData(StretchReviewSaveStatus.OperationIdReused, "OperationIdReused")]
    public async Task Save_DraftConflicts_Return409WithTheCurrentDraft(StretchReviewSaveStatus status, string reason)
    {
        _service.NextSave = new StretchReviewSaveResult(status, Draft(4));

        var problem = await ConflictAsync();

        Assert.Equal(reason, problem.Extensions["reason"]);
        Assert.Equal(4, Assert.IsType<StretchReviewDraftResponse>(problem.Extensions["currentDraft"]).Version);
        Assert.Contains("Nothing was saved", problem.Detail);
    }

    [Fact]
    public async Task Save_EvidenceChanged_Returns409WithTheCurrentEvidence()
    {
        _service.NextSave = new StretchReviewSaveResult(StretchReviewSaveStatus.EvidenceChanged, null, Current());

        var problem = await ConflictAsync();

        Assert.Equal("EvidenceChanged", problem.Extensions["reason"]);
        var evidence = Assert.IsType<StretchEvidenceResponse>(problem.Extensions["currentEvidence"]);
        Assert.Equal(Current().Fingerprint, evidence.Fingerprint);
        Assert.Null(problem.Extensions["currentDraft"]);
    }

    [Fact]
    public async Task Save_CheckpointMissing_Returns409WithTheMissingIds()
    {
        _service.NextSave = new StretchReviewSaveResult(StretchReviewSaveStatus.CheckpointMissing, Draft(), new StretchCurrentEvidence(null, null, [Q3At6.Id]));

        var problem = await ConflictAsync();

        Assert.Equal("CheckpointMissing", problem.Extensions["reason"]);
        Assert.Equal([Q3At6.Id], Assert.IsType<List<Guid>>(problem.Extensions["missingCheckpointIds"]));
        Assert.Null(problem.Extensions["currentEvidence"]);
    }

    [Fact]
    public async Task Save_SessionNotFound_Returns404_AndSameCheckpoint400()
    {
        _service.NextSave = new StretchReviewSaveResult(StretchReviewSaveStatus.SessionNotFound);
        Assert.IsType<NotFoundResult>((await Controller().Save(SessionId, Q3At4.Id, Q3At6.Id, Request())).Result);

        _service.NextSave = new StretchReviewSaveResult(StretchReviewSaveStatus.SameCheckpoint);
        Assert.IsType<BadRequestObjectResult>((await Controller().Save(SessionId, Q3At4.Id, Q3At4.Id, Request())).Result);
    }

    [Fact]
    public async Task Save_InvalidRequest_Returns400_WithoutCallingTheService()
    {
        var request = Request();
        request.Answers!.Choices = ["unknown"];

        var bad = Assert.IsType<BadRequestObjectResult>((await Controller().Save(SessionId, Q3At4.Id, Q3At6.Id, request)).Result);

        var errors = Assert.IsType<ValidationProblemDetails>(bad.Value).Errors;
        Assert.Contains("Unknown choice.", errors["Answers"]);
        Assert.Equal(0, _service.Calls);
    }

    private async Task<ProblemDetails> ConflictAsync()
    {
        var result = await Controller().Save(SessionId, Q3At4.Id, Q3At6.Id, Request(1));
        var problem = Assert.IsType<ProblemDetails>(Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        return problem;
    }

    // ---- Validator

    private readonly StretchReviewSaveRequestValidator _validator = new();

    [Fact]
    public void Validator_AcceptsAValidSave() => Assert.True(_validator.Validate(Request(3)).IsValid);

    [Fact]
    public void Validator_RequiresOperationIdFingerprintAndAnswers()
    {
        var result = _validator.Validate(new StretchReviewSaveRequest { OperationId = Guid.Empty });
        var props = result.Errors.Select(e => e.PropertyName).ToHashSet();
        Assert.Contains("OperationId", props);
        Assert.Contains("ReviewedEvidenceFingerprint", props);
        Assert.Contains("Answers", props);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void Validator_ExpectedVersion_IsPositiveWhenGiven(int version) =>
        Assert.Contains(_validator.Validate(Request(version)).Errors, e => e.PropertyName == "ExpectedVersion");

    [Fact]
    public void Validator_ReportsAnswerProblems()
    {
        var request = Request();
        request.Answers = new StretchAnswersDto { Skipped = true, Choices = ["turnovers"], Other = new string('x', 301) };

        var messages = _validator.Validate(request).Errors.Select(e => e.ErrorMessage).ToList();

        Assert.Contains("A skipped question has no other answers.", messages);
        Assert.Contains("\"Other\" can be at most 300 characters.", messages);
    }

    // ---- Mapping

    [Fact]
    public void EvidenceMapping_ReportsMyTeamFigures_ObservationsUnverified_AndGameOrder()
    {
        var current = Current();

        var body = current.Evidence!.ToResponse(current.Fingerprint!);

        Assert.Equal(Q3At6.Id, body.From.Id);
        Assert.Equal("Away", body.Game.MyTeam);
        Assert.Equal("Hawks", body.Game.MyTeamName);
        Assert.Equal("Falcons", body.Game.OpponentTeamName);
        Assert.Equal(12, body.MyTeamPoints);
        Assert.Equal(2, body.OpponentPoints);
        Assert.Equal(10, body.MyTeamMarginChange);
        Assert.Equal(120, body.ElapsedGameSeconds);
        Assert.Equal("NotVerified", body.From.VerificationStatus);
        var note = Assert.Single(body.Observations);
        Assert.False(note.AuthorVerified);
        Assert.Equal("Maria (head coach)", note.AuthorName);
    }
}
