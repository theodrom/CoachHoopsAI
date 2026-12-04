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

    private static OwnerCompetitionFeedsController Controller(FakeService service) =>
        new(service, new CompetitionFeedMappingRequestValidator(), new CompetitionFeedEnabledRequestValidator())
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
