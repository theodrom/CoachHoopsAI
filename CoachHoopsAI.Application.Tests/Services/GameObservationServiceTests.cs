using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Application.Tests.TestDoubles;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameObservations;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Tests.Services;

public class GameObservationServiceTests
{
    private readonly FakeGameSessionRepository _sessions = new();
    private readonly FakeGameObservationRepository _observations = new();
    private readonly GameObservationService _sut;

    public GameObservationServiceTests() => _sut = new GameObservationService(_sessions, _observations);

    private Guid NewSession()
    {
        var session = new GameSession
        {
            Id = Guid.NewGuid(),
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow,
            Details = new GameSessionDetails
            {
                HomeTeamName = "Falcons",
                AwayTeamName = "Hawks",
                MyTeam = TeamSide.Home,
                GameDate = new DateOnly(2026, 11, 20),
                GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
            }
        };
        _sessions.Store.Add(session.Id, session);
        return session.Id;
    }

    [Fact]
    public async Task Add_StoresTrimmedAuthorAndText_WithNewIdTimestampAndOperationId()
    {
        var id = NewSession();
        var operationId = Guid.NewGuid();

        var result = await _sut.AddAsync(id, operationId, "  Head coach Maria ", "  We lost the third quarter on turnovers.\n");

        Assert.Equal(ObservationAddStatus.Added, result.Status);
        var added = result.Observation!;
        Assert.NotEqual(Guid.Empty, added.Id);
        Assert.Equal(id, added.GameSessionId);
        Assert.Equal(operationId, added.OperationId);
        Assert.Equal("Head coach Maria", added.AuthorName);
        Assert.Equal("We lost the third quarter on turnovers.", added.Text);
        Assert.Equal(DateTimeKind.Utc, added.CreatedUtc.Kind);
        Assert.Single(_observations.Store);
    }

    [Fact]
    public async Task Retry_SameOperationAndContent_ReturnsTheOriginal_AndStoresNothingNew()
    {
        var id = NewSession();
        var operationId = Guid.NewGuid();
        var first = await _sut.AddAsync(id, operationId, "Maria", "Their zone in Q3 stopped our drives.");

        // The retry may differ only in surrounding whitespace, which is not stored.
        var retry = await _sut.AddAsync(id, operationId, "Maria ", "Their zone in Q3 stopped our drives.\n");

        Assert.Equal(ObservationAddStatus.AlreadyAdded, retry.Status);
        Assert.Equal(first.Observation!.Id, retry.Observation!.Id);
        Assert.Equal(first.Observation.CreatedUtc, retry.Observation.CreatedUtc);
        Assert.Single(_observations.Store);
    }

    [Fact]
    public async Task SeparateSubmissions_WithIdenticalText_AreBothSaved()
    {
        var id = NewSession();

        var first = await _sut.AddAsync(id, Guid.NewGuid(), "Maria", "Box out!");
        var second = await _sut.AddAsync(id, Guid.NewGuid(), "Maria", "Box out!");

        Assert.Equal(ObservationAddStatus.Added, first.Status);
        Assert.Equal(ObservationAddStatus.Added, second.Status);
        Assert.NotEqual(first.Observation!.Id, second.Observation!.Id);
        Assert.Equal(2, (await _sut.ListAsync(id))!.Count);
    }

    [Fact]
    public async Task OperationIdReused_ForDifferentContent_StoresNothing_AndReturnsTheExisting()
    {
        var id = NewSession();
        var operationId = Guid.NewGuid();
        var first = await _sut.AddAsync(id, operationId, "Maria", "First thought.");

        var reused = await _sut.AddAsync(id, operationId, "Maria", "A different thought.");

        Assert.Equal(ObservationAddStatus.OperationIdReused, reused.Status);
        Assert.Equal(first.Observation!.Id, reused.Observation!.Id);
        Assert.Equal("First thought.", Assert.Single(_observations.Store).Text);
    }

    [Fact]
    public async Task SameOperationId_InAnotherGame_IsAnotherObservation()
    {
        var a = NewSession();
        var b = NewSession();
        var operationId = Guid.NewGuid();

        Assert.Equal(ObservationAddStatus.Added, (await _sut.AddAsync(a, operationId, "Maria", "Text")).Status);
        Assert.Equal(ObservationAddStatus.Added, (await _sut.AddAsync(b, operationId, "Maria", "Text")).Status);
        Assert.Equal(2, _observations.Store.Count);
    }

    [Fact]
    public async Task ConcurrentRetry_WinsTheIndex_ReturnsTheWinner()
    {
        var id = NewSession();
        var operationId = Guid.NewGuid();
        var winner = new GameObservation
        {
            Id = Guid.NewGuid(),
            GameSessionId = id,
            OperationId = operationId,
            AuthorName = "Maria",
            Text = "Same submission",
            CreatedUtc = DateTime.UtcNow
        };
        // The other attempt of this submission inserts between our read and our insert.
        _observations.BeforeAdd = repo =>
        {
            repo.BeforeAdd = null;
            repo.Store.Add(winner);
        };

        var result = await _sut.AddAsync(id, operationId, "Maria", "Same submission");

        Assert.Equal(ObservationAddStatus.AlreadyAdded, result.Status);
        Assert.Equal(winner.Id, result.Observation!.Id);
        Assert.Single(_observations.Store);
    }

    [Fact]
    public async Task EmptyOperationId_IsRejected()
    {
        var id = NewSession();
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.AddAsync(id, Guid.Empty, "Maria", "Text"));
        Assert.Empty(_observations.Store);
    }

    [Fact]
    public async Task TwoDifferingObservations_BothKept_SideBySide()
    {
        var id = NewSession();

        var first = await _sut.AddAsync(id, Guid.NewGuid(), "Maria", "Their zone in Q3 stopped our drives.");
        var second = await _sut.AddAsync(id, Guid.NewGuid(), "Assistant Jon", "I saw it differently: we stopped running our sets after the timeout.");

        var listed = await _sut.ListAsync(id);
        Assert.NotNull(listed);
        Assert.Equal(2, listed!.Count);
        Assert.Contains(listed, o => o.Id == first.Observation!.Id && o.AuthorName == "Maria" && o.Text == "Their zone in Q3 stopped our drives.");
        Assert.Contains(listed, o => o.Id == second.Observation!.Id && o.AuthorName == "Assistant Jon");
    }

    [Fact]
    public async Task List_IsOldestFirst_AndScopedToTheGame()
    {
        var id = NewSession();
        var other = NewSession();
        var t0 = new DateTime(2026, 11, 20, 20, 0, 0, DateTimeKind.Utc);
        _observations.Store.Add(new GameObservation { Id = Guid.NewGuid(), GameSessionId = id, OperationId = Guid.NewGuid(), AuthorName = "B", Text = "later", CreatedUtc = t0.AddMinutes(5) });
        _observations.Store.Add(new GameObservation { Id = Guid.NewGuid(), GameSessionId = id, OperationId = Guid.NewGuid(), AuthorName = "A", Text = "earlier", CreatedUtc = t0 });
        _observations.Store.Add(new GameObservation { Id = Guid.NewGuid(), GameSessionId = other, OperationId = Guid.NewGuid(), AuthorName = "C", Text = "other game", CreatedUtc = t0 });

        var listed = await _sut.ListAsync(id);

        Assert.Equal(new[] { "earlier", "later" }, listed!.Select(o => o.Text));
    }

    [Fact]
    public async Task UnknownGame_ListIsNull_AddIsSessionNotFound_AndStoresNothing()
    {
        Assert.Null(await _sut.ListAsync(Guid.NewGuid()));
        var result = await _sut.AddAsync(Guid.NewGuid(), Guid.NewGuid(), "Maria", "Text");
        Assert.Equal(ObservationAddStatus.SessionNotFound, result.Status);
        Assert.Null(result.Observation);
        Assert.Empty(_observations.Store);
    }
}
