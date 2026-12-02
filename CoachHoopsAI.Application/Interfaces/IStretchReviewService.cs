using CoachHoopsAI.Application.Models;

namespace CoachHoopsAI.Application.Interfaces
{
    // Guided stretch review: one shared saved draft per game and checkpoint pair, with
    // the evidence it was reviewed against derived on the server.
    public interface IStretchReviewService
    {
        // The game's saved drafts with how each one's evidence relates to the data now;
        // null if the game does not exist.
        Task<IReadOnlyList<StretchReviewListItem>?> ListAsync(Guid gameSessionId);

        // The pair's saved draft (in either order) and its current evidence.
        Task<StretchReviewPairResult> GetPairAsync(Guid gameSessionId, Guid firstCheckpointId, Guid secondCheckpointId);

        Task<StretchReviewSaveResult> SaveAsync(Guid gameSessionId, Guid firstCheckpointId, Guid secondCheckpointId, StretchReviewSave save);
    }
}
