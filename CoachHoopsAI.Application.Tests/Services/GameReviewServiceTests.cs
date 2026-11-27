using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Application.Tests.TestDoubles;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Tests.Services;

public class GameReviewServiceTests
{
    private readonly FakeGameSessionRepository _sessions = new();
    private readonly FakeGameCheckpointRepository _checkpoints;
    private readonly GameReviewService _sut;

    public GameReviewServiceTests()
    {
        _checkpoints = new FakeGameCheckpointRepository(_sessions);
        _sut = new GameReviewService(_sessions, _checkpoints);
    }

    private Guid NewGame(TeamSide myTeam = TeamSide.Away)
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
                MyTeam = myTeam,
                GameDate = new DateOnly(2026, 11, 20),
                GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
            }
        };
        _sessions.Store.Add(session.Id, session);
        return session.Id;
    }

    private GameCheckpoint Save(Guid gameId, int period, int minutes, int home, int away)
    {
        var checkpoint = new GameCheckpoint
        {
            Id = Guid.NewGuid(),
            GameSessionId = gameId,
            Source = CheckpointSource.Manual,
            CreatedUtc = DateTime.UtcNow,
            Entry = new CheckpointEntry
            {
                Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.FromMinutes(minutes) },
                HomeScore = home,
                AwayScore = away
            }
        };
        _checkpoints.Store.Add(checkpoint);
        return checkpoint;
    }

    [Fact]
    public async Task Get_UnknownGame_ReturnsNull()
    {
        Assert.Null(await _sut.GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Get_NoCheckpoints_ReturnsTheGameWithAnEmptyTimeline()
    {
        var id = NewGame();

        var review = await _sut.GetAsync(id);

        Assert.NotNull(review);
        Assert.Equal(id, review!.Session.Id);
        Assert.Empty(review.Timeline);
        Assert.False(review.CanCompare);
    }

    [Fact]
    public async Task Get_OneCheckpoint_CannotCompareYet()
    {
        var id = NewGame();
        Save(id, 1, 5, 8, 6);

        var review = await _sut.GetAsync(id);

        Assert.Single(review!.Timeline);
        Assert.False(review.CanCompare);
    }

    [Fact]
    public async Task Get_TimelineIsInGameOrder_AndOnlyThisGamesCheckpoints()
    {
        var id = NewGame();
        var other = NewGame();
        var q3At4 = Save(id, 3, 4, 52, 52);
        var q3At6 = Save(id, 3, 6, 50, 40);
        Save(other, 1, 5, 2, 0);

        var review = await _sut.GetAsync(id);

        Assert.Equal(new[] { q3At6.Id, q3At4.Id }, review!.Timeline.Select(t => t.Checkpoint.Id));
        Assert.Equal(new[] { -10, 0 }, review.Timeline.Select(t => t.MyTeamMargin)); // My team = Away
        Assert.True(review.CanCompare);
    }

    [Fact]
    public async Task Compare_AcceptanceCase_InReverseSelectionOrder()
    {
        var id = NewGame(TeamSide.Away);
        var q3At4 = Save(id, 3, 4, 52, 52);
        var q3At6 = Save(id, 3, 6, 50, 40);

        var result = await _sut.CompareAsync(id, q3At4.Id, q3At6.Id);

        Assert.Equal(CheckpointComparisonStatus.Compared, result.Status);
        var c = result.Comparison!;
        Assert.Equal(q3At6.Id, c.From.Id);
        Assert.Equal(TimeSpan.FromMinutes(2), c.ElapsedGameTime);
        Assert.Equal((2, 12), (c.HomePoints!.Value, c.AwayPoints!.Value));
        Assert.Equal((-10, 0, 10), (c.FromMyTeamMargin, c.ToMyTeamMargin, c.MyTeamMarginChange!.Value));
    }

    [Fact]
    public async Task Compare_SameCheckpointTwice_IsRejected()
    {
        var id = NewGame();
        var q3 = Save(id, 3, 4, 52, 52);

        Assert.Equal(CheckpointComparisonStatus.SameCheckpoint, (await _sut.CompareAsync(id, q3.Id, q3.Id)).Status);
    }

    [Fact]
    public async Task Compare_UnknownGame_IsSessionNotFound()
    {
        Assert.Equal(CheckpointComparisonStatus.SessionNotFound, (await _sut.CompareAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())).Status);
    }

    [Fact]
    public async Task Compare_CheckpointOfAnotherGame_IsCheckpointNotFound()
    {
        var id = NewGame();
        var other = NewGame();
        var mine = Save(id, 3, 6, 50, 40);
        var theirs = Save(other, 3, 4, 52, 52);

        Assert.Equal(CheckpointComparisonStatus.CheckpointNotFound, (await _sut.CompareAsync(id, mine.Id, theirs.Id)).Status);
        Assert.Equal(CheckpointComparisonStatus.CheckpointNotFound, (await _sut.CompareAsync(id, mine.Id, Guid.NewGuid())).Status);
    }

    [Fact]
    public async Task Review_WritesNothing()
    {
        var id = NewGame();
        var a = Save(id, 3, 6, 50, 40);
        var b = Save(id, 3, 4, 52, 52);
        var before = _checkpoints.Store.ToList();

        await _sut.GetAsync(id);
        await _sut.CompareAsync(id, a.Id, b.Id);

        Assert.Equal(before, _checkpoints.Store);
        Assert.Empty(_checkpoints.CommittedWithFormats);
        Assert.Equal(0, _sessions.UpdateCalls);
        Assert.False(_sessions.Store[id].FormatLocked);
    }
}
