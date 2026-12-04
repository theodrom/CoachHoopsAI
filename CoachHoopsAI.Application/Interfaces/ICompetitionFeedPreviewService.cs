using CoachHoopsAI.Application.Models;

namespace CoachHoopsAI.Application.Interfaces
{
    // The read-only fixture preview of a mapping's provider competition. Owner access is
    // enforced by the API. Nothing is stored, imported or turned into a checkpoint.
    public interface ICompetitionFeedPreviewService
    {
        Task<FixturePreviewResult<IReadOnlyList<FeedFixture>>> ListFixturesAsync(
            Guid mappingId, DateOnly date, CancellationToken cancellationToken = default);

        Task<FixturePreviewResult<FeedFixture>> GetFixtureAsync(
            Guid mappingId, string fixtureId, CancellationToken cancellationToken = default);
    }
}
