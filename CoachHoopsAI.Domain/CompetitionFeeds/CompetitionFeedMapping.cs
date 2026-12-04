using System.Text.RegularExpressions;

namespace CoachHoopsAI.Domain.CompetitionFeeds
{
    // What an app owner records to map one competition to one feed provider's competition:
    // the competition as the app shows it (name, country, season when the provider's id is
    // per season) and where the provider knows it (a provider id from the server's
    // configuration and the provider's own external competition id).
    //
    // A mapping holds identifiers only - never a URL, host, or credential. Endpoints and
    // credentials belong to the provider's server-side configuration, so nothing entered
    // here can make the server contact another host.
    public sealed record CompetitionFeedMappingDetails
    {
        public required string CompetitionName { get; init; }
        public required string Country { get; init; }

        // Null when the provider's competition id does not depend on the season.
        public string? Season { get; init; }

        public required string ProviderId { get; init; }
        public required string ExternalCompetitionId { get; init; }

        // Trims every value and turns a blank season into null, so equal input compares
        // equal (a repeated add or an unchanged edit is recognised as such).
        public CompetitionFeedMappingDetails Normalized() => this with
        {
            CompetitionName = CompetitionName.Trim(),
            Country = Country.Trim(),
            Season = string.IsNullOrWhiteSpace(Season) ? null : Season.Trim(),
            ProviderId = ProviderId.Trim(),
            ExternalCompetitionId = ExternalCompetitionId.Trim()
        };
    }

    // One stored mapping. Enabled is the owner's switch for this competition only; it says
    // nothing about whether the provider can be reached (ProviderConnectionStatus). Version
    // starts at 1 and increases with every write, so an edit or a switch made from an older
    // view is refused instead of overwriting a newer change.
    public sealed record CompetitionFeedMapping
    {
        public const int FirstVersion = 1;

        public required Guid Id { get; init; }
        public required CompetitionFeedMappingDetails Details { get; init; }
        public bool Enabled { get; init; }
        public int Version { get; init; } = FirstVersion;
        public DateTime CreatedUtc { get; init; }
        public DateTime UpdatedUtc { get; init; }
    }

    // The provider's side, derived on the server on every read and never stored with a
    // mapping. Distinct from CompetitionFeedMapping.Enabled: an enabled mapping whose
    // provider has no integration imports nothing.
    public enum ProviderConnectionStatus
    {
        // The provider is in the server's configuration, but this server has no
        // integration code for it, so it is never contacted.
        NoIntegration,

        // The mapping names a provider that is not in the server's configuration (it was
        // removed or renamed there).
        NotConfigured,

        // The provider has integration code, but its credentials are not configured on the
        // server, so it is never contacted.
        CredentialsMissing,

        // The provider has integration code and credentials on the server. It is contacted
        // only on an owner's request (the read-only fixture preview). "Ready" says nothing
        // about whether the provider answers; each preview reports that.
        Ready
    }

    public static partial class CompetitionFeedRules
    {
        public const int CompetitionNameMaxLength = 120;
        public const int CountryMaxLength = 80;
        public const int SeasonMaxLength = 20;
        public const int ProviderIdMaxLength = 50;
        public const int ExternalCompetitionIdMaxLength = 100;

        // Lower-case letters, digits and hyphens, starting with a letter or digit.
        public static bool IsValidProviderId(string? value) =>
            value is { Length: > 0 and <= ProviderIdMaxLength } && ProviderIdPattern().IsMatch(value);

        // Letters, digits and . _ : - only, starting with a letter or digit. No slash, space,
        // '?', '#', '%' or '@', so an external id can never change the path, query or host of
        // a request a future integration builds from it (which must still escape it).
        public static bool IsValidExternalCompetitionId(string? value) =>
            value is { Length: > 0 and <= ExternalCompetitionIdMaxLength } && ExternalIdPattern().IsMatch(value);

        // A provider's fixture (game) id, as passed to the fixture preview: the same
        // identifier rule as an external competition id.
        public static bool IsValidFixtureId(string? value) => IsValidExternalCompetitionId(value);

        [GeneratedRegex("^[a-z0-9][a-z0-9-]*$", RegexOptions.CultureInvariant)]
        private static partial Regex ProviderIdPattern();

        [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:-]*$", RegexOptions.CultureInvariant)]
        private static partial Regex ExternalIdPattern();
    }
}
