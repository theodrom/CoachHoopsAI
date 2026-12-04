namespace CoachHoopsAI.Admin.Models;

// Competition feeds (/api/owner/competition-feeds), owner back office. The API derives
// each provider's connection status from the server's configuration; Admin only shows it.

/// <summary>Mirrors <c>FeedProviderResponse</c>.</summary>
public sealed class FeedProviderDto
{
    public const string NoIntegration = "NoIntegration";
    public const string NotConfigured = "NotConfigured";
    public const string CredentialsMissing = "CredentialsMissing";
    public const string Ready = "Ready";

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
    /// <summary>"Q3", "OT1", or "-" before play.</summary>
    public static string Quarter(FeedFixtureDto f) => f.PeriodLabel ?? "-";

    /// <summary>A score, or "-" when the provider gives none (before play) - never 0 for unknown.</summary>
    public static string Score(int? score) => score?.ToString() ?? "-";

    public static string Utc(DateTime? utc) => utc is { } t ? t.ToString("yyyy-MM-dd HH:mm:ss") + " UTC" : "-";

    /// <summary>
    /// The match status. Before play some providers (BALLDONTLIE) put the start time in their
    /// status field, so a scheduled fixture reads "Scheduled, starts ..." instead; otherwise the
    /// provider's own wording ("1st Qtr", "Halftime", "Final"), or the state when it sent none.
    /// </summary>
    public static string Status(FeedFixtureDto f) => f.State switch
    {
        FeedFixtureDto.Scheduled => f.ScheduledStartUtc is { } start
            ? $"Scheduled, starts {start:yyyy-MM-dd HH:mm} UTC"
            : "Scheduled",
        _ => string.IsNullOrWhiteSpace(f.ProviderStatus) ? f.State : f.ProviderStatus
    };

    /// <summary>The provider's side, worded so it cannot be read as the mapping's own switch.</summary>
    public static string ConnectionStatus(string status) => status switch
    {
        FeedProviderDto.NoIntegration => "Not connected: no integration for this provider yet",
        FeedProviderDto.NotConfigured => "Provider not configured on the server",
        FeedProviderDto.CredentialsMissing => "Not connected: API key missing on the server",
        FeedProviderDto.Ready => "Ready: integration and key configured on the server",
        _ => status
    };
}

/// <summary>Mirrors <c>FeedFixtureResponse</c>: a provider's fixture, read-only. Null means not available, never 0.</summary>
public sealed class FeedFixtureDto
{
    public const string Scheduled = "Scheduled";
    public const string InProgress = "InProgress";
    public const string Final = "Final";

    public string FixtureId { get; init; } = "";
    public DateOnly? Date { get; init; }
    public DateTime? ScheduledStartUtc { get; init; }
    public FeedTeamDto Home { get; init; } = new();
    public FeedTeamDto Away { get; init; } = new();
    public int? HomeScore { get; init; }
    public int? AwayScore { get; init; }
    public int? Period { get; init; }
    public string? PeriodLabel { get; init; }
    public string? Clock { get; init; }
    public string State { get; init; } = "";
    public string ProviderStatus { get; init; } = "";
    public bool IsSettled { get; init; }
}

public sealed class FeedTeamDto
{
    public string Name { get; init; } = "";
    public string Abbreviation { get; init; } = "";
}

public sealed class FeedFixtureListDto
{
    public DateOnly Date { get; init; }
    public DateTime RetrievedUtc { get; init; }
    public List<FeedFixtureDto> Fixtures { get; init; } = new();
}

public sealed class FeedFixturePreviewDto
{
    public DateTime RetrievedUtc { get; init; }
    public FeedFixtureDto Fixture { get; init; } = new();
}
