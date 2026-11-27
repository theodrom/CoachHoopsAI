using System.Net;
using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

/// <summary>Typed client for the read-only <c>/api/game-sessions/{id}/review</c> endpoints (M4C).</summary>
public sealed class GameReviewApiClient(HttpClient http) : IGameReviewApiClient
{
    private static string BasePath(Guid gameSessionId) => $"api/game-sessions/{gameSessionId}/review";

    public async Task<GameReviewDto?> GetAsync(Guid gameSessionId, CancellationToken cancellationToken = default)
    {
        try
        {
            var resp = await http.GetAsync(BasePath(gameSessionId), cancellationToken);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return null;

            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadFromJsonAsync<GameReviewDto>(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException(
                $"Failed to load the game review from API ({ex.StatusCode?.ToString() ?? "no response"}): {ex.Message}", ex);
        }
    }

    public async Task<CheckpointComparisonDto?> CompareAsync(Guid gameSessionId, Guid first, Guid second, CancellationToken cancellationToken = default)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.GetAsync($"{BasePath(gameSessionId)}/comparison?first={first}&second={second}", cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"Failed to compare checkpoints: {ex.Message}", ex);
        }

        if (resp.StatusCode == HttpStatusCode.NotFound)
            return null;

        return await ApiResponses.ReadOrThrowAsync<CheckpointComparisonDto>(resp, cancellationToken);
    }
}
