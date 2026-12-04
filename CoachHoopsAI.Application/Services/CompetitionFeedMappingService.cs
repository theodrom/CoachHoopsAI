using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;

namespace CoachHoopsAI.Application.Services
{
    // Competition feed mappings (first Competition Feeds slice). Input shape is validated
    // at the API boundary; this service checks the provider against the server's
    // configuration, owns ids, versions and timestamps, and never contacts a provider.
    public sealed class CompetitionFeedMappingService(
        ICompetitionFeedMappingRepository repository,
        ICompetitionFeedProviderCatalog providers) : ICompetitionFeedMappingService
    {
        public IReadOnlyList<FeedProvider> Providers => providers.Providers;

        public ProviderConnectionStatus ConnectionStatusOf(string providerId) =>
            providers.Find(providerId)?.ConnectionStatus ?? ProviderConnectionStatus.NotConfigured;

        public Task<IReadOnlyList<CompetitionFeedMapping>> ListAsync() => repository.ListAsync();

        public Task<CompetitionFeedMapping?> GetAsync(Guid id) => repository.GetAsync(id);

        public async Task<CompetitionFeedSaveResult> CreateAsync(CompetitionFeedMappingDetails details, bool enabled)
        {
            ArgumentNullException.ThrowIfNull(details);
            details = details.Normalized();

            if (providers.Find(details.ProviderId) is null)
                return new(CompetitionFeedSaveStatus.ProviderNotConfigured, null);

            if (await KeyTakenAsync(details, enabled) is { } taken)
                return taken;

            var now = DateTime.UtcNow;
            var mapping = new CompetitionFeedMapping
            {
                Id = Guid.NewGuid(),
                Details = details,
                Enabled = enabled,
                Version = CompetitionFeedMapping.FirstVersion,
                CreatedUtc = now,
                UpdatedUtc = now
            };

            if (await repository.AddAsync(mapping) == CompetitionFeedWriteStatus.Written)
                return new(CompetitionFeedSaveStatus.Created, mapping);

            // Another add of the same key committed after the check above (two owners, or a
            // retry racing the original): report it exactly as if it had come first.
            return await KeyTakenAsync(details, enabled)
                ?? throw new InvalidOperationException("The mapping's key was reported taken, but no mapping holds it.");
        }

        public async Task<CompetitionFeedSaveResult> UpdateAsync(Guid id, CompetitionFeedMappingDetails details, int expectedVersion)
        {
            ArgumentNullException.ThrowIfNull(details);
            details = details.Normalized();

            var existing = await repository.GetAsync(id);
            if (existing is null)
                return new(CompetitionFeedSaveStatus.NotFound, null);

            // Already as requested (also a safe retry of an applied edit): nothing to write.
            if (existing.Details == details)
                return new(CompetitionFeedSaveStatus.Unchanged, existing);

            if (existing.Version != expectedVersion)
                return new(CompetitionFeedSaveStatus.VersionConflict, existing);

            if (providers.Find(details.ProviderId) is null)
                return new(CompetitionFeedSaveStatus.ProviderNotConfigured, existing);

            var updated = existing with
            {
                Details = details,
                Version = existing.Version + 1,
                UpdatedUtc = DateTime.UtcNow
            };
            return await WriteAsync(updated, expectedVersion);
        }

        public async Task<CompetitionFeedSaveResult> SetEnabledAsync(Guid id, bool enabled, int expectedVersion)
        {
            var existing = await repository.GetAsync(id);
            if (existing is null)
                return new(CompetitionFeedSaveStatus.NotFound, null);

            if (existing.Enabled == enabled)
                return new(CompetitionFeedSaveStatus.Unchanged, existing);

            if (existing.Version != expectedVersion)
                return new(CompetitionFeedSaveStatus.VersionConflict, existing);

            // A mapping can always be switched off, even after its provider was removed from
            // the configuration; switching one on needs a provider the server knows.
            if (enabled && providers.Find(existing.Details.ProviderId) is null)
                return new(CompetitionFeedSaveStatus.ProviderNotConfigured, existing);

            var updated = existing with
            {
                Enabled = enabled,
                Version = existing.Version + 1,
                UpdatedUtc = DateTime.UtcNow
            };
            return await WriteAsync(updated, expectedVersion);
        }

        private async Task<CompetitionFeedSaveResult> WriteAsync(CompetitionFeedMapping updated, int expectedVersion)
        {
            switch (await repository.UpdateAsync(updated, expectedVersion))
            {
                case CompetitionFeedWriteStatus.Written:
                    return new(CompetitionFeedSaveStatus.Updated, updated);

                case CompetitionFeedWriteStatus.DuplicateKey:
                    var holder = await repository.FindByKeyAsync(
                        updated.Details.ProviderId, updated.Details.ExternalCompetitionId, updated.Details.Season);
                    return new(CompetitionFeedSaveStatus.DuplicateMapping, holder);

                default:
                    // Another write committed first (or the mapping is gone): never replay
                    // this change over it - return what is stored now.
                    var current = await repository.GetAsync(updated.Id);
                    return current is null
                        ? new(CompetitionFeedSaveStatus.NotFound, null)
                        : new(CompetitionFeedSaveStatus.VersionConflict, current);
            }
        }

        // Null when no mapping holds the key; otherwise Unchanged for the same content (a
        // repeated add) or DuplicateMapping with the mapping that holds it.
        private async Task<CompetitionFeedSaveResult?> KeyTakenAsync(CompetitionFeedMappingDetails details, bool enabled)
        {
            var holder = await repository.FindByKeyAsync(details.ProviderId, details.ExternalCompetitionId, details.Season);
            if (holder is null)
                return null;

            return holder.Details == details && holder.Enabled == enabled
                ? new(CompetitionFeedSaveStatus.Unchanged, holder)
                : new(CompetitionFeedSaveStatus.DuplicateMapping, holder);
        }
    }
}
