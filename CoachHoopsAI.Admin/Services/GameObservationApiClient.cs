using System.Net;
using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

public interface IGameObservationApiClient
{
    /// <returns>Observations oldest first, or null when the game does not exist.</returns>
    Task<IReadOnlyList<GameObservationDto>?> ListAsync(Guid gameSessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds an observation, or - when <see cref="GameObservationRequestDto.OperationId"/> was already stored with
    /// the same content - returns the original one. Either way exactly one observation exists for the submission.
    /// </summary>
    /// <exception cref="ApiValidationException">The API rejected the observation (e.g. empty text).</exception>
    /// <exception cref="ApiConflictException">The operation id was already used for different content; nothing was saved.</exception>
    /// <exception cref="ApiClientException">No usable response: the observation may or may not have been saved.</exception>
    Task<GameObservationDto> AddAsync(Guid gameSessionId, GameObservationRequestDto request, CancellationToken cancellationToken = default);
}

/// <summary>Typed client for the append-only <c>/api/game-sessions/{id}/observations</c> endpoints.</summary>
public sealed class GameObservationApiClient(HttpClient http) : IGameObservationApiClient
{
    private static string BasePath(Guid gameSessionId) => $"api/game-sessions/{gameSessionId}/observations";

    public async Task<IReadOnlyList<GameObservationDto>?> ListAsync(Guid gameSessionId, CancellationToken cancellationToken = default)
    {
        try
        {
            var resp = await http.GetAsync(BasePath(gameSessionId), cancellationToken);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return null;

            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadFromJsonAsync<List<GameObservationDto>>(cancellationToken) ?? new List<GameObservationDto>();
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException(
                $"Failed to load observations from API ({ex.StatusCode?.ToString() ?? "no response"}): {ex.Message}", ex);
        }
    }

    public async Task<GameObservationDto> AddAsync(Guid gameSessionId, GameObservationRequestDto request, CancellationToken cancellationToken = default)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.PostAsJsonAsync(BasePath(gameSessionId), request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"Failed to add observation: {ex.Message}", ex);
        }

        return await ApiResponses.ReadOrThrowAsync<GameObservationDto>(resp, cancellationToken)
            ?? throw new ApiClientException("API returned no data.");
    }
}
