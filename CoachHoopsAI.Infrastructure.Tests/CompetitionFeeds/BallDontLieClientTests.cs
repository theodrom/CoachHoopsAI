using System.Net;
using System.Text;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Infrastructure.CompetitionFeeds;
using CoachHoopsAI.Infrastructure.CompetitionFeeds.BallDontLie;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoachHoopsAI.Infrastructure.Tests.CompetitionFeeds;

// The BALLDONTLIE integration against a scripted HttpMessageHandler (no real provider is
// called). Synthetic data and key only. Covers: the requests it builds (configured host,
// raw-key Authorization header, validated path parts), the mapping of scheduled /
// in-progress / halftime / final games (unknown stays null, never 0), HTTP 429 and the
// shared wait, every failure status, and that the key is never logged.
public class BallDontLieClientTests
{
    private const string Key = "synthetic-bdl-key-0123456789";
    private const string Provider = "balldontlie";

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        public Queue<Func<HttpRequestMessage, HttpResponseMessage>> Responses { get; } = new();
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (Responses.Count == 0)
                throw new InvalidOperationException("No response scripted.");
            return Task.FromResult(Responses.Dequeue()(request));
        }

        public void Reply(HttpStatusCode status, string body = "", Action<HttpResponseMessage>? configure = null) =>
            Responses.Enqueue(_ =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                configure?.Invoke(response);
                return response;
            });
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 6, 23, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Monitor(CompetitionFeedsOptions value) : IOptionsMonitor<CompetitionFeedsOptions>
    {
        public CompetitionFeedsOptions CurrentValue => value;
        public CompetitionFeedsOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<CompetitionFeedsOptions, string?> listener) => null;
    }

    private sealed class CapturingLogger : ILogger<BallDontLieClient>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + exception);
    }

    private readonly ScriptedHandler _handler = new();
    private readonly ManualClock _clock = new();
    private readonly CapturingLogger _logger = new();
    private readonly FeedRateLimitGate _gate;

    public BallDontLieClientTests() => _gate = new FeedRateLimitGate(_clock);

    private BallDontLieClient Client(string? apiKey = Key, string baseUrl = "https://api.bdl.example") =>
        new(new HttpClient(_handler), new Monitor(new CompetitionFeedsOptions
        {
            Providers =
            {
                [Provider] = new CompetitionFeedProviderOptions
                {
                    DisplayName = "BALLDONTLIE",
                    BaseUrl = baseUrl,
                    Integration = FeedIntegrations.BallDontLie,
                    ApiKey = apiKey
                }
            }
        }), _gate, _logger);

    private static string Game(long id, string status, string? statusState, int period, string time, int home, int visitor,
        string homeName = "Houston Rockets", string homeAbbr = "HOU", string visitorName = "Phoenix Suns", string visitorAbbr = "PHX") =>
        $$$"""
        {"id":{{{id}}},"date":"2026-12-06","season":2026,"status":"{{{status}}}"{{{(statusState is null ? "" : $",\"status_state\":\"{statusState}\"")}}},
         "period":{{{period}}},"time":"{{{time}}}","postseason":false,"postponed":false,
         "home_team_score":{{{home}}},"visitor_team_score":{{{visitor}}},"datetime":"2026-12-07T01:00:00.000Z",
         "home_team":{"id":11,"city":"Houston","name":"Rockets","full_name":"{{{homeName}}}","abbreviation":"{{{homeAbbr}}}"},
         "visitor_team":{"id":24,"city":"Phoenix","name":"Suns","full_name":"{{{visitorName}}}","abbreviation":"{{{visitorAbbr}}}"}}
        """;

    [Fact]
    public async Task ListFixtures_AsksTheConfiguredHostForTheDate_WithTheRawKey_AndMapsEachState()
    {
        _handler.Reply(HttpStatusCode.OK, $$$"""
            {"data":[
              {{{Game(1001, "Final", "final", 4, "Final", 112, 104, "Boston Celtics", "BOS", "Miami Heat", "MIA")}}},
              {{{Game(1002, "8:00 pm ET", "scheduled", 0, "", 0, 0)}}},
              {{{Game(1003, "3rd Qtr", "in_progress", 3, "5:21", 70, 68, "Denver Nuggets", "DEN", "Utah Jazz", "UTA")}}}
            ],"meta":{"per_page":100}}
            """);

        var result = await Client().ListFixturesAsync(Provider, "nba", new DateOnly(2026, 12, 6));

        var request = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("api.bdl.example", request.RequestUri!.Host);
        Assert.Equal("https", request.RequestUri.Scheme);
        Assert.Equal("/v1/games", request.RequestUri.AbsolutePath);
        Assert.Contains("dates", request.RequestUri.Query);
        Assert.Contains("2026-12-06", request.RequestUri.Query);
        Assert.Equal(Key, string.Join("", request.Headers.GetValues("Authorization")));
        Assert.DoesNotContain(Key, request.RequestUri.ToString());

        Assert.Equal(FeedFetchStatus.Ok, result.Status);
        var fixtures = result.Value!;
        Assert.Equal(3, fixtures.Count);

        var scheduled = fixtures.Single(f => f.FixtureId == "1002");
        Assert.Equal(FeedFixtureState.Scheduled, scheduled.State);
        Assert.Equal("Phoenix Suns", scheduled.Away.Name);
        Assert.Equal("HOU", scheduled.Home.Abbreviation);
        Assert.Null(scheduled.HomeScore);
        Assert.Null(scheduled.AwayScore);
        Assert.Null(scheduled.Period);
        Assert.Null(scheduled.Clock);
        Assert.Equal("8:00 pm ET", scheduled.ProviderStatus);
        Assert.Equal(new DateTime(2026, 12, 7, 1, 0, 0, DateTimeKind.Utc), scheduled.ScheduledStartUtc);
        Assert.Equal(new DateOnly(2026, 12, 6), scheduled.Date);
        Assert.False(scheduled.IsSettled);

        var live = fixtures.Single(f => f.FixtureId == "1003");
        Assert.Equal(FeedFixtureState.InProgress, live.State);
        Assert.Equal((68, 70, 3, "5:21"), (live.AwayScore!.Value, live.HomeScore!.Value, live.Period!.Value, live.Clock));

        var final = fixtures.Single(f => f.FixtureId == "1001");
        Assert.Equal(FeedFixtureState.Final, final.State);
        Assert.Null(final.Clock);
        Assert.Equal((104, 112), (final.AwayScore!.Value, final.HomeScore!.Value));
        Assert.True(final.IsSettled);
    }

    [Fact]
    public async Task GetFixture_FollowsOneGame_ByItsNumericId_AndReadsTheWrappedObject()
    {
        _handler.Reply(HttpStatusCode.OK, "{\"data\":" + Game(1002, "Halftime", "in_progress", 2, "", 55, 51) + "}");

        var result = await Client().GetFixtureAsync(Provider, "NBA", "1002");

        Assert.Equal("/v1/games/1002", Assert.Single(_handler.Requests).RequestUri!.AbsolutePath);
        Assert.Equal(FeedFetchStatus.Ok, result.Status);
        var fixture = result.Value!;
        Assert.Equal(FeedFixtureState.InProgress, fixture.State);
        Assert.Equal("Halftime", fixture.ProviderStatus);
        Assert.Equal(2, fixture.Period);
        Assert.Null(fixture.Clock);
        Assert.Equal((51, 55), (fixture.AwayScore!.Value, fixture.HomeScore!.Value));
    }

    [Fact]
    public async Task WithoutStatusState_TheStateIsDerivedFromStatusAndPeriod()
    {
        _handler.Reply(HttpStatusCode.OK, "{\"data\":" + Game(7, "Final", null, 5, "", 120, 118) + "}");
        _handler.Reply(HttpStatusCode.OK, "{\"data\":" + Game(7, "4th Qtr", null, 4, "0:42.5", 99, 98) + "}");

        var final = (await Client().GetFixtureAsync(Provider, "nba", "7")).Value!;
        var live = (await Client().GetFixtureAsync(Provider, "nba", "7")).Value!;

        Assert.Equal(FeedFixtureState.Final, final.State);
        Assert.Equal(5, final.Period);
        Assert.True(final.IsSettled);
        Assert.Equal(FeedFixtureState.InProgress, live.State);
        Assert.Equal("0:42.5", live.Clock);
    }

    [Fact]
    public async Task Http429_WaitsTheRetryAfter_SendingNothingMeanwhile_ForEveryCaller()
    {
        _handler.Reply(HttpStatusCode.TooManyRequests, "", r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7)));
        _handler.Reply(HttpStatusCode.OK, "{\"data\":" + Game(1002, "1st Qtr", "in_progress", 1, "11:02", 2, 0) + "}");

        var limited = await Client().GetFixtureAsync(Provider, "nba", "1002");
        _clock.Now += TimeSpan.FromSeconds(3);
        var stillWaiting = await Client().ListFixturesAsync(Provider, "nba", new DateOnly(2026, 12, 6));
        _clock.Now += TimeSpan.FromSeconds(5);
        var after = await Client().GetFixtureAsync(Provider, "nba", "1002");

        Assert.Equal(FeedFetchStatus.RateLimited, limited.Status);
        Assert.Equal(TimeSpan.FromSeconds(7), limited.RetryAfter);
        Assert.Equal(FeedFetchStatus.RateLimited, stillWaiting.Status);
        Assert.Equal(TimeSpan.FromSeconds(4), stillWaiting.RetryAfter);
        Assert.Equal(FeedFetchStatus.Ok, after.Status);
        Assert.Equal(2, _handler.Requests.Count);
    }

    [Fact]
    public async Task Http429_WithoutRetryAfter_WaitsTheDefault_AndAnExcessiveOneIsCapped()
    {
        _handler.Reply(HttpStatusCode.TooManyRequests);
        var defaultWait = await Client().GetFixtureAsync(Provider, "nba", "1");
        Assert.Equal(FeedRateLimitGate.DefaultWait, defaultWait.RetryAfter);

        _clock.Now += FeedRateLimitGate.DefaultWait + TimeSpan.FromSeconds(1);
        _handler.Reply(HttpStatusCode.TooManyRequests, "", r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromHours(3)));
        var capped = await Client().GetFixtureAsync(Provider, "nba", "1");
        Assert.Equal(FeedRateLimitGate.MaximumWait, capped.RetryAfter);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, FeedFetchStatus.KeyRejected)]
    [InlineData(HttpStatusCode.Forbidden, FeedFetchStatus.KeyRejected)]
    [InlineData(HttpStatusCode.NotFound, FeedFetchStatus.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError, FeedFetchStatus.Unavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, FeedFetchStatus.Unavailable)]
    [InlineData(HttpStatusCode.Found, FeedFetchStatus.Unavailable)]
    [InlineData(HttpStatusCode.BadRequest, FeedFetchStatus.Unavailable)]
    public async Task ProviderFailures_AreReportedAsStatuses(HttpStatusCode status, FeedFetchStatus expected)
    {
        _handler.Reply(status, "{\"error\":\"echo " + Key + "\"}", r => r.Headers.Location = new Uri("https://elsewhere.example/"));

        var result = await Client().GetFixtureAsync(Provider, "nba", "1");

        Assert.Equal(expected, result.Status);
        Assert.Null(result.Value);
        Assert.Single(_handler.Requests);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"data\":{\"id\":1}}")]
    [InlineData("{\"nothing\":true}")]
    public async Task AnUnreadableAnswer_IsUnavailable(string body)
    {
        _handler.Reply(HttpStatusCode.OK, body);
        Assert.Equal(FeedFetchStatus.Unavailable, (await Client().GetFixtureAsync(Provider, "nba", "1")).Status);
    }

    [Fact]
    public async Task ANetworkFailure_IsUnavailable_AndLoggedWithoutDetails()
    {
        _handler.Responses.Enqueue(_ => throw new HttpRequestException("connect failed to https://api.bdl.example with " + Key));

        var result = await Client().GetFixtureAsync(Provider, "nba", "1");

        Assert.Equal(FeedFetchStatus.Unavailable, result.Status);
        Assert.Contains(_logger.Lines, l => l.Contains("HttpRequestException"));
        Assert.DoesNotContain(_logger.Lines, l => l.Contains(Key));
    }

    // HttpClient reports its own timeout as a TaskCanceledException while the caller's token
    // is still live: that is the provider failing, not the caller cancelling.
    [Fact]
    public async Task ATimeout_IsUnavailable_NotACancellation()
    {
        _handler.Responses.Enqueue(_ => throw new TaskCanceledException("timed out", new TimeoutException()));

        var result = await Client().GetFixtureAsync(Provider, "nba", "1");

        Assert.Equal(FeedFetchStatus.Unavailable, result.Status);
        Assert.Contains(_logger.Lines, l => l.Contains("TaskCanceledException"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task WithoutAKey_NothingIsSent(string? apiKey)
    {
        var result = await Client(apiKey).ListFixturesAsync(Provider, "nba", new DateOnly(2026, 12, 6));

        Assert.Equal(FeedFetchStatus.CredentialsMissing, result.Status);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task AnUnsupportedCompetition_SendsNothing()
    {
        var result = await Client().ListFixturesAsync(Provider, "wnba", new DateOnly(2026, 12, 6));

        Assert.Equal(FeedFetchStatus.CompetitionNotSupported, result.Status);
        Assert.Empty(_handler.Requests);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1/../../admin")]
    [InlineData("1?x=1")]
    [InlineData("")]
    public async Task AFixtureIdThatIsNotAGameNumber_SendsNothing(string fixtureId)
    {
        var result = await Client().GetFixtureAsync(Provider, "nba", fixtureId);

        Assert.Equal(FeedFetchStatus.NotFound, result.Status);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task AnUnknownProvider_SendsNothing()
    {
        var result = await Client().GetFixtureAsync("other-feed", "nba", "1");

        Assert.Equal(FeedFetchStatus.CredentialsMissing, result.Status);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task TheKeyIsNeverLogged_AcrossOutcomes()
    {
        _handler.Reply(HttpStatusCode.Unauthorized);
        _handler.Reply(HttpStatusCode.InternalServerError, Key);
        _handler.Reply(HttpStatusCode.OK, "not json " + Key);
        _handler.Reply(HttpStatusCode.TooManyRequests);

        for (var i = 0; i < 4; i++)
            await Client().GetFixtureAsync(Provider, "nba", "1");

        Assert.NotEmpty(_logger.Lines);
        Assert.DoesNotContain(_logger.Lines, l => l.Contains(Key));
    }
}
