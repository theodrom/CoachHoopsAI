using CoachHoopsAI.Application.Models;

namespace CoachHoopsAI.Application.Interfaces
{
    // The feed providers this server is configured for. Providers, their endpoints and
    // credentials live in server configuration only; owners pick from this list and can
    // never add a provider or an endpoint from a form.
    public interface ICompetitionFeedProviderCatalog
    {
        // In display order.
        IReadOnlyList<FeedProvider> Providers { get; }

        // Null when the id is not configured.
        FeedProvider? Find(string providerId);
    }
}
