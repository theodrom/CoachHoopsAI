using System.Net;
using System.Net.Http.Headers;
using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

public interface ICompetitionFeedsApiClient
{
    /// <summary>Checks the key with the API and, when recognised, signs this circuit's owner in.</summary>
    /// <returns>False when the API does not recognise the key (nothing is kept).</returns>
    Task<bool> SignInAsync(string key, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FeedProviderDto>> ListProvidersAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CompetitionFeedMappingDto>> ListMappingsAsync(CancellationToken cancellationToken = default);

    Task<CompetitionFeedSaveOutcome> CreateAsync(CompetitionFeedMappingRequestDto request, CancellationToken cancellationToken = default);

    Task<CompetitionFeedSaveOutcome> UpdateAsync(Guid id, CompetitionFeedMappingRequestDto request, CancellationToken cancellationToken = default);

    Task<CompetitionFeedSaveOutcome> SetEnabledAsync(Guid id, bool enabled, int expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>Read-only: the provider's fixtures on a date, for the mapping's competition.</summary>
    Task<FixturePreviewOutcome<FeedFixtureListDto>> FindFixturesAsync(Guid mappingId, DateOnly date, CancellationToken cancellationToken = default);

    /// <summary>Read-only: one fixture, as the provider reports it now.</summary>
    Task<FixturePreviewOutcome<FeedFixturePreviewDto>> GetFixtureAsync(Guid mappingId, string fixtureId, CancellationToken cancellationToken = default);
}

public enum FixturePreviewOutcomeKind
{
    Ok,

    // The provider's rate limit applies; RetryAfter says when to ask again.
    RateLimited,

    // The API answered with a reason (no integration, key missing or refused, fixture not
    // found, provider unavailable...). Message is the API's title and detail.
    Refused,

    // Unexpected failure (or no response): Message is generic, never a response body.
    Failed
}

public sealed record FixturePreviewOutcome<T>(FixturePreviewOutcomeKind Kind, string Message, T? Value = default, TimeSpan? RetryAfter = null, string? Reason = null);

public enum CompetitionFeedSaveOutcomeKind
{
    Saved,
    Invalid,
    DuplicateMapping,
    MappingConflict,
    ProviderNotConfigured,
    NotFound
}

/// <param name="Mapping">The saved mapping; for a conflict, the stored mapping the API named.</param>
public sealed record CompetitionFeedSaveOutcome(
    CompetitionFeedSaveOutcomeKind Kind,
    string Message,
    CompetitionFeedMappingDto? Mapping = null,
    IReadOnlyDictionary<string, string[]>? Errors = null);

/// <summary>The API did not recognise this circuit's owner key (missing, wrong, or revoked). The session is signed out.</summary>
public sealed class OwnerAccessDeniedException() : Exception("Owner access was refused. Sign in again with a valid owner key.");

/// <summary>
/// Typed client for <c>/api/owner/...</c>. Sends the circuit's owner key as
/// <c>Authorization: OwnerKey ...</c> from the server; the browser never sees it. A 401
/// signs the session out and throws <see cref="OwnerAccessDeniedException"/>.
/// </summary>
public sealed class CompetitionFeedsApiClient(HttpClient http, OwnerSession session) : ICompetitionFeedsApiClient
{
    private const string BasePath = "api/owner/competition-feeds";

    public async Task<bool> SignInAsync(string key, CancellationToken cancellationToken = default)
    {
        session.SignOut();
        if (string.IsNullOrWhiteSpace(key))
            return false;

        using var request = new HttpRequestMessage(HttpMethod.Get, "api/owner/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("OwnerKey", key.Trim());
        var resp = await SendRawAsync(request, cancellationToken);
        if (resp.StatusCode == HttpStatusCode.Unauthorized)
            return false;

        resp.EnsureSuccessStatusCode();
        var owner = await resp.Content.ReadFromJsonAsync<OwnerDto>(cancellationToken)
            ?? throw new ApiClientException("API returned no data.");
        session.SignIn(owner.Name, key.Trim());
        return true;
    }

    public async Task<IReadOnlyList<FeedProviderDto>> ListProvidersAsync(CancellationToken cancellationToken = default)
    {
        var resp = await SendAsync(HttpMethod.Get, $"{BasePath}/providers", null, cancellationToken);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<List<FeedProviderDto>>(cancellationToken) ?? [];
    }

    public async Task<IReadOnlyList<CompetitionFeedMappingDto>> ListMappingsAsync(CancellationToken cancellationToken = default)
    {
        var resp = await SendAsync(HttpMethod.Get, BasePath, null, cancellationToken);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<List<CompetitionFeedMappingDto>>(cancellationToken) ?? [];
    }

    public async Task<CompetitionFeedSaveOutcome> CreateAsync(CompetitionFeedMappingRequestDto request, CancellationToken cancellationToken = default) =>
        await ReadOutcomeAsync(await SendAsync(HttpMethod.Post, BasePath, request, cancellationToken), cancellationToken);

    public async Task<CompetitionFeedSaveOutcome> UpdateAsync(Guid id, CompetitionFeedMappingRequestDto request, CancellationToken cancellationToken = default) =>
        await ReadOutcomeAsync(await SendAsync(HttpMethod.Put, $"{BasePath}/{id}", request, cancellationToken), cancellationToken);

    public async Task<CompetitionFeedSaveOutcome> SetEnabledAsync(Guid id, bool enabled, int expectedVersion, CancellationToken cancellationToken = default) =>
        await ReadOutcomeAsync(
            await SendAsync(HttpMethod.Put, $"{BasePath}/{id}/enabled", new { enabled, expectedVersion }, cancellationToken),
            cancellationToken);

    public Task<FixturePreviewOutcome<FeedFixtureListDto>> FindFixturesAsync(Guid mappingId, DateOnly date, CancellationToken cancellationToken = default) =>
        ReadPreviewAsync<FeedFixtureListDto>($"{BasePath}/{mappingId}/fixtures?date={date:yyyy-MM-dd}", cancellationToken);

    public Task<FixturePreviewOutcome<FeedFixturePreviewDto>> GetFixtureAsync(Guid mappingId, string fixtureId, CancellationToken cancellationToken = default) =>
        ReadPreviewAsync<FeedFixturePreviewDto>($"{BasePath}/{mappingId}/fixtures/{Uri.EscapeDataString(fixtureId)}", cancellationToken);

    private async Task<FixturePreviewOutcome<T>> ReadPreviewAsync<T>(string path, CancellationToken cancellationToken)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await SendAsync(HttpMethod.Get, path, null, cancellationToken);
        }
        catch (ApiClientException)
        {
            return new(FixturePreviewOutcomeKind.Failed, "No response from the API.");
        }

        using (resp)
        {
            if (resp.IsSuccessStatusCode)
            {
                try
                {
                    var value = await resp.Content.ReadFromJsonAsync<T>(cancellationToken);
                    return value is null
                        ? new(FixturePreviewOutcomeKind.Failed, "The API returned no data.")
                        : new(FixturePreviewOutcomeKind.Ok, "", value);
                }
                catch (System.Text.Json.JsonException)
                {
                    return new(FixturePreviewOutcomeKind.Failed, "The API's answer could not be read.");
                }
            }

            var problem = (int)resp.StatusCode is 404 or 409 or 429 or 502
                ? await TryReadAsync<ProblemDto>(resp, cancellationToken)
                : null;

            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var seconds = problem?.RetryAfterSeconds
                    ?? (resp.Headers.RetryAfter?.Delta is { } d ? (int)Math.Ceiling(d.TotalSeconds) : 60);
                return new(FixturePreviewOutcomeKind.RateLimited, $"{problem?.Title ?? "The provider's rate limit was reached."} {problem?.Detail}".Trim(),
                    default, TimeSpan.FromSeconds(Math.Max(1, seconds)), problem?.Reason);
            }

            if (problem?.Reason is { } reason)
                return new(FixturePreviewOutcomeKind.Refused, $"{problem.Title} {problem.Detail}".Trim(), default, null, reason);

            if (resp.StatusCode == HttpStatusCode.NotFound)
                return new(FixturePreviewOutcomeKind.Refused, "The mapping no longer exists.", default, null, "MappingNotFound");

            // Never the response body (see ReadOutcomeAsync).
            return new(FixturePreviewOutcomeKind.Failed, $"API error: {(int)resp.StatusCode} {resp.ReasonPhrase}.");
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        if (session.Key is not { } key)
            throw new OwnerAccessDeniedException();

        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("OwnerKey", key);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        var resp = await SendRawAsync(request, cancellationToken);
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            session.SignOut();
            throw new OwnerAccessDeniedException();
        }
        return resp;
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"No response from the API: {ex.Message}", ex);
        }
    }

    private static async Task<CompetitionFeedSaveOutcome> ReadOutcomeAsync(HttpResponseMessage resp, CancellationToken cancellationToken)
    {
        switch (resp.StatusCode)
        {
            case HttpStatusCode.OK or HttpStatusCode.Created:
                var saved = await resp.Content.ReadFromJsonAsync<CompetitionFeedMappingDto>(cancellationToken);
                return new(CompetitionFeedSaveOutcomeKind.Saved, "Saved.", saved);

            case HttpStatusCode.NotFound:
                return new(CompetitionFeedSaveOutcomeKind.NotFound, "The mapping no longer exists.");

            case HttpStatusCode.BadRequest:
                var invalid = await TryReadAsync<ProblemDto>(resp, cancellationToken);
                return new(CompetitionFeedSaveOutcomeKind.Invalid, "Check the highlighted fields.", null,
                    invalid?.Errors ?? new Dictionary<string, string[]>());

            case HttpStatusCode.Conflict:
                var problem = await TryReadAsync<ProblemDto>(resp, cancellationToken);
                var message = problem is null ? "The change conflicts with saved data." : $"{problem.Title} {problem.Detail}".Trim();
                var kind = problem?.Reason switch
                {
                    "DuplicateMapping" => CompetitionFeedSaveOutcomeKind.DuplicateMapping,
                    "MappingConflict" => CompetitionFeedSaveOutcomeKind.MappingConflict,
                    "ProviderNotConfigured" => CompetitionFeedSaveOutcomeKind.ProviderNotConfigured,
                    _ => throw new ApiClientException($"Unexpected conflict from the API: {message}")
                };
                return new(kind, message, problem!.ExistingMapping ?? problem.CurrentMapping);

            default:
                // Never the response body: an error page can echo the request, including the
                // owner key's Authorization header, and this message is shown on the page.
                throw new ApiClientException($"API error: {(int)resp.StatusCode} {resp.ReasonPhrase}.");
        }
    }

    private static async Task<T?> TryReadAsync<T>(HttpResponseMessage resp, CancellationToken cancellationToken) where T : class
    {
        try { return await resp.Content.ReadFromJsonAsync<T>(cancellationToken); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private sealed class OwnerDto
    {
        public string Name { get; init; } = "";
    }

    private sealed class ProblemDto
    {
        public string? Title { get; init; }
        public string? Detail { get; init; }
        public string? Reason { get; init; }
        public Dictionary<string, string[]>? Errors { get; init; }
        public CompetitionFeedMappingDto? ExistingMapping { get; init; }
        public CompetitionFeedMappingDto? CurrentMapping { get; init; }
        public int? RetryAfterSeconds { get; init; }
    }
}
