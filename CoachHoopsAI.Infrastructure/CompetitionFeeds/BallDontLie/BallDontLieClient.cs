using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoachHoopsAI.Infrastructure.CompetitionFeeds.BallDontLie
{
    // Read-only BALLDONTLIE integration (https://docs.balldontlie.io), used by the fixture
    // preview only. Nothing it returns is stored or imported.
    //
    // - Endpoint: the provider entry's BaseUrl from server configuration, never a value from
    //   a request. Every path is built here from validated parts: the competition's API
    //   prefix, a date, or a numeric game id. Redirects are not followed (see Program.cs), so
    //   the key is only ever sent to the configured host.
    // - Credentials: the provider entry's ApiKey, sent as "Authorization: <key>" (the raw key,
    //   as BALLDONTLIE documents). Never logged, never put in a URL or a result.
    // - Calls used: GET {prefix}games?dates[]=YYYY-MM-DD (fixtures of a day) and
    //   GET {prefix}games/{id} (one fixture). Both are available on BALLDONTLIE's free tier.
    // - HTTP 429: the provider is blocked in FeedRateLimitGate for Retry-After (or 60 s when
    //   none is sent), and no request is sent until that wait is over.
    public sealed partial class BallDontLieClient(
        HttpClient http,
        IOptionsMonitor<CompetitionFeedsOptions> options,
        FeedRateLimitGate gate,
        ILogger<BallDontLieClient> logger) : IFeedFixtureClient
    {
        // External competition ids this integration serves, and their API path prefix.
        private static readonly Dictionary<string, string> Competitions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["nba"] = "v1/"
        };

        public static IReadOnlyCollection<string> SupportedCompetitionIds => Competitions.Keys;

        private static readonly JsonSerializerOptions Json = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
        };

        public string Integration => FeedIntegrations.BallDontLie;

        public async Task<FeedFetch<IReadOnlyList<FeedFixture>>> ListFixturesAsync(
            string providerId, string externalCompetitionId, DateOnly date, CancellationToken cancellationToken = default)
        {
            if (Prepare(providerId, externalCompetitionId) is not { } target)
                return Refusal<IReadOnlyList<FeedFixture>>(providerId, externalCompetitionId);

            var path = $"{target.Prefix}games?dates[]={date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}&per_page=100";
            var (status, retryAfter, body) = await SendAsync(providerId, target, path, cancellationToken);
            if (status != FeedFetchStatus.Ok)
                return FeedFetch<IReadOnlyList<FeedFixture>>.Of(status, retryAfter);

            try
            {
                var page = JsonSerializer.Deserialize<GamesPage>(body!, Json);
                if (page?.Data is null)
                    return Unreadable<IReadOnlyList<FeedFixture>>(providerId);

                var fixtures = page.Data
                    .Select(ToFixture)
                    .OfType<FeedFixture>()
                    .OrderBy(f => f.ScheduledStartUtc ?? DateTime.MaxValue)
                    .ThenBy(f => f.Away.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return new FeedFetch<IReadOnlyList<FeedFixture>>(FeedFetchStatus.Ok, fixtures);
            }
            catch (JsonException)
            {
                return Unreadable<IReadOnlyList<FeedFixture>>(providerId);
            }
        }

        public async Task<FeedFetch<FeedFixture>> GetFixtureAsync(
            string providerId, string externalCompetitionId, string fixtureId, CancellationToken cancellationToken = default)
        {
            if (Prepare(providerId, externalCompetitionId) is not { } target)
                return Refusal<FeedFixture>(providerId, externalCompetitionId);

            // BALLDONTLIE game ids are numbers; anything else cannot be one, so nothing is sent.
            if (!GameIdPattern().IsMatch(fixtureId ?? ""))
                return FeedFetch<FeedFixture>.Of(FeedFetchStatus.NotFound);

            var (status, retryAfter, body) = await SendAsync(providerId, target, $"{target.Prefix}games/{fixtureId}", cancellationToken);
            if (status != FeedFetchStatus.Ok)
                return FeedFetch<FeedFixture>.Of(status, retryAfter);

            try
            {
                var single = JsonSerializer.Deserialize<GameEnvelope>(body!, Json);
                return single?.Data is { } game && ToFixture(game) is { } fixture
                    ? new FeedFetch<FeedFixture>(FeedFetchStatus.Ok, fixture)
                    : Unreadable<FeedFixture>(providerId);
            }
            catch (JsonException)
            {
                return Unreadable<FeedFixture>(providerId);
            }
        }

        private sealed record Target(Uri BaseUri, string ApiKey, string Prefix);

        // Null when the provider has no usable configuration or the competition is not one
        // this integration serves (Refusal says which).
        private Target? Prepare(string providerId, string externalCompetitionId)
        {
            if (!options.CurrentValue.Providers.TryGetValue(providerId, out var provider)
                || string.IsNullOrWhiteSpace(provider.ApiKey)
                || string.IsNullOrWhiteSpace(provider.BaseUrl)
                || !CompetitionFeedsOptionsValidator.IsAllowedBaseUrl(provider.BaseUrl)
                || !Competitions.TryGetValue(externalCompetitionId ?? "", out var prefix))
                return null;

            var baseUrl = provider.BaseUrl.EndsWith('/') ? provider.BaseUrl : provider.BaseUrl + "/";
            return new Target(new Uri(baseUrl, UriKind.Absolute), provider.ApiKey.Trim(), prefix);
        }

        private FeedFetch<T> Refusal<T>(string providerId, string externalCompetitionId)
        {
            var configured = options.CurrentValue.Providers.TryGetValue(providerId, out var provider)
                && !string.IsNullOrWhiteSpace(provider.ApiKey)
                && !string.IsNullOrWhiteSpace(provider.BaseUrl);
            return FeedFetch<T>.Of(!configured
                ? FeedFetchStatus.CredentialsMissing
                : FeedFetchStatus.CompetitionNotSupported);
        }

        private async Task<(FeedFetchStatus Status, TimeSpan? RetryAfter, string? Body)> SendAsync(
            string providerId, Target target, string relativePath, CancellationToken cancellationToken)
        {
            if (gate.Remaining(providerId) is { } waiting)
                return (FeedFetchStatus.RateLimited, waiting, null);

            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(target.BaseUri, relativePath));
            request.Headers.TryAddWithoutValidation("Authorization", target.ApiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(request, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // The exception type only: its message could include request details.
                logger.LogWarning("BALLDONTLIE request for provider {ProviderId} failed: {ErrorType}.", providerId, ex.GetType().Name);
                return (FeedFetchStatus.Unavailable, null, null);
            }

            using (response)
            {
                switch (response.StatusCode)
                {
                    case HttpStatusCode.OK:
                        return (FeedFetchStatus.Ok, null, await response.Content.ReadAsStringAsync(cancellationToken));

                    case HttpStatusCode.NotFound:
                        return (FeedFetchStatus.NotFound, null, null);

                    case HttpStatusCode.TooManyRequests:
                        var wait = gate.Block(providerId, RetryAfter(response));
                        logger.LogWarning("BALLDONTLIE rate limit for provider {ProviderId}: waiting {Seconds} s.", providerId, (int)Math.Ceiling(wait.TotalSeconds));
                        return (FeedFetchStatus.RateLimited, wait, null);

                    case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                        logger.LogWarning("BALLDONTLIE refused the key for provider {ProviderId} ({StatusCode}).", providerId, (int)response.StatusCode);
                        return (FeedFetchStatus.KeyRejected, null, null);

                    default:
                        logger.LogWarning("BALLDONTLIE answered {StatusCode} for provider {ProviderId}.", (int)response.StatusCode, providerId);
                        return (FeedFetchStatus.Unavailable, null, null);
                }
            }
        }

        private FeedFetch<T> Unreadable<T>(string providerId)
        {
            logger.LogWarning("BALLDONTLIE answer for provider {ProviderId} could not be read.", providerId);
            return FeedFetch<T>.Of(FeedFetchStatus.Unavailable);
        }

        private static TimeSpan? RetryAfter(HttpResponseMessage response) => response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - DateTimeOffset.UtcNow,
            _ => null
        };

        // Maps one game; null when it lacks an id or a team (it cannot be shown or followed).
        internal static FeedFixture? ToFixture(GameDto game)
        {
            if (game.Id is not { } id || game.HomeTeam is null || game.VisitorTeam is null)
                return null;

            var status = game.Status?.Trim() ?? "";
            var state = StateOf(game, status);
            var period = game.Period is > 0 ? game.Period : null;

            // Providers report 0-0 before play: a score is only a score once the game started.
            var started = period is not null || state is FeedFixtureState.InProgress or FeedFixtureState.Final;

            return new FeedFixture
            {
                FixtureId = id.ToString(CultureInfo.InvariantCulture),
                Date = DateOnly.TryParseExact(game.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
                ScheduledStartUtc = DateTimeOffset.TryParse(game.Datetime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var start)
                    ? start.UtcDateTime
                    : null,
                Home = Team(game.HomeTeam),
                Away = Team(game.VisitorTeam),
                HomeScore = started ? game.HomeTeamScore : null,
                AwayScore = started ? game.VisitorTeamScore : null,
                Period = period,
                Clock = state == FeedFixtureState.InProgress && game.Time?.Trim() is { } t && ClockPattern().IsMatch(t) ? t : null,
                State = state,
                ProviderStatus = status
            };
        }

        private static FeedFixtureState StateOf(GameDto game, string status) => game.StatusState?.Trim().ToLowerInvariant() switch
        {
            "scheduled" => FeedFixtureState.Scheduled,
            "in_progress" => FeedFixtureState.InProgress,
            "final" => FeedFixtureState.Final,
            "postponed" => FeedFixtureState.Postponed,
            "canceled" or "cancelled" => FeedFixtureState.Canceled,
            "delayed" => FeedFixtureState.Delayed,
            "suspended" => FeedFixtureState.Suspended,
            "abandoned" => FeedFixtureState.Abandoned,
            "unknown" => FeedFixtureState.Unknown,
            // Older answers without status_state: derive it as the docs describe.
            _ when game.Postponed == true => FeedFixtureState.Postponed,
            _ when string.Equals(status, "Final", StringComparison.OrdinalIgnoreCase) => FeedFixtureState.Final,
            _ when game.Period is > 0 => FeedFixtureState.InProgress,
            _ when game.Period == 0 => FeedFixtureState.Scheduled,
            _ => FeedFixtureState.Unknown
        };

        private static FeedTeam Team(TeamDto team)
        {
            var name = !string.IsNullOrWhiteSpace(team.FullName) ? team.FullName.Trim()
                : string.Join(' ', new[] { team.City, team.Name }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
            var abbreviation = team.Abbreviation?.Trim() ?? "";
            return new FeedTeam(name.Length > 0 ? name : abbreviation, abbreviation);
        }

        [GeneratedRegex(@"^\d{1,18}$", RegexOptions.CultureInvariant)]
        private static partial Regex GameIdPattern();

        [GeneratedRegex(@"^\d{1,2}:\d{2}(\.\d+)?$", RegexOptions.CultureInvariant)]
        private static partial Regex ClockPattern();

        internal sealed class GamesPage
        {
            public List<GameDto>? Data { get; set; }
        }

        internal sealed class GameEnvelope
        {
            public GameDto? Data { get; set; }
        }

        internal sealed class GameDto
        {
            public long? Id { get; set; }
            public string? Date { get; set; }
            public string? Datetime { get; set; }
            public string? Status { get; set; }
            public string? StatusState { get; set; }
            public int? Period { get; set; }
            public string? Time { get; set; }
            public bool? Postponed { get; set; }
            public int? HomeTeamScore { get; set; }
            public int? VisitorTeamScore { get; set; }
            public TeamDto? HomeTeam { get; set; }
            public TeamDto? VisitorTeam { get; set; }
        }

        internal sealed class TeamDto
        {
            public string? FullName { get; set; }
            public string? City { get; set; }
            public string? Name { get; set; }
            public string? Abbreviation { get; set; }
        }
    }
}
