using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Models
{
    // Result of IGameSessionRepository.UpdateAsync.
    public enum GameSessionWriteStatus
    {
        Updated,
        NotFound,

        // The stored FormatLocked no longer matches the value the caller checked its
        // rule against (a first checkpoint was saved in between). Nothing was written;
        // the caller re-reads and re-checks.
        Conflict
    }

    public enum GameSessionUpdateStatus
    {
        Updated,
        NotFound,

        // The game has checkpoints and the update would change the format's time
        // structure. Nothing was written.
        FormatLocked
    }

    // Session is the updated session for Updated, the unchanged stored session for
    // FormatLocked, and null for NotFound.
    public sealed record GameSessionUpdateResult(GameSessionUpdateStatus Status, GameSession? Session);
}
