using System.Net;
using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

/// <summary>
/// Typed client for <c>CoachHoopsAI.Api</c>'s <c>/api/game-sessions</c> endpoints.
/// A 400 ValidationProblemDetails response is surfaced as <see cref="ApiValidationException"/>
/// (with its field errors) so the form can show them; other failures as
/// <see cref="ApiClientException"/>.
/// </summary>
public sealed class GameSessionApiClient(HttpClient http) : IGameSessionApiClient
{
    private const string BasePath = "api/game-sessions";

    public async Task<PagedResultDto<GameSessionDto>> ListAsync(int page, int pageSize, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await http.GetFromJsonAsync<PagedResultDto<GameSessionDto>>(
                $"{BasePath}?page={page}&pageSize={pageSize}", cancellationToken);
            return result ?? new PagedResultDto<GameSessionDto>();
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException(
                $"Failed to load games from API ({ex.StatusCode?.ToString() ?? "no response"}): {ex.Message}", ex);
        }
    }

    public async Task<GameSessionDto?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var resp = await http.GetAsync($"{BasePath}/{id}", cancellationToken);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return null;

            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadFromJsonAsync<GameSessionDto>(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException(
                $"Failed to load game {id} from API ({ex.StatusCode?.ToString() ?? "no response"}): {ex.Message}", ex);
        }
    }

    public async Task<GameSessionDto> CreateAsync(GameSessionRequestDto request, CancellationToken cancellationToken = default)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.PostAsJsonAsync(BasePath, request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"Failed to create game: {ex.Message}", ex);
        }

        return await ReadSessionOrThrowAsync(resp, cancellationToken)
            ?? throw new ApiClientException("API returned no data.");
    }

    public async Task<GameSessionDto?> UpdateAsync(Guid id, GameSessionRequestDto request, CancellationToken cancellationToken = default)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.PutAsJsonAsync($"{BasePath}/{id}", request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"Failed to save game: {ex.Message}", ex);
        }

        if (resp.StatusCode == HttpStatusCode.NotFound)
            return null;

        return await ReadSessionOrThrowAsync(resp, cancellationToken);
    }

    private static async Task<GameSessionDto?> ReadSessionOrThrowAsync(HttpResponseMessage resp, CancellationToken cancellationToken)
    {
        if (resp.StatusCode == HttpStatusCode.BadRequest)
        {
            ValidationProblemDto? problem = null;
            try
            {
                problem = await resp.Content.ReadFromJsonAsync<ValidationProblemDto>(cancellationToken);
            }
            catch (System.Text.Json.JsonException)
            {
                // Not a ValidationProblemDetails body; fall through to the generic error.
            }

            if (problem?.Errors is { Count: > 0 })
                throw new ApiValidationException(problem.Errors);
        }

        if (resp.StatusCode == HttpStatusCode.Conflict)
        {
            // M4B: e.g. a format change on a game that already has checkpoints.
            return await ApiResponses.ReadOrThrowAsync<GameSessionDto>(resp, cancellationToken);
        }

        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            throw new ApiClientException($"API error: {resp.StatusCode} - {body}");
        }

        return await resp.Content.ReadFromJsonAsync<GameSessionDto>(cancellationToken);
    }

    private sealed class ValidationProblemDto
    {
        public Dictionary<string, string[]>? Errors { get; init; }
    }
}

/// <summary>The API rejected a request with field-level validation errors.</summary>
public sealed class ApiValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("The API rejected the request: " + string.Join(" ", errors.SelectMany(e => e.Value)))
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}
