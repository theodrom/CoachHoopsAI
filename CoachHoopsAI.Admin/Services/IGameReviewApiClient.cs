using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

public interface IGameReviewApiClient
{
    /// <returns>The game and its checkpoint timeline, or null when the game does not exist.</returns>
    Task<GameReviewDto?> GetAsync(Guid gameSessionId, CancellationToken cancellationToken = default);

    /// <summary>Compares two distinct checkpoints, in game order whichever order they are given in.</summary>
    /// <returns>null when the game or either checkpoint does not exist.</returns>
    /// <exception cref="ApiValidationException">The API rejected the request (e.g. the same checkpoint twice).</exception>
    Task<CheckpointComparisonDto?> CompareAsync(Guid gameSessionId, Guid first, Guid second, CancellationToken cancellationToken = default);
}
