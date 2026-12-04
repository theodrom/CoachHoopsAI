using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Application.Tests.TestDoubles;
using CoachHoopsAI.Domain.CompetitionFeeds;

namespace CoachHoopsAI.Application.Tests.Services;

// The read-only fixture preview: the mapping's provider is found in the configuration and
// handed to its integration (by integration name), each refusal is reported before any
// provider call, and the integration's outcomes are passed through. Nothing is written.
public class CompetitionFeedPreviewServiceTests
{
    private readonly FakeCompetitionFeedMappingRepository _mappings = new();
    private readonly FakeCompetitionFeedProviderCatalog _providers = new();
    private readonly FakeIntegration _integration = new();
    private readonly CompetitionFeedPreviewService _sut;

    public CompetitionFeedPreviewServiceTests()
    {
        _providers.Configured.Add(new FeedProvider("bdl", "BALLDONTLIE", ProviderConnectionStatus.Ready, "BallDontLie"));
        _providers.Configured.Add(new FeedProvider("keyless", "Keyless", ProviderConnectionStatus.CredentialsMissing, "BallDontLie"));
        _providers.Configured.Add(new FeedProvider("plain", "Plain", ProviderConnectionStatus.NoIntegration));
        _providers.Configured.Add(new FeedProvider("other-code", "Other", ProviderConnectionStatus.Ready, "SomethingElse"));
        _sut = new CompetitionFeedPreviewService(_mappings, _providers, [_integration]);
    }

    private Guid Mapping(string providerId, string externalId = "nba", bool enabled = false)
    {
        var mapping = new CompetitionFeedMapping
        {
            Id = Guid.NewGuid(),
            Details = new CompetitionFeedMappingDetails
            {
                CompetitionName = "NBA", Country = "United States", ProviderId = providerId, ExternalCompetitionId = externalId
            },
            Enabled = enabled
        };
        _mappings.Store.Add(mapping);
        return mapping.Id;
    }

    private static FeedFixture Fixture() => new()
    {
        FixtureId = "1002",
        Home = new FeedTeam("Houston Rockets", "HOU"),
        Away = new FeedTeam("Phoenix Suns", "PHX"),
        State = FeedFixtureState.Scheduled
    };

    [Fact]
    public async Task AReadyProvider_IsAskedByTheMappingsProviderAndCompetition_EvenWhenTheMappingIsDisabled()
    {
        var id = Mapping("bdl", "nba", enabled: false);
        _integration.NextList = new(FeedFetchStatus.Ok, [Fixture()]);
        _integration.NextGet = new(FeedFetchStatus.Ok, Fixture());

        var before = DateTime.UtcNow;
        var list = await _sut.ListFixturesAsync(id, new DateOnly(2026, 12, 6));
        var one = await _sut.GetFixtureAsync(id, "1002");

        Assert.Equal(FixturePreviewStatus.Ok, list.Status);
        Assert.Equal("Phoenix Suns", Assert.Single(list.Value!).Away.Name);
        Assert.InRange(list.RetrievedUtc!.Value, before, DateTime.UtcNow);
        Assert.Equal(FixturePreviewStatus.Ok, one.Status);
        Assert.Equal(["list bdl nba 2026-12-06", "get bdl nba 1002"], _integration.Calls);
        Assert.Equal(0, _mappings.Writes);
    }

    [Fact]
    public async Task Refusals_AreReportedWithoutCallingAProvider()
    {
        _providers.Configured.Add(new FeedProvider("gone-later", "Gone", ProviderConnectionStatus.Ready, "BallDontLie"));
        var removed = Mapping("gone-later");
        _providers.Configured.RemoveAll(p => p.Id == "gone-later");

        Assert.Equal(FixturePreviewStatus.MappingNotFound, (await _sut.GetFixtureAsync(Guid.NewGuid(), "1")).Status);
        Assert.Equal(FixturePreviewStatus.ProviderNotConfigured, (await _sut.GetFixtureAsync(removed, "1")).Status);
        Assert.Equal(FixturePreviewStatus.NoIntegration, (await _sut.GetFixtureAsync(Mapping("plain"), "1")).Status);
        Assert.Equal(FixturePreviewStatus.NoIntegration, (await _sut.GetFixtureAsync(Mapping("other-code"), "1")).Status);
        Assert.Equal(FixturePreviewStatus.CredentialsMissing, (await _sut.ListFixturesAsync(Mapping("keyless"), new DateOnly(2026, 12, 6))).Status);
        Assert.Empty(_integration.Calls);
    }

    [Theory]
    [InlineData(FeedFetchStatus.NotFound, FixturePreviewStatus.FixtureNotFound)]
    [InlineData(FeedFetchStatus.KeyRejected, FixturePreviewStatus.ProviderRejectedKey)]
    [InlineData(FeedFetchStatus.Unavailable, FixturePreviewStatus.ProviderUnavailable)]
    [InlineData(FeedFetchStatus.CompetitionNotSupported, FixturePreviewStatus.CompetitionNotSupported)]
    [InlineData(FeedFetchStatus.CredentialsMissing, FixturePreviewStatus.CredentialsMissing)]
    public async Task IntegrationOutcomes_ArePassedThrough_WithoutARefreshTime(FeedFetchStatus fetched, FixturePreviewStatus expected)
    {
        _integration.NextGet = new(fetched);

        var result = await _sut.GetFixtureAsync(Mapping("bdl"), "1002");

        Assert.Equal(expected, result.Status);
        Assert.Null(result.Value);
        Assert.Null(result.RetrievedUtc);
    }

    [Fact]
    public async Task ARateLimit_CarriesTheWait()
    {
        _integration.NextGet = new(FeedFetchStatus.RateLimited, null, TimeSpan.FromSeconds(42));

        var result = await _sut.GetFixtureAsync(Mapping("bdl"), "1002");

        Assert.Equal(FixturePreviewStatus.RateLimited, result.Status);
        Assert.Equal(TimeSpan.FromSeconds(42), result.RetryAfter);
    }

    private sealed class FakeIntegration : IFeedFixtureClient
    {
        public string Integration => "BallDontLie";
        public List<string> Calls { get; } = [];
        public FeedFetch<IReadOnlyList<FeedFixture>> NextList { get; set; } = new(FeedFetchStatus.Unavailable);
        public FeedFetch<FeedFixture> NextGet { get; set; } = new(FeedFetchStatus.Unavailable);

        public Task<FeedFetch<IReadOnlyList<FeedFixture>>> ListFixturesAsync(string providerId, string externalCompetitionId, DateOnly date, CancellationToken cancellationToken = default)
        {
            Calls.Add($"list {providerId} {externalCompetitionId} {date:yyyy-MM-dd}");
            return Task.FromResult(NextList);
        }

        public Task<FeedFetch<FeedFixture>> GetFixtureAsync(string providerId, string externalCompetitionId, string fixtureId, CancellationToken cancellationToken = default)
        {
            Calls.Add($"get {providerId} {externalCompetitionId} {fixtureId}");
            return Task.FromResult(NextGet);
        }
    }
}
