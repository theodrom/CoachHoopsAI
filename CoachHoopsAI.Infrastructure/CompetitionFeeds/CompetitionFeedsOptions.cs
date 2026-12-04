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
    //       "<provider-id>": { "DisplayName": "...", "BaseUrl": "https://...", "Integration": "BallDontLie" }
    //     }
    //   }
    //
    // A provider's ApiKey belongs in user secrets or the environment, never in
    // appsettings.json. Only that provider's integration reads it, and only to send it to
    // the provider's BaseUrl.
    public sealed class CompetitionFeedsOptions
    {
        public const string SectionName = "CompetitionFeeds";

        public Dictionary<string, CompetitionFeedProviderOptions> Providers { get; set; } =
            new(StringComparer.Ordinal);
    }

    public sealed class CompetitionFeedProviderOptions
    {
        public string DisplayName { get; set; } = "";

        // The only host this provider's integration may call. Required with an Integration;
        // an absolute https URL (plain http only on a loopback host, for local stubs).
        public string? BaseUrl { get; set; }

        // The integration code that serves this provider (FeedIntegrations.Names), or none.
        public string? Integration { get; set; }

        // The provider's credential. Never returned by any API, never logged, never put in
        // a URL. Set it in user secrets or the environment only.
        public string? ApiKey { get; set; }
    }

    // The integrations this server has code for.
    public static class FeedIntegrations
    {
        public const string BallDontLie = "BallDontLie";

        public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal) { BallDontLie };
    }

    // Fails the host's startup on a provider entry that could not be used safely, so a bad
    // id, endpoint or integration name is caught when the server starts, not when an owner
    // picks it.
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

                if (!string.IsNullOrWhiteSpace(provider?.BaseUrl) && !IsAllowedBaseUrl(provider.BaseUrl))
                    failures.Add($"CompetitionFeeds:Providers:{id}:BaseUrl must be an absolute https URL without user info (http only on a loopback host).");

                if (!string.IsNullOrWhiteSpace(provider?.Integration))
                {
                    if (!FeedIntegrations.Names.Contains(provider.Integration))
                        failures.Add($"CompetitionFeeds:Providers:{id}:Integration '{provider.Integration}' is not an integration this server has ({string.Join(", ", FeedIntegrations.Names)}).");
                    if (string.IsNullOrWhiteSpace(provider.BaseUrl))
                        failures.Add($"CompetitionFeeds:Providers:{id}:BaseUrl is required with an Integration.");
                }
            }

            return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }

        public static bool IsAllowedBaseUrl(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && string.IsNullOrEmpty(uri.UserInfo)
            && string.IsNullOrEmpty(uri.Query)
            && string.IsNullOrEmpty(uri.Fragment)
            && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));
    }
}
