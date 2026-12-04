using CoachHoopsAI.Domain.CompetitionFeeds;

namespace CoachHoopsAI.Application.Models
{
    // A feed provider as the server's configuration defines it. Only what an owner needs
    // to pick it, plus the name of its integration code (null for none): never its
    // endpoint or credentials.
    public sealed record FeedProvider(string Id, string DisplayName, ProviderConnectionStatus ConnectionStatus, string? Integration = null);

    // Result of ICompetitionFeedMappingRepository.AddAsync / UpdateAsync.
    public enum CompetitionFeedWriteStatus
    {
        Written,

        // Another mapping already has this provider, external competition id and season
        // (unique index). Nothing was written.
        DuplicateKey,

        // Update: the stored version is no longer the expected one, or the mapping is gone.
        // Nothing was written.
        VersionChanged
    }

    public enum CompetitionFeedSaveStatus
    {
        Created,
        Updated,

        // Nothing was written: an add repeated with the same content (a retry) returns the
        // stored mapping, and an edit or switch that changes nothing is not written.
        Unchanged,

        // The provider id is not in the server's configuration. Nothing was written.
        ProviderNotConfigured,

        // Another mapping (Mapping) already maps this provider competition for the season.
        DuplicateMapping,

        // The mapping changed since the version the owner opened; Mapping is the stored one.
        VersionConflict,

        NotFound
    }

    public sealed record CompetitionFeedSaveResult(CompetitionFeedSaveStatus Status, CompetitionFeedMapping? Mapping);
}
