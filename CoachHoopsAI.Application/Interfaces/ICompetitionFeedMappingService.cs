using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;

namespace CoachHoopsAI.Application.Interfaces
{
    // Competition feed mappings, managed by app owners. Access is enforced by the caller
    // (the API's owner policy); this service owns identity, versions and the rules.
    public interface ICompetitionFeedMappingService
    {
        IReadOnlyList<FeedProvider> Providers { get; }

        // The provider side of a mapping, derived from the configuration now.
        ProviderConnectionStatus ConnectionStatusOf(string providerId);

        Task<IReadOnlyList<CompetitionFeedMapping>> ListAsync();

        Task<CompetitionFeedMapping?> GetAsync(Guid id);

        // Created; Unchanged (the same mapping already exists - a retry); DuplicateMapping
        // (the key is mapped with different content); ProviderNotConfigured.
        Task<CompetitionFeedSaveResult> CreateAsync(CompetitionFeedMappingDetails details, bool enabled);

        // Replaces the details from the version the owner opened. Enabled is unchanged.
        Task<CompetitionFeedSaveResult> UpdateAsync(Guid id, CompetitionFeedMappingDetails details, int expectedVersion);

        // Enables or disables the mapping. Disabling is always allowed; enabling needs a
        // configured provider. Says nothing about the provider's connection.
        Task<CompetitionFeedSaveResult> SetEnabledAsync(Guid id, bool enabled, int expectedVersion);
    }
}
