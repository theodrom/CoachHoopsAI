using System.Net;
using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

public interface IStretchReviewApiClient
{
    /// <returns>The game's saved stretch reviews, most recently saved first; null when the game does not exist.</returns>
    Task<IReadOnlyList<StretchReviewListItemDto>?> ListAsync(Guid gameSessionId, CancellationToken cancellationToken = default);

    /// <returns>The pair's saved draft and current evidence (either order); null when the game does not exist, or when
    /// nothing is saved for the pair and a checkpoint of it does not exist.</returns>
    Task<StretchReviewPairDto?> GetPairAsync(Guid gameSessionId, Guid first, Guid second, CancellationToken cancellationToken = default);

    /// <summary>Saves the pair's draft. Every answered outcome is returned - a 409 means nothing was written.</summary>
    /// <exception cref="ApiValidationException">The API rejected the request.</exception>
    /// <exception cref="ApiClientException">No usable response: the save may or may not have been applied. Retry with the
    /// same operation id and content - an applied save is then returned, never written twice.</exception>
    Task<StretchSaveOutcome> SaveAsync(Guid gameSessionId, Guid first, Guid second, StretchReviewSaveRequestDto request,
        CancellationToken cancellationToken = default);
}

/// <summary>Typed client for <c>/api/game-sessions/{id}/stretch-reviews</c>.</summary>
public sealed class StretchReviewApiClient(HttpClient http) : IStretchReviewApiClient
{
    private static string BasePath(Guid gameSessionId) => $"api/game-sessions/{gameSessionId}/stretch-reviews";

    private static string PairPath(Guid gameSessionId, Guid first, Guid second) =>
        $"{BasePath(gameSessionId)}/pair?first={first}&second={second}";

    public async Task<IReadOnlyList<StretchReviewListItemDto>?> ListAsync(Guid gameSessionId, CancellationToken cancellationToken = default)
    {
        try
        {
            var resp = await http.GetAsync(BasePath(gameSessionId), cancellationToken);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return null;

            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadFromJsonAsync<List<StretchReviewListItemDto>>(cancellationToken) ?? new();
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"Failed to load saved stretch reviews ({ex.StatusCode?.ToString() ?? "no response"}): {ex.Message}", ex);
        }
    }

    public async Task<StretchReviewPairDto?> GetPairAsync(Guid gameSessionId, Guid first, Guid second, CancellationToken cancellationToken = default)
    {
        try
        {
            var resp = await http.GetAsync(PairPath(gameSessionId, first, second), cancellationToken);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return null;

            return await ApiResponses.ReadOrThrowAsync<StretchReviewPairDto>(resp, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"Failed to load the stretch review ({ex.StatusCode?.ToString() ?? "no response"}): {ex.Message}", ex);
        }
    }

    public async Task<StretchSaveOutcome> SaveAsync(Guid gameSessionId, Guid first, Guid second, StretchReviewSaveRequestDto request,
        CancellationToken cancellationToken = default)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.PutAsJsonAsync(PairPath(gameSessionId, first, second), request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiClientException($"No response from the API: {ex.Message}", ex);
        }

        if (resp.StatusCode == HttpStatusCode.Conflict)
        {
            ConflictDto? problem;
            try { problem = await resp.Content.ReadFromJsonAsync<ConflictDto>(cancellationToken); }
            catch (System.Text.Json.JsonException) { problem = null; }

            var message = problem is null ? "The save conflicts with saved data." : $"{problem.Title} {problem.Detail}".Trim();
            var kind = problem?.Reason switch
            {
                "DraftConflict" => StretchSaveOutcomeKind.DraftConflict,
                "EvidenceChanged" => StretchSaveOutcomeKind.EvidenceChanged,
                "CheckpointMissing" => StretchSaveOutcomeKind.CheckpointMissing,
                "OperationIdReused" => StretchSaveOutcomeKind.OperationIdReused,
                _ => throw new ApiClientException($"Unexpected conflict from the API: {message}")
            };
            return new StretchSaveOutcome(kind, message, problem!.CurrentDraft, problem.CurrentEvidence, problem.MissingCheckpointIds);
        }

        var draft = await ApiResponses.ReadOrThrowAsync<StretchReviewDraftDto>(resp, cancellationToken)
            ?? throw new ApiClientException("API returned no data.");
        return new StretchSaveOutcome(StretchSaveOutcomeKind.Saved, "Saved.", draft);
    }

    private sealed class ConflictDto
    {
        public string? Title { get; init; }
        public string? Detail { get; init; }
        public string? Reason { get; init; }
        public StretchReviewDraftDto? CurrentDraft { get; init; }
        public StretchEvidenceDto? CurrentEvidence { get; init; }
        public List<Guid>? MissingCheckpointIds { get; init; }
    }
}
