using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Controllers;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.GameSummaries;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Tests.Controllers;

// GameSummariesController called directly (no HTTP server) with a hand-written fake
// service, pinning each outcome's status code and body, plus the request validator and
// the state mapping (current verification against the revision the summary used).
public class GameSummariesControllerTests
{
    private static readonly Guid SessionId = Guid.NewGuid();

    private static readonly GameSession Session = new()
    {
        Id = SessionId,
        CreatedUtc = DateTime.UtcNow,
        UpdatedUtc = DateTime.UtcNow,
        Details = new GameSessionDetails
        {
            HomeTeamName = "Harbor Hawks",
            AwayTeamName = "Riverside Lions",
            MyTeam = TeamSide.Away,
            GameDate = new DateOnly(2026, 11, 28),
            GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
        }
    };

    private static GameCheckpoint Checkpoint(int period, int clockSeconds, int home, int away) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = SessionId,
        Source = CheckpointSource.Manual,
        CreatedUtc = DateTime.UtcNow,
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.FromSeconds(clockSeconds) },
            HomeScore = home,
            AwayScore = away
        }
    };

    private static readonly GameCheckpoint Q2End = Checkpoint(2, 0, 30, 35).Verified(DateTime.UtcNow);
    private static readonly GameCheckpoint Q3At5 = Checkpoint(3, 300, 43, 38);
    private static readonly GameCheckpoint Q4At112 = Checkpoint(4, 72, 61, 64);

    private static GameSummary Summary(int version = 1)
    {
        var checkpoints = new[] { Q2End, Q3At5, Q4At112 };
        var evidence = GameSummaryEvidence.For(Session.Details, checkpoints);
        return new GameSummary
        {
            Id = Guid.NewGuid(),
            GameSessionId = SessionId,
            Version = version,
            Generator = GameSummaryWriter.Generator,
            Evidence = evidence,
            EvidenceFingerprint = evidence.Fingerprint(),
            Document = GameSummaryWriter.Write(evidence),
            VerificationAtSave = checkpoints.Select(GameSummaryVerificationAtSave.Of).ToList(),
            ChangeNote = version == 1 ? null : new GameSummaryChangeNote
            {
                FromVersion = version - 1,
                TextChanged = false,
                Lines = [new("corrected-x", "Q3 5:00 corrected (revision 1 → 2): the score and moment are unchanged; its box score or other recorded details changed.")]
            },
            CreatedUtc = DateTime.UtcNow,
            SavedUtc = DateTime.UtcNow,
            LastOperationId = Guid.NewGuid()
        };
    }

    private sealed class FakeService : IGameSummaryService
    {
        public GameSummaryState? State { get; set; }
        public GameSummarySaveResult SaveResult { get; set; } = new(GameSummarySaveStatus.SessionNotFound);
        public (Guid Game, Guid Operation, int? Expected)? LastSave { get; private set; }

        public Task<GameSummaryState?> GetAsync(Guid gameSessionId) => Task.FromResult(State);

        public Task<GameSummarySaveResult> SaveAsync(Guid gameSessionId, Guid operationId, int? expectedVersion)
        {
            LastSave = (gameSessionId, operationId, expectedVersion);
            return Task.FromResult(SaveResult);
        }
    }

    private static GameSummariesController Controller(FakeService service) => new(service, new GameSummarySaveRequestValidator());

    [Fact]
    public async Task Get_UnknownGame_Is404()
    {
        var result = await Controller(new FakeService()).Get(SessionId);
        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task Get_MapsTheSavedTextAndTheCurrentVerificationAgainstTheRevisionUsed()
    {
        var saved = Summary();
        // Now: Q3 5:00 corrected and its new revision verified; Q4 1:12 verified as used.
        var current = new[] { Q2End, Q3At5.Corrected(Q3At5.Entry with { HomeScore = 41 }, DateTime.UtcNow).Verified(DateTime.UtcNow), Q4At112.Verified(DateTime.UtcNow) };
        var service = new FakeService
        {
            State = new GameSummaryState(Session, 3, saved, GameSummaryStatus.DataChanged,
                [new("corrected-q3", "Q3 5:00 corrected (revision 1 → 2): Harbor Hawks 43 → 41.")],
                GameSummaryVerification.Current(saved.Evidence, current))
        };

        var ok = Assert.IsType<OkObjectResult>((await Controller(service).Get(SessionId)).Result);
        var body = Assert.IsType<GameSummaryStateResponse>(ok.Value);

        Assert.Equal(("DataChanged", true, 3), (body.Status, body.CanCreate, body.CheckpointCount));
        Assert.Equal("Riverside Lions", body.Game.AwayTeamName);
        Assert.Equal("Q3 5:00 corrected (revision 1 → 2): Harbor Hawks 43 → 41.", Assert.Single(body.ChangesSinceSaved).Text);
        Assert.Equal("Latest recorded score: Harbor Hawks 61, Riverside Lions 64 at Q4 1:12 (game time 38:48 of 40:00).",
            body.Saved!.Sections.Single(s => s.Key == "coverage").Lines.Single(l => l.Key == "latest").Text);
        Assert.Equal(["End of Q2", "Q3 5:00", "Q4 1:12"], body.Saved.Checkpoints.Select(c => c.Label));
        Assert.Equal(["Verified", "NotVerified", "NotVerified"], body.Saved.Checkpoints.Select(c => c.VerificationAtSave));

        var v = body.Verification!;
        Assert.Equal((3, 2, 0, 1, 0, true), (v.Checkpoints, v.Verified, v.NotVerified, v.ChangedSinceSummary, v.NoLongerRecorded, v.LatestVerified));
        Assert.Equal(["Verified", "ChangedSinceSummary", "Verified"], v.Items.Select(i => i.State));
        Assert.Equal((1, 2), (v.Items[1].Revision, v.Items[1].CurrentRevision!.Value));
        Assert.True(v.Items[2].IsLatest);
    }

    [Fact]
    public async Task Get_WithoutASummary_HasNoVerification()
    {
        var service = new FakeService { State = new GameSummaryState(Session, 0, null, GameSummaryStatus.None, [], []) };
        var body = Assert.IsType<GameSummaryStateResponse>(Assert.IsType<OkObjectResult>((await Controller(service).Get(SessionId)).Result).Value);

        Assert.Equal(("None", false), (body.Status, body.CanCreate));
        Assert.Null(body.Saved);
        Assert.Null(body.Verification);
    }

    [Fact]
    public async Task Save_Created_Is201_WithTheSummary()
    {
        var service = new FakeService { SaveResult = new(GameSummarySaveStatus.Created, Summary()) };
        var operation = Guid.NewGuid();

        var result = await Controller(service).Save(SessionId, new GameSummarySaveRequest { OperationId = operation });

        var created = Assert.IsType<CreatedResult>(result.Result);
        Assert.Equal($"/api/game-sessions/{SessionId}/summary", created.Location);
        var body = Assert.IsType<GameSummarySaveResponse>(created.Value);
        Assert.Equal(("Created", 1), (body.Outcome, body.Summary.Version));
        Assert.Equal((SessionId, operation, (int?)null), service.LastSave);
    }

    [Theory]
    [InlineData(GameSummarySaveStatus.Updated, "Updated")]
    [InlineData(GameSummarySaveStatus.AlreadySaved, "AlreadySaved")]
    [InlineData(GameSummarySaveStatus.Unchanged, "Unchanged")]
    public async Task Save_OtherSuccesses_Are200(GameSummarySaveStatus status, string outcome)
    {
        var service = new FakeService { SaveResult = new(status, Summary(2)) };

        var result = await Controller(service).Save(SessionId, new GameSummarySaveRequest { OperationId = Guid.NewGuid(), ExpectedVersion = 2 });

        var body = Assert.IsType<GameSummarySaveResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(outcome, body.Outcome);
        Assert.False(body.Summary.ChangeNote!.TextChanged);
    }

    [Theory]
    [InlineData(GameSummarySaveStatus.SummaryConflict, "SummaryConflict")]
    [InlineData(GameSummarySaveStatus.NoCheckpoints, "NoCheckpoints")]
    [InlineData(GameSummarySaveStatus.EvidenceKeptChanging, "EvidenceKeptChanging")]
    public async Task Save_Conflicts_Are409_WithAReason(GameSummarySaveStatus status, string reason)
    {
        var current = status == GameSummarySaveStatus.SummaryConflict ? Summary(3) : null;
        var service = new FakeService { SaveResult = new(status, current) };

        var result = await Controller(service).Save(SessionId, new GameSummarySaveRequest { OperationId = Guid.NewGuid(), ExpectedVersion = 2 });

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Equal(reason, problem.Extensions["reason"]);
        if (current is null)
            Assert.Null(problem.Extensions["currentSummary"]);
        else
            Assert.Equal(3, Assert.IsType<GameSummaryResponse>(problem.Extensions["currentSummary"]).Version);
    }

    [Fact]
    public async Task Save_UnknownGame_Is404()
    {
        var result = await Controller(new FakeService()).Save(SessionId, new GameSummarySaveRequest { OperationId = Guid.NewGuid() });
        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task Save_InvalidRequest_Is400_AndCallsNothing()
    {
        var service = new FakeService();
        var result = await Controller(service).Save(SessionId, new GameSummarySaveRequest { OperationId = Guid.Empty, ExpectedVersion = 0 });

        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Contains("OperationId", problem.Errors.Keys);
        Assert.Contains("ExpectedVersion", problem.Errors.Keys);
        Assert.Null(service.LastSave);
    }

    [Fact]
    public void Validator_AcceptsACreateAndARefresh_AndRejectsAMissingOperationId()
    {
        var validator = new GameSummarySaveRequestValidator();
        Assert.True(validator.Validate(new GameSummarySaveRequest { OperationId = Guid.NewGuid() }).IsValid);
        Assert.True(validator.Validate(new GameSummarySaveRequest { OperationId = Guid.NewGuid(), ExpectedVersion = 4 }).IsValid);
        Assert.False(validator.Validate(new GameSummarySaveRequest()).IsValid);
    }
}
