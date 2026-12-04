using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;

namespace CoachHoopsAI.Application.Tests.TestDoubles;

// In-memory stand-in for the EF repository, including its unique (provider, external id,
// season) index and the conditional update on the expected version.
public class FakeCompetitionFeedMappingRepository : ICompetitionFeedMappingRepository
{
    public List<CompetitionFeedMapping> Store { get; } = new();

    // Runs at the start of the next AddAsync/UpdateAsync, after the service read the data -
    // lets a test commit a concurrent change first. Each hook runs once.
    public Queue<Action> BeforeWrite { get; } = new();

    public int Writes { get; private set; }

    public Task<IReadOnlyList<CompetitionFeedMapping>> ListAsync() =>
        Task.FromResult<IReadOnlyList<CompetitionFeedMapping>>(Store.ToList());

    public Task<CompetitionFeedMapping?> GetAsync(Guid id) => Task.FromResult(Store.SingleOrDefault(m => m.Id == id));

    public Task<CompetitionFeedMapping?> FindByKeyAsync(string providerId, string externalCompetitionId, string? season) =>
        Task.FromResult(Store.SingleOrDefault(m => SameKey(m.Details, providerId, externalCompetitionId, season)));

    public Task<CompetitionFeedWriteStatus> AddAsync(CompetitionFeedMapping mapping)
    {
        if (BeforeWrite.TryDequeue(out var hook)) hook();

        if (Store.Any(m => SameKey(m.Details, mapping.Details.ProviderId, mapping.Details.ExternalCompetitionId, mapping.Details.Season)))
            return Task.FromResult(CompetitionFeedWriteStatus.DuplicateKey);

        Store.Add(mapping);
        Writes++;
        return Task.FromResult(CompetitionFeedWriteStatus.Written);
    }

    public Task<CompetitionFeedWriteStatus> UpdateAsync(CompetitionFeedMapping mapping, int expectedVersion)
    {
        if (BeforeWrite.TryDequeue(out var hook)) hook();

        var index = Store.FindIndex(m => m.Id == mapping.Id && m.Version == expectedVersion);
        if (index < 0)
            return Task.FromResult(CompetitionFeedWriteStatus.VersionChanged);

        if (Store.Any(m => m.Id != mapping.Id && SameKey(m.Details, mapping.Details.ProviderId, mapping.Details.ExternalCompetitionId, mapping.Details.Season)))
            return Task.FromResult(CompetitionFeedWriteStatus.DuplicateKey);

        Store[index] = mapping;
        Writes++;
        return Task.FromResult(CompetitionFeedWriteStatus.Written);
    }

    private static bool SameKey(CompetitionFeedMappingDetails d, string providerId, string externalId, string? season) =>
        d.ProviderId == providerId && d.ExternalCompetitionId == externalId && d.Season == season;
}

// A fixed list of configured providers, all without an integration (as on the server today).
public class FakeCompetitionFeedProviderCatalog(params string[] providerIds) : ICompetitionFeedProviderCatalog
{
    public List<FeedProvider> Configured { get; } =
        providerIds.Select(id => new FeedProvider(id, $"Provider {id}", ProviderConnectionStatus.NoIntegration)).ToList();

    public IReadOnlyList<FeedProvider> Providers => Configured;

    public FeedProvider? Find(string providerId) => Configured.FirstOrDefault(p => p.Id == providerId);
}
