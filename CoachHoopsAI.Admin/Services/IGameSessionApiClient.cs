using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

public interface IGameSessionApiClient
{
    Task<PagedResultDto<GameSessionDto>> ListAsync(int page, int pageSize, CancellationToken cancellationToken = default);

    /// <returns>null when the game does not exist.</returns>
    Task<GameSessionDto?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <exception cref="ApiValidationException">The API rejected the request.</exception>
    Task<GameSessionDto> CreateAsync(GameSessionRequestDto request, CancellationToken cancellationToken = default);

    /// <returns>null when the game does not exist.</returns>
    /// <exception cref="ApiValidationException">The API rejected the request.</exception>
    /// <exception cref="ApiConflictException">The game has checkpoints and the format's time structure changed.</exception>
    Task<GameSessionDto?> UpdateAsync(Guid id, GameSessionRequestDto request, CancellationToken cancellationToken = default);
}
