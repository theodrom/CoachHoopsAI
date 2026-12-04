using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.CompetitionFeeds;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Tests.Repositories;

// Competition feed mappings against the real EF model on in-memory SQLite: the unique
// (provider, external id, season) index - with "no season" as one value - and the
// conditional update on the expected version. Every call uses a fresh DbContext.
public sealed class CompetitionFeedMappingRepositoryTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<CoachHoopsAIDbContext> _options;

    public CompetitionFeedMappingRepositoryTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<CoachHoopsAIDbContext>().UseSqlite(_connection).Options;

        using var db = new CoachHoopsAIDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private CompetitionFeedMappingRepository Repository() => new(new CoachHoopsAIDbContext(_options));

    private static CompetitionFeedMapping Mapping(string name = "National League", string externalId = "NL-123", string? season = "2026-27", string country = "Greece") => new()
    {
        Id = Guid.NewGuid(),
        Details = new CompetitionFeedMappingDetails
        {
            CompetitionName = name,
            Country = country,
            Season = season,
            ProviderId = "sample-feed",
            ExternalCompetitionId = externalId
        },
        Version = 1,
        CreatedUtc = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc),
        UpdatedUtc = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc)
    };

    [Fact]
    public async Task Add_RoundTripsEveryField_IncludingANullSeason()
    {
        var mapping = Mapping(season: null) with { Enabled = true };

        Assert.Equal(CompetitionFeedWriteStatus.Written, await Repository().AddAsync(mapping));

        var read = await Repository().GetAsync(mapping.Id);
        Assert.Equal(mapping, read);
        Assert.Equal(DateTimeKind.Utc, read!.UpdatedUtc.Kind);
        Assert.Equal(mapping, await Repository().FindByKeyAsync("sample-feed", "NL-123", null));
        Assert.Null(await Repository().FindByKeyAsync("sample-feed", "NL-123", "2026-27"));
    }

    [Fact]
    public async Task Add_OfAKeyAlreadyStored_IsADuplicate_AlsoWithoutASeason()
    {
        await Repository().AddAsync(Mapping());
        await Repository().AddAsync(Mapping(season: null));

        Assert.Equal(CompetitionFeedWriteStatus.DuplicateKey, await Repository().AddAsync(Mapping(name: "Again")));
        Assert.Equal(CompetitionFeedWriteStatus.DuplicateKey, await Repository().AddAsync(Mapping(name: "Again", season: null)));
        Assert.Equal(CompetitionFeedWriteStatus.Written, await Repository().AddAsync(Mapping(season: "2027-28")));
        Assert.Equal(3, (await Repository().ListAsync()).Count);
    }

    [Fact]
    public async Task Update_WritesOnlyFromTheExpectedVersion()
    {
        var mapping = Mapping();
        await Repository().AddAsync(mapping);
        var v2 = mapping with { Enabled = true, Version = 2, UpdatedUtc = mapping.UpdatedUtc.AddMinutes(1) };

        Assert.Equal(CompetitionFeedWriteStatus.Written, await Repository().UpdateAsync(v2, expectedVersion: 1));
        Assert.Equal(CompetitionFeedWriteStatus.VersionChanged,
            await Repository().UpdateAsync(mapping with { Details = mapping.Details with { CompetitionName = "Stale" }, Version = 2 }, expectedVersion: 1));

        Assert.Equal(v2, await Repository().GetAsync(mapping.Id));
    }

    [Fact]
    public async Task Update_OntoAnotherMappingsKey_IsADuplicate_AndWritesNothing()
    {
        await Repository().AddAsync(Mapping(externalId: "NL-999"));
        var mapping = Mapping();
        await Repository().AddAsync(mapping);

        var status = await Repository().UpdateAsync(
            mapping with { Details = mapping.Details with { ExternalCompetitionId = "NL-999" }, Version = 2 }, expectedVersion: 1);

        Assert.Equal(CompetitionFeedWriteStatus.DuplicateKey, status);
        Assert.Equal(mapping, await Repository().GetAsync(mapping.Id));
    }

    [Fact]
    public async Task List_IsByCountry_ThenCompetition_ThenNewestSeasonFirst()
    {
        await Repository().AddAsync(Mapping(name: "B League", externalId: "B-1", country: "Spain"));
        await Repository().AddAsync(Mapping(name: "A League", externalId: "A-1", season: "2025-26"));
        await Repository().AddAsync(Mapping(name: "A League", externalId: "A-2", season: "2026-27"));

        var list = await Repository().ListAsync();

        Assert.Equal(["A-2", "A-1", "B-1"], list.Select(m => m.Details.ExternalCompetitionId));
    }

    [Fact]
    public async Task Service_OnTheRealModel_RecognisesARetriedAdd_AndADuplicate()
    {
        var providers = new SingleProviderCatalog();
        var details = Mapping().Details;

        var first = await new CompetitionFeedMappingService(Repository(), providers).CreateAsync(details, enabled: false);
        var retry = await new CompetitionFeedMappingService(Repository(), providers).CreateAsync(details, enabled: false);
        var other = await new CompetitionFeedMappingService(Repository(), providers).CreateAsync(details with { CompetitionName = "Other" }, enabled: false);

        Assert.Equal(CompetitionFeedSaveStatus.Created, first.Status);
        Assert.Equal(CompetitionFeedSaveStatus.Unchanged, retry.Status);
        Assert.Equal(CompetitionFeedSaveStatus.DuplicateMapping, other.Status);
        Assert.Single(await Repository().ListAsync());
    }

    private sealed class SingleProviderCatalog : Application.Interfaces.ICompetitionFeedProviderCatalog
    {
        private static readonly FeedProvider Provider = new("sample-feed", "Sample feed", ProviderConnectionStatus.NoIntegration);
        public IReadOnlyList<FeedProvider> Providers => [Provider];
        public FeedProvider? Find(string providerId) => providerId == Provider.Id ? Provider : null;
    }
}
