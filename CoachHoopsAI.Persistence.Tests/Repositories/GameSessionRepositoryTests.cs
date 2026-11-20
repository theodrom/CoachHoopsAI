using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Persistence.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Tests.Repositories;

// Exercises the real EF Core model and GameSessionRepository against an in-memory
// SQLite database (schema from EnsureCreated, not the SQL Server migrations). Every
// read uses a fresh DbContext so values genuinely round-trip through the database
// rather than coming back from the change tracker.
public sealed class GameSessionRepositoryTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<CoachHoopsAIDbContext> _options;

    public GameSessionRepositoryTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<CoachHoopsAIDbContext>().UseSqlite(_connection).Options;

        using var db = new CoachHoopsAIDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private CoachHoopsAIDbContext NewContext() => new(_options);

    private GameSessionRepository NewRepository() => new(NewContext());

    private static GameSessionDetails MinimalDetails(TeamSide myTeam = TeamSide.Home) => new()
    {
        HomeTeamName = "Falcons",
        AwayTeamName = "Hawks",
        MyTeam = myTeam,
        GameDate = new DateOnly(2026, 11, 20),
        GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
    };

    private static GameSession NewSession(GameSessionDetails details, DateTime? createdUtc = null)
    {
        var now = createdUtc ?? new DateTime(2026, 11, 20, 18, 0, 0, DateTimeKind.Utc);
        return new GameSession { Id = Guid.NewGuid(), CreatedUtc = now, UpdatedUtc = now, Details = details };
    }

    [Fact]
    public async Task AddThenGet_MinimalSession_RoundTripsRequiredFields()
    {
        var session = NewSession(MinimalDetails());
        await NewRepository().AddAsync(session);

        var loaded = await NewRepository().GetByIdAsync(session.Id);

        Assert.NotNull(loaded);
        Assert.Equal(session.Id, loaded!.Id);
        Assert.Equal("Falcons", loaded.Details.HomeTeamName);
        Assert.Equal("Hawks", loaded.Details.AwayTeamName);
        Assert.Equal(TeamSide.Home, loaded.Details.MyTeam);
        Assert.Equal(new DateOnly(2026, 11, 20), loaded.Details.GameDate);
        Assert.Equal(4, loaded.Details.GameFormat.RegulationPeriods);
        Assert.Equal(10, loaded.Details.GameFormat.RegulationPeriodMinutes);
        Assert.Equal(5, loaded.Details.GameFormat.OvertimePeriodMinutes);
        Assert.Null(loaded.Details.GameFormat.Name);
        Assert.Null(loaded.Details.Competition);
        Assert.Null(loaded.Details.Season);
        Assert.Null(loaded.Details.VenueName);
        Assert.Null(loaded.Details.City);
        Assert.Equal(NeutralSiteStatus.Unknown, loaded.Details.NeutralSite);
        Assert.Empty(loaded.Details.Officials);
    }

    [Fact]
    public async Task GetById_UnknownId_ReturnsNull()
    {
        Assert.Null(await NewRepository().GetByIdAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Add_TwoSessionsWithSameTeamsAndDate_AreStoredSeparately()
    {
        var first = NewSession(MinimalDetails());
        var second = NewSession(MinimalDetails());
        await NewRepository().AddAsync(first);
        await NewRepository().AddAsync(second);

        var list = await NewRepository().ListAsync(1, 20);

        Assert.Equal(2, list.Total);
        Assert.Contains(list.Items, s => s.Id == first.Id);
        Assert.Contains(list.Items, s => s.Id == second.Id);
    }

    [Fact]
    public async Task Update_AddingOptionalMetadataLater_PreservesIdAndCreatedUtc()
    {
        var session = NewSession(MinimalDetails());
        await NewRepository().AddAsync(session);

        var later = session.CreatedUtc.AddHours(2);
        var updated = session with
        {
            UpdatedUtc = later,
            Details = MinimalDetails() with
            {
                Competition = "Division 1",
                Season = "2026/2027",
                VenueName = "Main Arena",
                City = "Stockholm",
                NeutralSite = NeutralSiteStatus.No,
                Officials = new[] { "A. Ref", "B. Ref", "C. Ref" },
                GameFormat = MinimalDetails().GameFormat with { Name = "FIBA" }
            }
        };

        Assert.Equal(GameSessionWriteStatus.Updated, await NewRepository().UpdateAsync(updated));

        var loaded = await NewRepository().GetByIdAsync(session.Id);
        Assert.Equal(session.Id, loaded!.Id);
        Assert.Equal(session.CreatedUtc, loaded.CreatedUtc);
        Assert.Equal(later, loaded.UpdatedUtc);
        Assert.Equal(DateTimeKind.Utc, loaded.CreatedUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, loaded.UpdatedUtc.Kind);
        Assert.Equal("Division 1", loaded.Details.Competition);
        Assert.Equal("2026/2027", loaded.Details.Season);
        Assert.Equal("Main Arena", loaded.Details.VenueName);
        Assert.Equal("Stockholm", loaded.Details.City);
        Assert.Equal("FIBA", loaded.Details.GameFormat.Name);
        Assert.Equal(new[] { "A. Ref", "B. Ref", "C. Ref" }, loaded.Details.Officials);
    }

    [Fact]
    public async Task Update_UnknownId_ReturnsNotFound()
    {
        Assert.Equal(GameSessionWriteStatus.NotFound, await NewRepository().UpdateAsync(NewSession(MinimalDetails())));
    }

    [Fact]
    public async Task MyTeamAway_SurvivesRetrievalAndTeamNameEdits()
    {
        var session = NewSession(MinimalDetails(TeamSide.Away));
        await NewRepository().AddAsync(session);

        var reloaded = await NewRepository().GetByIdAsync(session.Id);
        Assert.Equal(TeamSide.Away, reloaded!.Details.MyTeam);
        Assert.Equal("Hawks", reloaded.Details.MyTeamName);

        // Rename both teams; the stored role must not follow either name.
        await NewRepository().UpdateAsync(reloaded with
        {
            Details = reloaded.Details with { HomeTeamName = "Hawks", AwayTeamName = "Ravens" }
        });

        var afterEdit = await NewRepository().GetByIdAsync(session.Id);
        Assert.Equal(TeamSide.Away, afterEdit!.Details.MyTeam);
        Assert.Equal("Ravens", afterEdit.Details.MyTeamName);
        Assert.Equal("Hawks", afterEdit.Details.OpponentTeamName);
    }

    [Theory]
    [InlineData(NeutralSiteStatus.Unknown)]
    [InlineData(NeutralSiteStatus.Yes)]
    [InlineData(NeutralSiteStatus.No)]
    public async Task NeutralSite_EachValueRoundTripsDistinctly(NeutralSiteStatus status)
    {
        var session = NewSession(MinimalDetails() with { NeutralSite = status });
        await NewRepository().AddAsync(session);

        var loaded = await NewRepository().GetByIdAsync(session.Id);

        Assert.Equal(status, loaded!.Details.NeutralSite);
    }

    [Fact]
    public async Task EnumsAreStoredByName_NotOrdinal()
    {
        var session = NewSession(MinimalDetails(TeamSide.Away) with { NeutralSite = NeutralSiteStatus.No });
        await NewRepository().AddAsync(session);

        await using var db = NewContext();
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT MyTeamSide, NeutralSite FROM GameSessions";
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        Assert.Equal("Away", reader.GetString(0));
        Assert.Equal("No", reader.GetString(1));
    }

    [Fact]
    public async Task List_OrdersByGameDateDescendingThenCreatedDescending_AndPages()
    {
        var created = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
        var older = NewSession(MinimalDetails() with { GameDate = new DateOnly(2026, 10, 1) }, created);
        var newestDateFirstCreated = NewSession(MinimalDetails() with { GameDate = new DateOnly(2026, 11, 1) }, created);
        var newestDateLaterCreated = NewSession(MinimalDetails() with { GameDate = new DateOnly(2026, 11, 1) }, created.AddMinutes(5));

        foreach (var s in new[] { older, newestDateFirstCreated, newestDateLaterCreated })
            await NewRepository().AddAsync(s);

        var page1 = await NewRepository().ListAsync(1, 2);
        var page2 = await NewRepository().ListAsync(2, 2);

        Assert.Equal(3, page1.Total);
        Assert.Equal(new[] { newestDateLaterCreated.Id, newestDateFirstCreated.Id }, page1.Items.Select(s => s.Id));
        Assert.Equal(new[] { older.Id }, page2.Items.Select(s => s.Id));
    }
}
