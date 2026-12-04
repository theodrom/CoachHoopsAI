using CoachHoopsAI.Domain.CompetitionFeeds;
using CoachHoopsAI.Infrastructure.CompetitionFeeds;
using Microsoft.Extensions.Options;

namespace CoachHoopsAI.Infrastructure.Tests.CompetitionFeeds;

// The provider list owners pick from comes from server configuration only, is re-read on
// every call (no release for a provider added there), and exposes no endpoint. Startup
// validation refuses an entry that could send requests to an unsafe host.
public class ConfiguredFeedProviderCatalogTests
{
    private sealed class MutableMonitor(CompetitionFeedsOptions value) : IOptionsMonitor<CompetitionFeedsOptions>
    {
        public CompetitionFeedsOptions Value { get; set; } = value;
        public CompetitionFeedsOptions CurrentValue => Value;
        public CompetitionFeedsOptions Get(string? name) => Value;
        public IDisposable? OnChange(Action<CompetitionFeedsOptions, string?> listener) => null;
    }

    private static CompetitionFeedsOptions Options(params (string Id, string Name, string? BaseUrl)[] providers) => new()
    {
        Providers = providers.ToDictionary(p => p.Id, p => new CompetitionFeedProviderOptions { DisplayName = p.Name, BaseUrl = p.BaseUrl })
    };

    [Fact]
    public void Providers_AreListedByName_WithNoIntegration_AndNoEndpoint()
    {
        var catalog = new ConfiguredFeedProviderCatalog(new MutableMonitor(Options(
            ("zeta-feed", "Zeta", "https://api.zeta.example"), ("alpha-feed", " Alpha ", null))));

        var providers = catalog.Providers;

        Assert.Equal(["alpha-feed", "zeta-feed"], providers.Select(p => p.Id));
        Assert.Equal("Alpha", providers[0].DisplayName);
        Assert.All(providers, p => Assert.Equal(ProviderConnectionStatus.NoIntegration, p.ConnectionStatus));
        Assert.DoesNotContain(typeof(Application.Models.FeedProvider).GetProperties(), p => p.Name.Contains("Url"));
    }

    [Fact]
    public void AProviderAddedToTheConfiguration_IsAvailableWithoutARestart()
    {
        var monitor = new MutableMonitor(Options());
        var catalog = new ConfiguredFeedProviderCatalog(monitor);
        Assert.Null(catalog.Find("new-feed"));

        monitor.Value = Options(("new-feed", "New feed", null));

        Assert.Equal("New feed", catalog.Find("new-feed")!.DisplayName);
        Assert.Null(catalog.Find("NEW-FEED"));
    }

    [Fact]
    public void Status_ComesFromTheConfiguration_NoIntegration_CredentialsMissing_OrReady()
    {
        var options = new CompetitionFeedsOptions
        {
            Providers =
            {
                ["plain-feed"] = new CompetitionFeedProviderOptions { DisplayName = "A plain" },
                ["keyless-feed"] = new CompetitionFeedProviderOptions { DisplayName = "B keyless", BaseUrl = "https://b.example", Integration = FeedIntegrations.BallDontLie },
                ["ready-feed"] = new CompetitionFeedProviderOptions { DisplayName = "C ready", BaseUrl = "https://c.example", Integration = FeedIntegrations.BallDontLie, ApiKey = "synthetic" }
            }
        };

        var providers = new ConfiguredFeedProviderCatalog(new MutableMonitor(options)).Providers;

        Assert.Equal(
            [("plain-feed", ProviderConnectionStatus.NoIntegration, (string?)null),
             ("keyless-feed", ProviderConnectionStatus.CredentialsMissing, FeedIntegrations.BallDontLie),
             ("ready-feed", ProviderConnectionStatus.Ready, FeedIntegrations.BallDontLie)],
            providers.Select(p => (p.Id, p.ConnectionStatus, p.Integration)));
        Assert.DoesNotContain(typeof(Application.Models.FeedProvider).GetProperties(), p => p.Name.Contains("Key"));
    }

    [Theory]
    [InlineData("http://127.0.0.1:5201")]
    [InlineData("http://localhost:5201/")]
    public void Validator_AllowsPlainHttp_OnlyOnALoopbackHost(string baseUrl)
    {
        Assert.True(new CompetitionFeedsOptionsValidator().Validate(null, Options(("stub-feed", "Stub", baseUrl))).Succeeded);
    }

    [Fact]
    public void Validator_RefusesAnUnknownIntegration_OrOneWithoutAnEndpoint()
    {
        var unknown = new CompetitionFeedsOptions { Providers = { ["x-feed"] = new() { DisplayName = "X", BaseUrl = "https://x.example", Integration = "Nope" } } };
        var noEndpoint = new CompetitionFeedsOptions { Providers = { ["y-feed"] = new() { DisplayName = "Y", Integration = FeedIntegrations.BallDontLie } } };

        Assert.True(new CompetitionFeedsOptionsValidator().Validate(null, unknown).Failed);
        Assert.True(new CompetitionFeedsOptionsValidator().Validate(null, noEndpoint).Failed);
    }

    [Fact]
    public void Validator_AcceptsAnHttpsEndpoint_OrNone()
    {
        var result = new CompetitionFeedsOptionsValidator().Validate(null,
            Options(("sample-feed", "Sample", "https://api.sample.example/v1"), ("other-feed", "Other", null)));
        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData("Bad_Id", "Name", null)]
    [InlineData("sample-feed", " ", null)]
    [InlineData("sample-feed", "Sample", "http://api.sample.example")]
    [InlineData("sample-feed", "Sample", "api.sample.example")]
    [InlineData("sample-feed", "Sample", "https://user:secret@api.sample.example")]
    [InlineData("sample-feed", "Sample", "file:///c:/feeds")]
    [InlineData("sample-feed", "Sample", "https://api.sample.example/?key=x")]
    public void Validator_RefusesUnsafeOrIncompleteEntries(string id, string name, string? baseUrl)
    {
        var result = new CompetitionFeedsOptionsValidator().Validate(null, Options((id, name, baseUrl)));
        Assert.True(result.Failed);
    }
}
