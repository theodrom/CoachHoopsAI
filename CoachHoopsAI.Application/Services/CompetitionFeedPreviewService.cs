using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;

namespace CoachHoopsAI.Application.Services
{
    // Read-only fixture preview for a competition feed mapping. It finds the mapping's
    // provider in the server's configuration and its integration, then asks the
    // integration. It writes nothing; checkpoints stay manual.
    //
    // A mapping's Enabled switch is not required: the preview is an owner looking at the
    // provider's data, not an import.
    public sealed class CompetitionFeedPreviewService(
        ICompetitionFeedMappingRepository mappings,
        ICompetitionFeedProviderCatalog providers,
        IEnumerable<IFeedFixtureClient> integrations) : ICompetitionFeedPreviewService
    {
        public async Task<FixturePreviewResult<IReadOnlyList<FeedFixture>>> ListFixturesAsync(
            Guid mappingId, DateOnly date, CancellationToken cancellationToken = default)
        {
            var (refusal, mapping, client) = await ResolveAsync<IReadOnlyList<FeedFixture>>(mappingId);
            if (refusal is not null)
                return refusal;

            var fetch = await client!.ListFixturesAsync(
                mapping!.Details.ProviderId, mapping.Details.ExternalCompetitionId, date, cancellationToken);
            return Translate(fetch);
        }

        public async Task<FixturePreviewResult<FeedFixture>> GetFixtureAsync(
            Guid mappingId, string fixtureId, CancellationToken cancellationToken = default)
        {
            var (refusal, mapping, client) = await ResolveAsync<FeedFixture>(mappingId);
            if (refusal is not null)
                return refusal;

            var fetch = await client!.GetFixtureAsync(
                mapping!.Details.ProviderId, mapping.Details.ExternalCompetitionId, fixtureId, cancellationToken);
            return Translate(fetch);
        }

        private async Task<(FixturePreviewResult<T>? Refusal, CompetitionFeedMapping? Mapping, IFeedFixtureClient? Client)> ResolveAsync<T>(Guid mappingId)
        {
            var mapping = await mappings.GetAsync(mappingId);
            if (mapping is null)
                return (new(FixturePreviewStatus.MappingNotFound), null, null);

            var provider = providers.Find(mapping.Details.ProviderId);
            if (provider is null)
                return (new(FixturePreviewStatus.ProviderNotConfigured), mapping, null);

            var client = provider.Integration is null
                ? null
                : integrations.FirstOrDefault(i => string.Equals(i.Integration, provider.Integration, StringComparison.Ordinal));
            if (client is null)
                return (new(FixturePreviewStatus.NoIntegration), mapping, null);

            if (provider.ConnectionStatus == ProviderConnectionStatus.CredentialsMissing)
                return (new(FixturePreviewStatus.CredentialsMissing), mapping, null);

            return (null, mapping, client);
        }

        private static FixturePreviewResult<T> Translate<T>(FeedFetch<T> fetch) => fetch.Status switch
        {
            FeedFetchStatus.Ok => new(FixturePreviewStatus.Ok, fetch.Value, DateTime.UtcNow),
            FeedFetchStatus.CredentialsMissing => new(FixturePreviewStatus.CredentialsMissing),
            FeedFetchStatus.CompetitionNotSupported => new(FixturePreviewStatus.CompetitionNotSupported),
            FeedFetchStatus.NotFound => new(FixturePreviewStatus.FixtureNotFound),
            FeedFetchStatus.RateLimited => new(FixturePreviewStatus.RateLimited, RetryAfter: fetch.RetryAfter),
            FeedFetchStatus.KeyRejected => new(FixturePreviewStatus.ProviderRejectedKey),
            _ => new(FixturePreviewStatus.ProviderUnavailable)
        };
    }
}
