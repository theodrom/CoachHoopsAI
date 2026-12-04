using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;
using Microsoft.Extensions.Options;

namespace CoachHoopsAI.Infrastructure.CompetitionFeeds
{
    // The providers in the server's configuration, read on every call (IOptionsMonitor),
    // so a provider added to the configuration needs no release. Exposes id, display name,
    // connection status and integration name - never BaseUrl or ApiKey.
    //
    // Connection status, from the configuration only (no provider is contacted to compute
    // it): no Integration -> NoIntegration; Integration without ApiKey -> CredentialsMissing;
    // both -> Ready.
    public sealed class ConfiguredFeedProviderCatalog(IOptionsMonitor<CompetitionFeedsOptions> options)
        : ICompetitionFeedProviderCatalog
    {
        public IReadOnlyList<FeedProvider> Providers => options.CurrentValue.Providers
            .Select(p => new FeedProvider(p.Key, p.Value.DisplayName.Trim(), StatusOf(p.Value), Integration(p.Value)))
            .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id, StringComparer.Ordinal)
            .ToList();

        public FeedProvider? Find(string providerId) =>
            Providers.FirstOrDefault(p => string.Equals(p.Id, providerId, StringComparison.Ordinal));

        private static string? Integration(CompetitionFeedProviderOptions p) =>
            string.IsNullOrWhiteSpace(p.Integration) ? null : p.Integration.Trim();

        private static ProviderConnectionStatus StatusOf(CompetitionFeedProviderOptions p) =>
            Integration(p) is null ? ProviderConnectionStatus.NoIntegration
            : string.IsNullOrWhiteSpace(p.ApiKey) ? ProviderConnectionStatus.CredentialsMissing
            : ProviderConnectionStatus.Ready;
    }
}
