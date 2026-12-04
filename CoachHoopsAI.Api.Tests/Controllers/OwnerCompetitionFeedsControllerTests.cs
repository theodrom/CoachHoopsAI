using System.Text.Json;
using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Controllers;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Tests.Controllers;

// OwnerCompetitionFeedsController called directly with a hand-written fake service,
// pinning each outcome's status code and body. Owner access itself is covered in
// Authorization/OwnerAccessTests.
public class OwnerCompetitionFeedsControllerTests
{
    private static readonly FeedProvider Sample = new("sample-feed", "Sample feed", ProviderConnectionStatus.NoIntegration);

    private static CompetitionFeedMapping Mapping(string providerId = "sample-feed", bool enabled = false, int version = 1) => new()
    {
        Id = Guid.NewGuid(),
        Details = new CompetitionFeedMappingDetails
        {
            CompetitionName = "National League",
            Country = "Greece",
            Season = "2026-27",
            ProviderId = providerId,
            ExternalCompetitionId = "NL-123"
        },
        Enabled = enabled,
        Version = version
    };

    private static CompetitionFeedMappingRequest Request(int? expectedVersion = null) => new()
    {
        CompetitionName = "National League",
        Country = "Greece",
        Season = "2026-27",
        ProviderId = "sample-feed",
        ExternalCompetitionId = "NL-123",
        ExpectedVersion = expectedVersion
    };

    private static OwnerCompetitionFeedsController Controller(FakeService service, FakePreview? preview = null) =>
        new(service, new CompetitionFeedMappingRequestValidator(), new CompetitionFeedEnabledRequestValidator(), preview ?? new FakePreview())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

    private static (string Reason, CompetitionFeedMappingResponse? Mapping) Conflict(ActionResult? result, string key)
    {
        var obj = Assert.IsType<ConflictObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(obj.Value);
        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        return ((string)problem.Extensions["reason"]!, (CompetitionFeedMappingResponse?)problem.Extensions[key]);
    }

    [Fact]
    public void Providers_ListIdNameAndConnectionStatusOnly()
    {
        var result = Controller(new FakeService()).Providers();

        var list = Assert.IsAssignableFrom<IReadOnlyList<FeedProviderResponse>>(Assert.IsType<OkObjectResult>(result.Result).Value);
        var json = JsonSerializer.Serialize(list);
        Assert.Equal("""[{"Id":"sample-feed","DisplayName":"Sample feed","ConnectionStatus":"NoIntegration"}]""", json);
    }

    [Fact]
    public async Task List_ShowsEnabledAndTheProvidersConnectionStatus_Separately()
    {
        var service = new FakeService { Mappings = [Mapping(enabled: true), Mapping(providerId: "removed-feed")] };

        var result = await Controller(service).List();

        var list = Assert.IsAssignableFrom<IReadOnlyList<CompetitionFeedMappingResponse>>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.True(list[0].Enabled);
        Assert.Equal("NoIntegration", list[0].Provider.ConnectionStatus);
        Assert.Equal("Sample feed", list[0].Provider.DisplayName);
        Assert.False(list[1].Enabled);
        Assert.Equal("NotConfigured", list[1].Provider.ConnectionStatus);
        Assert.Equal("removed-feed", list[1].Provider.DisplayName);
    }

    [Fact]
    public async Task Create_Created_Is201_AndARetry_Is200()
    {
        var mapping = Mapping();
        var service = new FakeService { Next = new(CompetitionFeedSaveStatus.Created, mapping) };

        var created = await Controller(service).Create(Request());
        Assert.Equal(mapping.Id, Assert.IsType<CompetitionFeedMappingResponse>(Assert.IsType<CreatedAtActionResult>(created.Result).Value).Id);

        service.Next = new(CompetitionFeedSaveStatus.Unchanged, mapping);
        var retried = await Controller(service).Create(Request());
        Assert.Equal(mapping.Id, Assert.IsType<CompetitionFeedMappingResponse>(Assert.IsType<OkObjectResult>(retried.Result).Value).Id);
    }

    [Fact]
    public async Task Create_InvalidInput_Is400_WithoutCallingTheService()
    {
        var service = new FakeService();
        var request = Request();
        request.ExternalCompetitionId = "https://evil.example/feed";

        var result = await Controller(service).Create(request);

        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Contains("ExternalCompetitionId", problem.Errors.Keys);
        Assert.Equal(0, service.Calls);
    }

    [Fact]
    public async Task Create_ProviderNotConfigured_Is400_OnProviderId()
    {
        var service = new FakeService { Next = new(CompetitionFeedSaveStatus.ProviderNotConfigured, null) };

        var result = await Controller(service).Create(Request());

        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Contains("ProviderId", problem.Errors.Keys);
    }

    [Fact]
    public async Task Create_Duplicate_Is409_NamingTheExistingMapping()
    {
        var existing = Mapping();
        var service = new FakeService { Next = new(CompetitionFeedSaveStatus.DuplicateMapping, existing) };

        var (reason, mapping) = Conflict((await Controller(service).Create(Request())).Result, "existingMapping");

        Assert.Equal("DuplicateMapping", reason);
        Assert.Equal(existing.Id, mapping!.Id);
    }

    [Fact]
    public async Task Update_WithoutExpectedVersion_Is400()
    {
        var result = await Controller(new FakeService()).Update(Guid.NewGuid(), Request(expectedVersion: null));

        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Contains("ExpectedVersion", problem.Errors.Keys);
    }

    [Fact]
    public async Task Update_Stale_Is409_WithTheCurrentMapping_AndMissing_Is404()
    {
        var current = Mapping(version: 3);
        var service = new FakeService { Next = new(CompetitionFeedSaveStatus.VersionConflict, current) };

        var (reason, mapping) = Conflict((await Controller(service).Update(current.Id, Request(expectedVersion: 2))).Result, "currentMapping");
        Assert.Equal("MappingConflict", reason);
        Assert.Equal(3, mapping!.Version);

        service.Next = new(CompetitionFeedSaveStatus.NotFound, null);
        Assert.IsType<NotFoundResult>((await Controller(service).Update(current.Id, Request(expectedVersion: 2))).Result);
    }

    [Fact]
    public async Task SetEnabled_Updated_Is200_AndProviderNotConfigured_Is409()
    {
        var mapping = Mapping(enabled: true, version: 2);
        var service = new FakeService { Next = new(CompetitionFeedSaveStatus.Updated, mapping) };

        var ok = await Controller(service).SetEnabled(mapping.Id, new CompetitionFeedEnabledRequest { Enabled = true, ExpectedVersion = 1 });
        Assert.True(Assert.IsType<CompetitionFeedMappingResponse>(Assert.IsType<OkObjectResult>(ok.Result).Value).Enabled);
        Assert.Equal((mapping.Id, true, 1), service.LastSetEnabled);

        service.Next = new(CompetitionFeedSaveStatus.ProviderNotConfigured, Mapping(providerId: "removed-feed"));
        var (reason, current) = Conflict(
            (await Controller(service).SetEnabled(mapping.Id, new CompetitionFeedEnabledRequest { Enabled = true, ExpectedVersion = 1 })).Result,
            "currentMapping");
        Assert.Equal("ProviderNotConfigured", reason);
        Assert.Equal("NotConfigured", current!.Provider.ConnectionStatus);
    }

    [Fact]
    public async Task SetEnabled_MissingValues_Is400()
    {
        var result = await Controller(new FakeService()).SetEnabled(Guid.NewGuid(), new CompetitionFeedEnabledRequest());
        Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    // ---- Read-only fixture preview

    private static FeedFixture Fixture(int? period = 3, string? clock = "5:21", int? home = 70, int? away = 68,
        FeedFixtureState state = FeedFixtureState.InProgress) => new()
    {
        FixtureId = "1002",
        Home = new FeedTeam("Houston Rockets", "HOU"),
        Away = new FeedTeam("Phoenix Suns", "PHX"),
        HomeScore = home,
        AwayScore = away,
        Period = period,
        Clock = clock,
        State = state,
        ProviderStatus = state == FeedFixtureState.Final ? "Final" : "3rd Qtr"
    };

    [Fact]
    public async Task Fixtures_NeedADate_AsYyyyMmDd()
    {
        var preview = new FakePreview();

        var missing = await Controller(new FakeService(), preview).Fixtures(Guid.NewGuid(), null, default);
        var wrong = await Controller(new FakeService(), preview).Fixtures(Guid.NewGuid(), "06/12/2026", default);

        Assert.Contains("Date", Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(missing.Result).Value).Errors.Keys);
        Assert.IsType<BadRequestObjectResult>(wrong.Result);
        Assert.Empty(preview.Calls);
    }

    [Fact]
    public async Task Fixtures_ListsTheProvidersFixtures_WithTheRetrievalTime()
    {
        var retrieved = new DateTime(2026, 12, 6, 23, 0, 0, DateTimeKind.Utc);
        var preview = new FakePreview { NextList = new(FixturePreviewStatus.Ok, [Fixture(null, null, null, null, FeedFixtureState.Scheduled)], retrieved) };
        var id = Guid.NewGuid();

        var result = await Controller(new FakeService(), preview).Fixtures(id, "2026-12-06", default);

        var body = Assert.IsType<FeedFixtureListResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(new DateOnly(2026, 12, 6), body.Date);
        Assert.Equal(retrieved, body.RetrievedUtc);
        var fixture = Assert.Single(body.Fixtures);
        Assert.Null(fixture.HomeScore);
        Assert.Null(fixture.PeriodLabel);
        Assert.Equal("Scheduled", fixture.State);
        Assert.Equal($"list {id} 2026-12-06", Assert.Single(preview.Calls));
    }

    [Theory]
    [InlineData(3, "Q3")]
    [InlineData(4, "Q4")]
    [InlineData(5, "OT1")]
    [InlineData(6, "OT2")]
    public async Task Fixture_ReturnsTheFollowedFixture_WithAPeriodLabel(int period, string label)
    {
        var preview = new FakePreview { NextGet = new(FixturePreviewStatus.Ok, Fixture(period), DateTime.UtcNow) };

        var result = await Controller(new FakeService(), preview).Fixture(Guid.NewGuid(), "1002", default);

        var body = Assert.IsType<FeedFixturePreviewResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(label, body.Fixture.PeriodLabel);
        Assert.Equal("5:21", body.Fixture.Clock);
        Assert.Equal((68, 70), (body.Fixture.AwayScore!.Value, body.Fixture.HomeScore!.Value));
        Assert.False(body.Fixture.IsSettled);
    }

    [Fact]
    public async Task Fixture_AFinalFixture_IsSettled()
    {
        var preview = new FakePreview { NextGet = new(FixturePreviewStatus.Ok, Fixture(4, null, 101, 98, FeedFixtureState.Final), DateTime.UtcNow) };

        var body = (FeedFixturePreviewResponse)((OkObjectResult)(await Controller(new FakeService(), preview).Fixture(Guid.NewGuid(), "1002", default)).Result!).Value!;

        Assert.True(body.Fixture.IsSettled);
        Assert.Equal("Final", body.Fixture.State);
    }

    [Theory]
    [InlineData("1/2")]
    [InlineData("x?y=1")]
    [InlineData(" ")]
    public async Task Fixture_AnIdThatIsNotAnIdentifier_Is400(string fixtureId)
    {
        var preview = new FakePreview();
        var result = await Controller(new FakeService(), preview).Fixture(Guid.NewGuid(), fixtureId, default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(preview.Calls);
    }

    [Fact]
    public async Task Fixture_RateLimited_Is429_WithRetryAfter()
    {
        var preview = new FakePreview { NextGet = new(FixturePreviewStatus.RateLimited, RetryAfter: TimeSpan.FromSeconds(41.2)) };
        var controller = Controller(new FakeService(), preview);

        var result = await controller.Fixture(Guid.NewGuid(), "1002", default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status429TooManyRequests, obj.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(obj.Value);
        Assert.Equal("ProviderRateLimited", problem.Extensions["reason"]);
        Assert.Equal(42, problem.Extensions["retryAfterSeconds"]);
        Assert.Equal("42", controller.Response.Headers.RetryAfter.ToString());
    }

    [Theory]
    [InlineData(FixturePreviewStatus.FixtureNotFound, 404, "FixtureNotFound")]
    [InlineData(FixturePreviewStatus.ProviderRejectedKey, 502, "ProviderRejectedKey")]
    [InlineData(FixturePreviewStatus.ProviderUnavailable, 502, "ProviderUnavailable")]
    [InlineData(FixturePreviewStatus.ProviderNotConfigured, 409, "ProviderNotConfigured")]
    [InlineData(FixturePreviewStatus.NoIntegration, 409, "NoIntegration")]
    [InlineData(FixturePreviewStatus.CredentialsMissing, 409, "CredentialsMissing")]
    [InlineData(FixturePreviewStatus.CompetitionNotSupported, 409, "CompetitionNotSupported")]
    public async Task Fixture_Refusals_AreProblemsWithAReason(FixturePreviewStatus status, int code, string reason)
    {
        var preview = new FakePreview { NextGet = new(status) };

        var result = await Controller(new FakeService(), preview).Fixture(Guid.NewGuid(), "1002", default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(code, obj.StatusCode);
        Assert.Equal(reason, Assert.IsType<ProblemDetails>(obj.Value).Extensions["reason"]);
    }

    [Fact]
    public async Task Fixture_MappingNotFound_Is404()
    {
        var preview = new FakePreview { NextGet = new(FixturePreviewStatus.MappingNotFound) };
        Assert.IsType<NotFoundResult>((await Controller(new FakeService(), preview).Fixture(Guid.NewGuid(), "1002", default)).Result);
    }

    private sealed class FakePreview : ICompetitionFeedPreviewService
    {
        public List<string> Calls { get; } = [];
        public FixturePreviewResult<IReadOnlyList<FeedFixture>> NextList { get; set; } = new(FixturePreviewStatus.ProviderUnavailable);
        public FixturePreviewResult<FeedFixture> NextGet { get; set; } = new(FixturePreviewStatus.ProviderUnavailable);

        public Task<FixturePreviewResult<IReadOnlyList<FeedFixture>>> ListFixturesAsync(Guid mappingId, DateOnly date, CancellationToken cancellationToken = default)
        {
            Calls.Add($"list {mappingId} {date:yyyy-MM-dd}");
            return Task.FromResult(NextList);
        }

        public Task<FixturePreviewResult<FeedFixture>> GetFixtureAsync(Guid mappingId, string fixtureId, CancellationToken cancellationToken = default)
        {
            Calls.Add($"get {mappingId} {fixtureId}");
            return Task.FromResult(NextGet);
        }
    }

    private sealed class FakeService : ICompetitionFeedMappingService
    {
        public List<CompetitionFeedMapping> Mappings { get; init; } = [];
        public CompetitionFeedSaveResult Next { get; set; } = new(CompetitionFeedSaveStatus.NotFound, null);
        public int Calls { get; private set; }
        public (Guid, bool, int)? LastSetEnabled { get; private set; }

        public IReadOnlyList<FeedProvider> Providers => [Sample];

        public ProviderConnectionStatus ConnectionStatusOf(string providerId) =>
            providerId == Sample.Id ? Sample.ConnectionStatus : ProviderConnectionStatus.NotConfigured;

        public Task<IReadOnlyList<CompetitionFeedMapping>> ListAsync() => Task.FromResult<IReadOnlyList<CompetitionFeedMapping>>(Mappings);

        public Task<CompetitionFeedMapping?> GetAsync(Guid id) => Task.FromResult(Mappings.FirstOrDefault(m => m.Id == id));

        public Task<CompetitionFeedSaveResult> CreateAsync(CompetitionFeedMappingDetails details, bool enabled)
        {
            Calls++;
            return Task.FromResult(Next);
        }

        public Task<CompetitionFeedSaveResult> UpdateAsync(Guid id, CompetitionFeedMappingDetails details, int expectedVersion)
        {
            Calls++;
            return Task.FromResult(Next);
        }

        public Task<CompetitionFeedSaveResult> SetEnabledAsync(Guid id, bool enabled, int expectedVersion)
        {
            Calls++;
            LastSetEnabled = (id, enabled, expectedVersion);
            return Task.FromResult(Next);
        }
    }
}
