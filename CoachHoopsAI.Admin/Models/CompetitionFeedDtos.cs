namespace CoachHoopsAI.Admin.Models;

// Competition feeds (/api/owner/competition-feeds), owner back office. The API derives
// each provider's connection status from the server's configuration; Admin only shows it.

/// <summary>Mirrors <c>FeedProviderResponse</c>.</summary>
public sealed class FeedProviderDto
{
    public const string NoIntegration = "NoIntegration";
    public const string NotConfigured = "NotConfigured";

    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string ConnectionStatus { get; init; } = "";
}

/// <summary>Mirrors <c>CompetitionFeedMappingResponse</c>.</summary>
public sealed class CompetitionFeedMappingDto
{
    public Guid Id { get; init; }
    public string CompetitionName { get; init; } = "";
    public string Country { get; init; } = "";
    public string? Season { get; init; }
    public string ProviderId { get; init; } = "";
    public string ExternalCompetitionId { get; init; } = "";
    public bool Enabled { get; init; }
    public FeedProviderDto Provider { get; init; } = new();
    public int Version { get; init; }
    public DateTime CreatedUtc { get; init; }
    public DateTime UpdatedUtc { get; init; }
}

/// <summary>Body of POST (create) and PUT (edit) <c>/api/owner/competition-feeds</c>.</summary>
public sealed class CompetitionFeedMappingRequestDto
{
    public string? CompetitionName { get; init; }
    public string? Country { get; init; }
    public string? Season { get; init; }
    public string? ProviderId { get; init; }
    public string? ExternalCompetitionId { get; init; }
    public bool Enabled { get; init; }
    public int? ExpectedVersion { get; init; }
}

/// <summary>The add/edit form. Every value is sent as typed; the API validates and trims.</summary>
public sealed class CompetitionFeedFormModel
{
    public string CompetitionName { get; set; } = "";
    public string Country { get; set; } = "";
    public string Season { get; set; } = "";
    public string ProviderId { get; set; } = "";
    public string ExternalCompetitionId { get; set; } = "";
    public bool Enabled { get; set; }

    public static CompetitionFeedFormModel From(CompetitionFeedMappingDto m) => new()
    {
        CompetitionName = m.CompetitionName,
        Country = m.Country,
        Season = m.Season ?? "",
        ProviderId = m.ProviderId,
        ExternalCompetitionId = m.ExternalCompetitionId,
        Enabled = m.Enabled
    };

    public CompetitionFeedMappingRequestDto ToRequest(int? expectedVersion) => new()
    {
        CompetitionName = CompetitionName,
        Country = Country,
        Season = string.IsNullOrWhiteSpace(Season) ? null : Season,
        ProviderId = ProviderId,
        ExternalCompetitionId = ExternalCompetitionId,
        Enabled = Enabled,
        ExpectedVersion = expectedVersion
    };
}

public static class CompetitionFeedText
{
    /// <summary>The provider's side, worded so it cannot be read as the mapping's own switch.</summary>
    public static string ConnectionStatus(string status) => status switch
    {
        FeedProviderDto.NoIntegration => "Not connected: no integration for this provider yet",
        FeedProviderDto.NotConfigured => "Provider not configured on the server",
        _ => status
    };
}
