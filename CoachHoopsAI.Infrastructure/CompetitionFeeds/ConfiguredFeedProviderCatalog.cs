using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;
using Microsoft.Extensions.Options;

namespace CoachHoopsAI.Infrastructure.CompetitionFeeds
{
    // The providers in the server's configuration, read on every call (IOptionsMonitor),
    // so a provider added to the configuration needs no release. Exposes id, display name
    // and connection status only - never BaseUrl or ApiKey.
    //
    // This server has no provider integration yet, so every configured provider is
    // NoIntegration and nothing is ever contacted. A first integration would report its
    // own status here (e.g. connected, or failing) instead.
    public sealed class ConfiguredFeedProviderCatalog(IOptionsMonitor<CompetitionFeedsOptions> options)
        : ICompetitionFeedProviderCatalog
    {
        public IReadOnlyList<FeedProvider> Providers => options.CurrentValue.Providers
            .Select(p => new FeedProvider(p.Key, p.Value.DisplayName.Trim(), ProviderConnectionStatus.NoIntegration))
            .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id, StringComparer.Ordinal)
            .ToList();

        public FeedProvider? Find(string providerId) =>
            Providers.FirstOrDefault(p => string.Equals(p.Id, providerId, StringComparison.Ordinal));
    }
}
