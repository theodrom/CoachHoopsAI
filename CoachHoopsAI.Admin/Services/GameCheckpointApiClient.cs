using System.Net;
using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

/// <summary>
/// Typed client for <c>/api/game-sessions/{id}/checkpoints</c>. 400 ValidationProblemDetails
/// becomes <see cref="ApiValidationException"/>, 409 ProblemDetails
/// <see cref="ApiConflictException"/>, other failures <see cref="ApiClientException"/>.
/// </summary>
public sealed class GameCheckpointApiClient(HttpClient http) : IGameCheckpointApiClient
{
    private static string BasePath(Guid gameSessionId) => $"api/game-sessions/{gameSessionId}/checkpoints";

    public async Task<IReadOnlyList<GameCheckpointDto>?> ListAsync(Guid gameSessionId, CancellationToken cancellationToken = default)
    {
        try
        {
            var resp = await http.GetAsync(BasePath(gameSessionId), cancellationToken);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return null;

            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadFromJsonAsync<List<GameCheckpointDto>>(cancellationToken) ?? new List<GameCheckpointDto>();
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException(
                $"Failed to load checkpoints from API ({ex.StatusCode?.ToString() ?? "no response"}): {ex.Message}", ex);
        }
    }

    public async Task<GameCheckpointDto> SaveAsync(Guid gameSessionId, GameCheckpointRequestDto request, CancellationToken cancellationToken = default)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.PostAsJsonAsync(BasePath(gameSessionId), request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"Failed to save checkpoint: {ex.Message}", ex);
        }

        return await ApiResponses.ReadOrThrowAsync<GameCheckpointDto>(resp, cancellationToken)
            ?? throw new ApiClientException("API returned no data.");
    }

    public async Task<GameCheckpointDto> CorrectAsync(Guid gameSessionId, Guid checkpointId, GameCheckpointRequestDto request, CancellationToken cancellationToken = default)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.PutAsJsonAsync($"{BasePath(gameSessionId)}/{checkpointId}", request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"Failed to correct checkpoint: {ex.Message}", ex);
        }

        return await ApiResponses.ReadOrThrowAsync<GameCheckpointDto>(resp, cancellationToken)
            ?? throw new ApiClientException("API returned no data.");
    }

    public async Task<GameCheckpointDto> VerifyAsync(Guid gameSessionId, Guid checkpointId, int revision, CancellationToken cancellationToken = default)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.PutAsJsonAsync($"{BasePath(gameSessionId)}/{checkpointId}/verification", new { revision }, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"Failed to verify checkpoint: {ex.Message}", ex);
        }

        return await ApiResponses.ReadOrThrowAsync<GameCheckpointDto>(resp, cancellationToken)
            ?? throw new ApiClientException("API returned no data.");
    }
}

/// <summary>Shared mapping of API error responses to client exceptions.</summary>
internal static class ApiResponses
{
    public static async Task<T?> ReadOrThrowAsync<T>(HttpResponseMessage resp, CancellationToken cancellationToken)
    {
        if (resp.StatusCode == HttpStatusCode.BadRequest)
        {
            var problem = await TryReadAsync<ProblemDto>(resp, cancellationToken);
            if (problem?.Errors is { Count: > 0 })
                throw new ApiValidationException(problem.Errors);
        }

        if (resp.StatusCode == HttpStatusCode.Conflict)
        {
            var problem = await TryReadAsync<ProblemDto>(resp, cancellationToken);
            throw new ApiConflictException(
                problem?.Title ?? "The request conflicts with saved data.",
                problem?.Detail,
                problem?.ExistingCheckpoint,
                problem?.CurrentCheckpoint);
        }

        if (resp.StatusCode == HttpStatusCode.NotFound)
            throw new ApiClientException("Not found - the game or checkpoint no longer exists.");

        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            throw new ApiClientException($"API error: {resp.StatusCode} - {body}");
        }

        return await resp.Content.ReadFromJsonAsync<T>(cancellationToken);
    }

    private static async Task<TBody?> TryReadAsync<TBody>(HttpResponseMessage resp, CancellationToken cancellationToken) where TBody : class
    {
        try
        {
            return await resp.Content.ReadFromJsonAsync<TBody>(cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private sealed class ProblemDto
    {
        public string? Title { get; init; }
        public string? Detail { get; init; }
        public Dictionary<string, string[]>? Errors { get; init; }
        public GameCheckpointDto? ExistingCheckpoint { get; init; }
        public GameCheckpointDto? CurrentCheckpoint { get; init; }
    }
}
