using CoachHoopsAI.Application.Models;

namespace CoachHoopsAI.Application.Interfaces
{
    public interface IGameSummaryService
    {
        // Null when the game does not exist.
        Task<GameSummaryState?> GetAsync(Guid gameSessionId);

        // Creates the game's summary (expectedVersion null) or refreshes it
        // (expectedVersion = the version the coach saw). The summary is always written
        // from the stored data; nothing is taken from the client but the operation id and
        // the expected version.
        Task<GameSummarySaveResult> SaveAsync(Guid gameSessionId, Guid operationId, int? expectedVersion);
    }
}
