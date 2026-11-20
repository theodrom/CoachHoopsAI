using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

public interface IGameCheckpointApiClient
{
    /// <returns>Checkpoints in game order, or null when the game does not exist.</returns>
    Task<IReadOnlyList<GameCheckpointDto>?> ListAsync(Guid gameSessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves a new checkpoint. Saving the same data again at the same moment returns the
    /// existing checkpoint.
    /// </summary>
    /// <exception cref="ApiValidationException">The API rejected the request.</exception>
    /// <exception cref="ApiConflictException">A different checkpoint holds that moment, or period-end capture is off.</exception>
    Task<GameCheckpointDto> SaveAsync(Guid gameSessionId, GameCheckpointRequestDto request, CancellationToken cancellationToken = default);

    /// <exception cref="ApiValidationException">The API rejected the request.</exception>
    /// <exception cref="ApiConflictException">Another checkpoint holds the target moment.</exception>
    Task<GameCheckpointDto> CorrectAsync(Guid gameSessionId, Guid checkpointId, GameCheckpointRequestDto request, CancellationToken cancellationToken = default);
}
