using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Application.Tests.TestDoubles;
using CoachHoopsAI.Domain.CompetitionFeeds;

namespace CoachHoopsAI.Application.Tests.Services;

// Competition feed mappings: provider checked against the server's configuration, one
// mapping per provider competition and season, retries recognised, stale edits and
// switches refused (never replayed), and Enabled kept separate from the connection status.
public class CompetitionFeedMappingServiceTests
{
    private readonly FakeCompetitionFeedMappingRepository _repository = new();
    private readonly FakeCompetitionFeedProviderCatalog _providers = new("sample-feed", "other-feed");
    private readonly CompetitionFeedMappingService _sut;

    public CompetitionFeedMappingServiceTests() => _sut = new CompetitionFeedMappingService(_repository, _providers);

    private static CompetitionFeedMappingDetails Details(
        string name = "National League", string externalId = "NL-123", string? season = "2026-27", string provider = "sample-feed") => new()
    {
        CompetitionName = name,
        Country = "Greece",
        Season = season,
        ProviderId = provider,
        ExternalCompetitionId = externalId
    };

    private async Task<CompetitionFeedMapping> CreatedAsync(CompetitionFeedMappingDetails? details = null, bool enabled = false)
    {
        var result = await _sut.CreateAsync(details ?? Details(), enabled);
        Assert.Equal(CompetitionFeedSaveStatus.Created, result.Status);
        return result.Mapping!;
    }

    [Fact]
    public async Task Create_StoresATrimmedMapping_AtVersion1_DisabledByDefault()
    {
        var result = await _sut.CreateAsync(Details(name: "  National League ", externalId: " NL-123 ", season: "  "), enabled: false);

        Assert.Equal(CompetitionFeedSaveStatus.Created, result.Status);
        var stored = Assert.Single(_repository.Store);
        Assert.Equal("National League", stored.Details.CompetitionName);
        Assert.Equal("NL-123", stored.Details.ExternalCompetitionId);
        Assert.Null(stored.Details.Season);
        Assert.False(stored.Enabled);
        Assert.Equal(1, stored.Version);
        Assert.NotEqual(Guid.Empty, stored.Id);
    }

    [Fact]
    public async Task Create_WithAProviderNotInTheConfiguration_WritesNothing()
    {
        var result = await _sut.CreateAsync(Details(provider: "unknown-feed"), enabled: true);

        Assert.Equal(CompetitionFeedSaveStatus.ProviderNotConfigured, result.Status);
        Assert.Empty(_repository.Store);
    }

    [Fact]
    public async Task Create_RepeatedWithTheSameContent_ReturnsTheStoredMapping_WithoutASecondWrite()
    {
        var first = await CreatedAsync(enabled: true);

        var retry = await _sut.CreateAsync(Details(), enabled: true);

        Assert.Equal(CompetitionFeedSaveStatus.Unchanged, retry.Status);
        Assert.Equal(first.Id, retry.Mapping!.Id);
        Assert.Equal(1, _repository.Writes);
    }

    [Fact]
    public async Task Create_ForAKeyAlreadyMappedDifferently_IsADuplicate_NamingTheStoredMapping()
    {
        var first = await CreatedAsync();

        var result = await _sut.CreateAsync(Details(name: "Another name"), enabled: false);

        Assert.Equal(CompetitionFeedSaveStatus.DuplicateMapping, result.Status);
        Assert.Equal(first.Id, result.Mapping!.Id);
        Assert.Single(_repository.Store);
    }

    [Fact]
    public async Task Create_SameProviderCompetition_ForAnotherSeason_IsANewMapping()
    {
        await CreatedAsync();

        var result = await _sut.CreateAsync(Details(season: "2027-28"), enabled: false);

        Assert.Equal(CompetitionFeedSaveStatus.Created, result.Status);
        Assert.Equal(2, _repository.Store.Count);
    }

    [Fact]
    public async Task Create_LosingARaceToTheSameKey_ReportsTheWinner()
    {
        var winner = new CompetitionFeedMapping { Id = Guid.NewGuid(), Details = Details(name: "Raced in"), Version = 1 };
        _repository.BeforeWrite.Enqueue(() => _repository.Store.Add(winner));

        var result = await _sut.CreateAsync(Details(), enabled: false);

        Assert.Equal(CompetitionFeedSaveStatus.DuplicateMapping, result.Status);
        Assert.Equal(winner.Id, result.Mapping!.Id);
        Assert.Single(_repository.Store);
    }

    [Fact]
    public async Task Update_FromTheCurrentVersion_ReplacesTheDetails_AndKeepsEnabled()
    {
        var created = await CreatedAsync(enabled: true);

        var result = await _sut.UpdateAsync(created.Id, Details(name: "National League A", provider: "other-feed"), expectedVersion: 1);

        Assert.Equal(CompetitionFeedSaveStatus.Updated, result.Status);
        var stored = Assert.Single(_repository.Store);
        Assert.Equal("National League A", stored.Details.CompetitionName);
        Assert.Equal("other-feed", stored.Details.ProviderId);
        Assert.True(stored.Enabled);
        Assert.Equal(2, stored.Version);
        Assert.Equal(created.CreatedUtc, stored.CreatedUtc);
    }

    [Fact]
    public async Task Update_FromAnOlderVersion_IsRefused_AndReturnsTheStoredMapping()
    {
        var created = await CreatedAsync();
        await _sut.UpdateAsync(created.Id, Details(name: "Renamed"), 1);

        var stale = await _sut.UpdateAsync(created.Id, Details(name: "Stale rename"), expectedVersion: 1);

        Assert.Equal(CompetitionFeedSaveStatus.VersionConflict, stale.Status);
        Assert.Equal("Renamed", stale.Mapping!.Details.CompetitionName);
        Assert.Equal("Renamed", _repository.Store.Single().Details.CompetitionName);
    }

    [Fact]
    public async Task Update_LosingARaceAfterItsCheck_IsNeverReplayed()
    {
        var created = await CreatedAsync();
        _repository.BeforeWrite.Enqueue(() =>
            _repository.Store[0] = _repository.Store[0] with { Details = Details(name: "Committed first"), Version = 2 });

        var result = await _sut.UpdateAsync(created.Id, Details(name: "Mine"), expectedVersion: 1);

        Assert.Equal(CompetitionFeedSaveStatus.VersionConflict, result.Status);
        Assert.Equal("Committed first", _repository.Store.Single().Details.CompetitionName);
    }

    [Fact]
    public async Task Update_ThatChangesNothing_IsUnchanged_EvenFromAnOlderVersion()
    {
        var created = await CreatedAsync();
        await _sut.SetEnabledAsync(created.Id, true, 1);

        var result = await _sut.UpdateAsync(created.Id, Details(), expectedVersion: 1);

        Assert.Equal(CompetitionFeedSaveStatus.Unchanged, result.Status);
        Assert.Equal(2, _repository.Store.Single().Version);
    }

    [Fact]
    public async Task Update_OntoAnotherMappingsKey_IsADuplicate()
    {
        var other = await CreatedAsync(Details(externalId: "NL-999"));
        var created = await CreatedAsync();

        var result = await _sut.UpdateAsync(created.Id, Details(externalId: "NL-999"), expectedVersion: 1);

        Assert.Equal(CompetitionFeedSaveStatus.DuplicateMapping, result.Status);
        Assert.Equal(other.Id, result.Mapping!.Id);
    }

    [Fact]
    public async Task Update_ToAProviderNotInTheConfiguration_WritesNothing()
    {
        var created = await CreatedAsync();

        var result = await _sut.UpdateAsync(created.Id, Details(provider: "unknown-feed"), expectedVersion: 1);

        Assert.Equal(CompetitionFeedSaveStatus.ProviderNotConfigured, result.Status);
        Assert.Equal("sample-feed", _repository.Store.Single().Details.ProviderId);
    }

    [Fact]
    public async Task Update_OfAMissingMapping_IsNotFound()
    {
        var result = await _sut.UpdateAsync(Guid.NewGuid(), Details(), 1);
        Assert.Equal(CompetitionFeedSaveStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task SetEnabled_SwitchesOnAndOff_RaisingTheVersionEachTime()
    {
        var created = await CreatedAsync();

        var on = await _sut.SetEnabledAsync(created.Id, true, 1);
        var off = await _sut.SetEnabledAsync(created.Id, false, 2);

        Assert.Equal(CompetitionFeedSaveStatus.Updated, on.Status);
        Assert.True(on.Mapping!.Enabled);
        Assert.Equal(CompetitionFeedSaveStatus.Updated, off.Status);
        Assert.False(_repository.Store.Single().Enabled);
        Assert.Equal(3, _repository.Store.Single().Version);
    }

    [Fact]
    public async Task SetEnabled_AlreadyInThatState_IsUnchanged_WithoutAWrite()
    {
        var created = await CreatedAsync(enabled: true);

        var result = await _sut.SetEnabledAsync(created.Id, true, expectedVersion: 7);

        Assert.Equal(CompetitionFeedSaveStatus.Unchanged, result.Status);
        Assert.Equal(1, _repository.Writes);
    }

    [Fact]
    public async Task SetEnabled_FromAnOlderVersion_IsRefused()
    {
        var created = await CreatedAsync();
        await _sut.UpdateAsync(created.Id, Details(name: "Renamed"), 1);

        var result = await _sut.SetEnabledAsync(created.Id, true, expectedVersion: 1);

        Assert.Equal(CompetitionFeedSaveStatus.VersionConflict, result.Status);
        Assert.False(_repository.Store.Single().Enabled);
    }

    [Fact]
    public async Task AMappingWhoseProviderWasRemoved_CanBeDisabled_ButNotEnabled()
    {
        var enabled = await CreatedAsync(enabled: true);
        var disabled = await CreatedAsync(Details(externalId: "NL-2"));
        _providers.Configured.RemoveAll(p => p.Id == "sample-feed");

        var off = await _sut.SetEnabledAsync(enabled.Id, false, 1);
        var on = await _sut.SetEnabledAsync(disabled.Id, true, 1);

        Assert.Equal(CompetitionFeedSaveStatus.Updated, off.Status);
        Assert.Equal(CompetitionFeedSaveStatus.ProviderNotConfigured, on.Status);
        Assert.False(_repository.Store.Single(m => m.Id == disabled.Id).Enabled);
    }

    [Fact]
    public async Task ConnectionStatus_IsTheProvidersSide_AndDoesNotFollowEnabled()
    {
        var created = await CreatedAsync(enabled: true);

        Assert.True(created.Enabled);
        Assert.Equal(ProviderConnectionStatus.NoIntegration, _sut.ConnectionStatusOf("sample-feed"));
        Assert.Equal(ProviderConnectionStatus.NotConfigured, _sut.ConnectionStatusOf("unknown-feed"));
    }
}
