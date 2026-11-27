using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameReview;

namespace CoachHoopsAI.Application.Services
{
    // M4C: loads a game and its checkpoints and hands them to GameReviewCalculator.
    // Every number comes from the Domain calculator, using the game's stored format
    // (locked once checkpoints exist) and its stored My-team side. Writes nothing.
    public sealed class GameReviewService(
        IGameSessionRepository sessions,
        IGameCheckpointRepository checkpoints) : IGameReviewService
    {
        public async Task<GameReviewResult?> GetAsync(Guid gameSessionId)
        {
            var session = await sessions.GetByIdAsync(gameSessionId);
            if (session == null)
                return null;

            var saved = await checkpoints.ListAsync(gameSessionId);
            return new GameReviewResult(session, GameReviewCalculator.Timeline(session.Details, saved));
        }

        public async Task<CheckpointComparisonResult> CompareAsync(Guid gameSessionId, Guid firstCheckpointId, Guid secondCheckpointId)
        {
            if (firstCheckpointId == secondCheckpointId)
                return new CheckpointComparisonResult(CheckpointComparisonStatus.SameCheckpoint);

            var session = await sessions.GetByIdAsync(gameSessionId);
            if (session == null)
                return new CheckpointComparisonResult(CheckpointComparisonStatus.SessionNotFound);

            // Scoped to this game: a checkpoint of another game is not found here.
            var first = await checkpoints.GetAsync(gameSessionId, firstCheckpointId);
            var second = await checkpoints.GetAsync(gameSessionId, secondCheckpointId);
            if (first == null || second == null)
                return new CheckpointComparisonResult(CheckpointComparisonStatus.CheckpointNotFound);

            return new CheckpointComparisonResult(
                CheckpointComparisonStatus.Compared,
                session,
                GameReviewCalculator.Compare(session.Details, first, second));
        }
    }
}
