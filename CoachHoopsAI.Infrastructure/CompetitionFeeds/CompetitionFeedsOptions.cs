using CoachHoopsAI.Domain.CompetitionFeeds;
using Microsoft.Extensions.Options;

namespace CoachHoopsAI.Infrastructure.CompetitionFeeds
{
    // "CompetitionFeeds" configuration section. Providers are keyed by their id (the value
    // a mapping stores). Endpoints and credentials stay here, on the server: owners pick a
    // provider by id and never enter a URL.
    //
    //   "CompetitionFeeds": {
    //     "Providers": {
    //       "<provider-id>": { "DisplayName": "...", "BaseUrl": "https://..." }
    //     }
    //   }
    //
    // A provider's credentials will belong in user secrets or the environment, never in
    // appsettings.json, and will be read only by that provider's integration. There is no
    // integration yet, so no credential is read.
    public sealed class CompetitionFeedsOptions
    {
        public const string SectionName = "CompetitionFeeds";

        public Dictionary<string, CompetitionFeedProviderOptions> Providers { get; set; } =
            new(StringComparer.Ordinal);
    }

    public sealed class CompetitionFeedProviderOptions
    {
        public string DisplayName { get; set; } = "";

        // The only host a future integration for this provider may call. Optional until an
        // integration exists; when set it must be an absolute https URL.
        public string? BaseUrl { get; set; }
    }

    // Fails the host's startup on a provider entry that could not be used safely, so a bad
    // id or endpoint is caught when the server starts, not when an owner picks it.
    public sealed class CompetitionFeedsOptionsValidator : IValidateOptions<CompetitionFeedsOptions>
    {
        public ValidateOptionsResult Validate(string? name, CompetitionFeedsOptions options)
        {
            var failures = new List<string>();
            foreach (var (id, provider) in options.Providers)
            {
                if (!CompetitionFeedRules.IsValidProviderId(id))
                    failures.Add($"CompetitionFeeds:Providers: '{id}' is not a valid provider id (lower-case letters, digits and hyphens, at most {CompetitionFeedRules.ProviderIdMaxLength} characters).");

                if (string.IsNullOrWhiteSpace(provider?.DisplayName))
                    failures.Add($"CompetitionFeeds:Providers:{id}:DisplayName is required.");

                if (!string.IsNullOrWhiteSpace(provider?.BaseUrl)
                    && (!Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out var uri)
                        || uri.Scheme != Uri.UriSchemeHttps
                        || !string.IsNullOrEmpty(uri.UserInfo)))
                    failures.Add($"CompetitionFeeds:Providers:{id}:BaseUrl must be an absolute https URL without user info.");
            }

            return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }
    }
}
