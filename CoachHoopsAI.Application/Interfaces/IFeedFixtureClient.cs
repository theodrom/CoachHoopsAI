using CoachHoopsAI.Application.Models;

namespace CoachHoopsAI.Application.Interfaces
{
    // One provider integration (Infrastructure), read-only. It reads its endpoint and
    // credentials from the server's configuration for the given provider id; callers never
    // pass a URL. Every outcome is a FeedFetchStatus - it does not throw for provider
    // failures.
    public interface IFeedFixtureClient
    {
        // The integration name a provider entry selects ("Integration" in configuration).
        string Integration { get; }

        Task<FeedFetch<IReadOnlyList<FeedFixture>>> ListFixturesAsync(
            string providerId, string externalCompetitionId, DateOnly date, CancellationToken cancellationToken = default);

        Task<FeedFetch<FeedFixture>> GetFixtureAsync(
            string providerId, string externalCompetitionId, string fixtureId, CancellationToken cancellationToken = default);
    }
}
