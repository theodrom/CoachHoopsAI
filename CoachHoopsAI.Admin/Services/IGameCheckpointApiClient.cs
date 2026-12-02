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

    /// <summary>Corrects the checkpoint revision named by <see cref="GameCheckpointRequestDto.Revision"/>.</summary>
    /// <exception cref="ApiValidationException">The API rejected the request.</exception>
    /// <exception cref="ApiConflictException">
    /// Another checkpoint holds the target moment (<see cref="ApiConflictException.ExistingCheckpoint"/>), or the
    /// checkpoint was corrected by someone else after that revision - nothing was saved, and
    /// <see cref="ApiConflictException.CurrentCheckpoint"/> holds the current data.
    /// </exception>
    Task<GameCheckpointDto> CorrectAsync(Guid gameSessionId, Guid checkpointId, GameCheckpointRequestDto request, CancellationToken cancellationToken = default);

    /// <summary>Staff verification of the checkpoint's recorded data at <paramref name="revision"/>.</summary>
    /// <exception cref="ApiConflictException">
    /// The checkpoint was corrected after that revision; nothing was verified, and
    /// <see cref="ApiConflictException.CurrentCheckpoint"/> holds the current data.
    /// </exception>
    Task<GameCheckpointDto> VerifyAsync(Guid gameSessionId, Guid checkpointId, int revision, CancellationToken cancellationToken = default);
}
