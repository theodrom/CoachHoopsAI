using System.Net;
using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

public interface IGameSummaryApiClient
{
    /// <returns>The game's saved summary and its status now; null when the game does not exist.</returns>
    Task<GameSummaryStateDto?> GetAsync(Guid gameSessionId, CancellationToken cancellationToken = default);

    /// <summary>Creates (no expected version) or refreshes the summary. Every answered outcome is returned - a
    /// conflict means nothing was written.</summary>
    /// <exception cref="ApiValidationException">The API rejected the request.</exception>
    /// <exception cref="ApiClientException">No usable response: the save may or may not have been applied. Retry with
    /// the same operation id - an applied save is then returned, never written twice.</exception>
    Task<GameSummarySaveOutcome> SaveAsync(Guid gameSessionId, GameSummarySaveRequestDto request, CancellationToken cancellationToken = default);
}

public enum GameSummarySaveOutcomeKind
{
    // Created, Updated, AlreadySaved or Unchanged (see Outcome).
    Saved,
    SummaryConflict,
    NoCheckpoints,
    EvidenceKeptChanging,
    NotFound
}

public sealed record GameSummarySaveOutcome(GameSummarySaveOutcomeKind Kind, string Message, string? Outcome = null, GameSummaryDto? Summary = null);

/// <summary>Typed client for <c>/api/game-sessions/{id}/summary</c>.</summary>
public sealed class GameSummaryApiClient(HttpClient http) : IGameSummaryApiClient
{
    private static string Path(Guid gameSessionId) => $"api/game-sessions/{gameSessionId}/summary";

    public async Task<GameSummaryStateDto?> GetAsync(Guid gameSessionId, CancellationToken cancellationToken = default)
    {
        try
        {
            var resp = await http.GetAsync(Path(gameSessionId), cancellationToken);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return null;

            return await ApiResponses.ReadOrThrowAsync<GameSummaryStateDto>(resp, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"Failed to load the game summary ({ex.StatusCode?.ToString() ?? "no response"}): {ex.Message}", ex);
        }
    }

    public async Task<GameSummarySaveOutcome> SaveAsync(Guid gameSessionId, GameSummarySaveRequestDto request, CancellationToken cancellationToken = default)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.PutAsJsonAsync(Path(gameSessionId), request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"No response from the API: {ex.Message}", ex);
        }

        if (resp.StatusCode == HttpStatusCode.NotFound)
            return new GameSummarySaveOutcome(GameSummarySaveOutcomeKind.NotFound, "The game no longer exists.");

        if (resp.StatusCode == HttpStatusCode.Conflict)
        {
            ConflictDto? problem;
            try { problem = await resp.Content.ReadFromJsonAsync<ConflictDto>(cancellationToken); }
            catch (System.Text.Json.JsonException) { problem = null; }

            var message = problem is null ? "The save conflicts with saved data." : $"{problem.Title} {problem.Detail}".Trim();
            var kind = problem?.Reason switch
            {
                "SummaryConflict" => GameSummarySaveOutcomeKind.SummaryConflict,
                "NoCheckpoints" => GameSummarySaveOutcomeKind.NoCheckpoints,
                "EvidenceKeptChanging" => GameSummarySaveOutcomeKind.EvidenceKeptChanging,
                _ => throw new ApiClientException($"Unexpected conflict from the API: {message}")
            };
            return new GameSummarySaveOutcome(kind, message, null, problem!.CurrentSummary);
        }

        var saved = await ApiResponses.ReadOrThrowAsync<SaveResponseDto>(resp, cancellationToken)
            ?? throw new ApiClientException("API returned no data.");
        return new GameSummarySaveOutcome(GameSummarySaveOutcomeKind.Saved, "Saved.", saved.Outcome, saved.Summary);
    }

    private sealed class SaveResponseDto
    {
        public string Outcome { get; init; } = "";
        public GameSummaryDto? Summary { get; init; }
    }

    private sealed class ConflictDto
    {
        public string? Title { get; init; }
        public string? Detail { get; init; }
        public string? Reason { get; init; }
        public GameSummaryDto? CurrentSummary { get; init; }
    }
}
