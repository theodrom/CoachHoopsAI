using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;

namespace CoachHoopsAI.Api.Contracts
{
    // Competition feeds (owner back office). Requests carry identifiers only: a provider is
    // chosen by its configured id, and no request field is ever used as a URL or host.

    public sealed class CompetitionFeedMappingRequest
    {
        public string? CompetitionName { get; set; }
        public string? Country { get; set; }

        // Omit (or leave blank) when the provider's competition id does not depend on the season.
        public string? Season { get; set; }

        public string? ProviderId { get; set; }
        public string? ExternalCompetitionId { get; set; }

        // Create only: the new mapping's switch (default off). Ignored by an edit, which
        // keeps the stored value - use PUT .../enabled to switch.
        public bool Enabled { get; set; }

        // Edit only: the version the owner opened. Ignored by a create.
        public int? ExpectedVersion { get; set; }
    }

    public sealed class CompetitionFeedEnabledRequest
    {
        public bool? Enabled { get; set; }
        public int? ExpectedVersion { get; set; }
    }

    public sealed class FeedProviderResponse
    {
        public string Id { get; init; } = "";
        public string DisplayName { get; init; } = "";

        // NoIntegration | NotConfigured. Not the mapping's Enabled switch.
        public string ConnectionStatus { get; init; } = "";
    }

    public sealed class CompetitionFeedMappingResponse
    {
        public Guid Id { get; init; }
        public string CompetitionName { get; init; } = "";
        public string Country { get; init; } = "";
        public string? Season { get; init; }
        public string ProviderId { get; init; } = "";
        public string ExternalCompetitionId { get; init; } = "";

        // The owner's switch for this mapping.
        public bool Enabled { get; init; }

        // The provider's side, derived from the server's configuration now. Independent of
        // Enabled: an enabled mapping whose provider has no integration imports nothing.
        public FeedProviderResponse Provider { get; init; } = new();

        public int Version { get; init; }
        public DateTime CreatedUtc { get; init; }
        public DateTime UpdatedUtc { get; init; }
    }

    public sealed class OwnerResponse
    {
        public string Name { get; init; } = "";
    }

    public static class CompetitionFeedMappings
    {
        public static CompetitionFeedMappingDetails ToDetails(this CompetitionFeedMappingRequest r) => new CompetitionFeedMappingDetails
        {
            CompetitionName = r.CompetitionName ?? "",
            Country = r.Country ?? "",
            Season = r.Season,
            ProviderId = r.ProviderId ?? "",
            ExternalCompetitionId = r.ExternalCompetitionId ?? ""
        }.Normalized();

        public static FeedProviderResponse ToResponse(this FeedProvider p) => new()
        {
            Id = p.Id,
            DisplayName = p.DisplayName,
            ConnectionStatus = p.ConnectionStatus.ToString()
        };

        // The provider part comes from the configuration now: a provider removed from it is
        // NotConfigured and has no display name beyond its id.
        public static CompetitionFeedMappingResponse ToResponse(this CompetitionFeedMapping m, IReadOnlyList<FeedProvider> providers)
        {
            var provider = providers.FirstOrDefault(p => p.Id == m.Details.ProviderId);
            return new CompetitionFeedMappingResponse
            {
                Id = m.Id,
                CompetitionName = m.Details.CompetitionName,
                Country = m.Details.Country,
                Season = m.Details.Season,
                ProviderId = m.Details.ProviderId,
                ExternalCompetitionId = m.Details.ExternalCompetitionId,
                Enabled = m.Enabled,
                Provider = provider?.ToResponse() ?? new FeedProviderResponse
                {
                    Id = m.Details.ProviderId,
                    DisplayName = m.Details.ProviderId,
                    ConnectionStatus = ProviderConnectionStatus.NotConfigured.ToString()
                },
                Version = m.Version,
                CreatedUtc = m.CreatedUtc,
                UpdatedUtc = m.UpdatedUtc
            };
        }
    }
}
