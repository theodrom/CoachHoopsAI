using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Application.Tests.TestDoubles;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Application.Tests.Services;

public class GameCheckpointServiceTests
{
    private static readonly GameFormat Fiba = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    private readonly FakeGameSessionRepository _sessions = new();
    private readonly FakeGameCheckpointRepository _checkpoints;
    private readonly GameCheckpointService _sut;

    public GameCheckpointServiceTests()
    {
        _checkpoints = new FakeGameCheckpointRepository(_sessions);
        _sut = new GameCheckpointService(_sessions, _checkpoints);
    }

    private Guid NewSession(bool periodEndCapture = true, TeamSide myTeam = TeamSide.Home)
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
                GameFormat = Fiba,
                PeriodEndCaptureEnabled = periodEndCapture
            }
        };
        _sessions.Store.Add(session.Id, session);
        return session.Id;
    }

    private static CheckpointEntry Entry(int period, int minutes, int home, int away, int seconds = 0) => new()
    {
        Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = new TimeSpan(0, minutes, seconds) },
        HomeScore = home,
        AwayScore = away
    };

    // ---- Saving

    [Fact]
    public async Task Save_ScoreOnly_CreatesCheckpointWithUnknownStats_AndLocksFormat()
    {
        var id = NewSession();

        var result = await _sut.SaveAsync(id, Entry(1, 7, 6, 4), CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.Created, result.Status);
        var saved = Assert.Single(_checkpoints.Store);
        Assert.Equal(id, saved.GameSessionId);
        Assert.Equal(CheckpointSource.Manual, saved.Source);
        Assert.Null(saved.CorrectedUtc);
        Assert.True(saved.Entry.HomeStats.IsUnknown);
        Assert.True(saved.Entry.AwayStats.IsUnknown);
        Assert.True(_sessions.Store[id].FormatLocked);
    }

    [Fact]
    public async Task Save_WithPartialStats_KeepsMissingCountsUnknown()
    {
        var id = NewSession();
        var entry = Entry(2, 0, 30, 28) with
        {
            HomeStats = new CheckpointTeamStats { PersonalFouls = 9, Turnovers = 6 },
            AwayStats = new CheckpointTeamStats { Points = 28 }
        };

        var result = await _sut.SaveAsync(id, entry, CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.Created, result.Status);
        var saved = Assert.Single(_checkpoints.Store).Entry;
        Assert.Equal(9, saved.HomeStats.PersonalFouls);
        Assert.Equal(6, saved.HomeStats.Turnovers);
        Assert.Null(saved.HomeStats.Assists);
        Assert.Equal(28, saved.AwayStats.Points);
        Assert.Null(saved.AwayStats.PersonalFouls);
    }

    [Fact]
    public async Task Save_RegulationClockLongerThanPeriod_IsInvalid_AndStoresNothing()
    {
        var id = NewSession();

        var result = await _sut.SaveAsync(id, Entry(2, 11, 20, 20), CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.InvalidTiming, result.Status);
        Assert.NotNull(result.Error);
        Assert.Empty(_checkpoints.Store);
        Assert.False(_sessions.Store[id].FormatLocked);
    }

    [Fact]
    public async Task Save_Overtime_ValidatedAgainstOvertimeLength()
    {
        var id = NewSession();

        var ot1Start = await _sut.SaveAsync(id, Entry(5, 5, 80, 80), CheckpointSource.Manual);
        var ot1TooLong = await _sut.SaveAsync(id, Entry(5, 6, 80, 80), CheckpointSource.Manual);
        var ot2 = await _sut.SaveAsync(id, Entry(6, 2, 90, 88), CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.Created, ot1Start.Status);
        Assert.Equal(CheckpointSaveStatus.InvalidTiming, ot1TooLong.Status);
        Assert.Equal(CheckpointSaveStatus.Created, ot2.Status);
    }

    [Fact]
    public async Task Save_UnknownSession_ReturnsSessionNotFound()
    {
        var result = await _sut.SaveAsync(Guid.NewGuid(), Entry(1, 5, 0, 0), CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.SessionNotFound, result.Status);
    }

    // ---- Period-end confirmation

    [Theory]
    [InlineData(2)] // end of Q2
    [InlineData(4)] // end of regulation
    [InlineData(5)] // end of OT1 - same flow in overtime
    public async Task ConfirmPeriodEnd_Enabled_SavesZeroClockCheckpointForThatPeriod(int period)
    {
        var id = NewSession(periodEndCapture: true);

        var result = await _sut.SaveAsync(id, Entry(period, 0, 50, 48), CheckpointSource.PeriodEnd);

        Assert.Equal(CheckpointSaveStatus.Created, result.Status);
        var saved = Assert.Single(_checkpoints.Store);
        Assert.Equal(CheckpointSource.PeriodEnd, saved.Source);
        Assert.Equal(period, saved.Entry.Timing.CurrentPeriod);
        Assert.Equal(TimeSpan.Zero, saved.Entry.Timing.ClockRemaining);
    }

    [Fact]
    public async Task ConfirmPeriodEnd_OptedOut_IsRejected_ButManualCaptureStillWorks()
    {
        var id = NewSession(periodEndCapture: false);

        var periodEnd = await _sut.SaveAsync(id, Entry(1, 0, 12, 10), CheckpointSource.PeriodEnd);
        var manual = await _sut.SaveAsync(id, Entry(1, 0, 12, 10), CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.PeriodEndCaptureDisabled, periodEnd.Status);
        Assert.Equal(CheckpointSaveStatus.Created, manual.Status);
        Assert.Equal(CheckpointSource.Manual, Assert.Single(_checkpoints.Store).Source);
    }

    [Fact]
    public async Task ConfirmPeriodEnd_NonZeroClock_IsInvalid()
    {
        var id = NewSession();

        var result = await _sut.SaveAsync(id, Entry(1, 1, 12, 10), CheckpointSource.PeriodEnd);

        Assert.Equal(CheckpointSaveStatus.InvalidTiming, result.Status);
        Assert.Empty(_checkpoints.Store);
    }

    // ---- Out-of-order entry and listing

    [Fact]
    public async Task OutOfOrderEntry_IsListedInGameOrder_WithOriginalHomeAwayScores()
    {
        var id = NewSession(myTeam: TeamSide.Away);

        // Q3 4:00 tied first, then an earlier Q3 6:00 with my team (Away) down 10.
        await _sut.SaveAsync(id, Entry(3, 4, 44, 44), CheckpointSource.Manual);
        await _sut.SaveAsync(id, Entry(3, 6, 40, 30), CheckpointSource.Manual);
        await _sut.SaveAsync(id, Entry(2, 0, 36, 30), CheckpointSource.PeriodEnd);
        await _sut.SaveAsync(id, Entry(3, 10, 36, 30), CheckpointSource.Manual);

        var list = await _sut.ListAsync(id);

        Assert.NotNull(list);
        Assert.Equal(
            new[] { (2, 0, 36, 30), (3, 10, 36, 30), (3, 6, 40, 30), (3, 4, 44, 44) },
            list!.Select(c => (c.Entry.Timing.CurrentPeriod, (int)c.Entry.Timing.ClockRemaining.TotalMinutes, c.Entry.HomeScore, c.Entry.AwayScore)));
    }

    [Fact]
    public async Task List_UnknownSession_ReturnsNull()
    {
        Assert.Null(await _sut.ListAsync(Guid.NewGuid()));
    }

    // ---- Retries and conflicts

    [Fact]
    public async Task Save_SameDataTwice_IsSafe_AndStoresOneCheckpoint()
    {
        var id = NewSession();
        var entry = Entry(3, 4, 44, 44) with { HomeStats = new CheckpointTeamStats { PersonalFouls = 8 } };

        var first = await _sut.SaveAsync(id, entry, CheckpointSource.Manual);
        var retry = await _sut.SaveAsync(id, entry, CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.Created, first.Status);
        Assert.Equal(CheckpointSaveStatus.AlreadySaved, retry.Status);
        Assert.Equal(first.Checkpoint!.Id, retry.Checkpoint!.Id);
        Assert.Single(_checkpoints.Store);
    }

    [Fact]
    public async Task Save_DifferentDataAtOccupiedMoment_PointsToExistingCheckpoint_AndChangesNothing()
    {
        var id = NewSession();
        var first = await _sut.SaveAsync(id, Entry(3, 4, 44, 44), CheckpointSource.Manual);

        var conflict = await _sut.SaveAsync(id, Entry(3, 4, 46, 44), CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.MomentOccupied, conflict.Status);
        Assert.Equal(first.Checkpoint!.Id, conflict.Checkpoint!.Id);
        Assert.Equal(44, Assert.Single(_checkpoints.Store).Entry.HomeScore);
    }

    [Fact]
    public async Task Save_ConcurrentSaveOfSameDataWinsTheMoment_IsStillSafe()
    {
        var id = NewSession();
        var entry = Entry(1, 0, 18, 15);
        var winner = new GameCheckpoint
        {
            Id = Guid.NewGuid(), GameSessionId = id, Source = CheckpointSource.PeriodEnd, CreatedUtc = DateTime.UtcNow, Entry = entry
        };
        // The other request commits after this one's pre-check but before its insert.
        _checkpoints.BeforeWrite = repo => { if (repo.Store.Count == 0) repo.Store.Add(winner); };

        var result = await _sut.SaveAsync(id, entry, CheckpointSource.PeriodEnd);

        Assert.Equal(CheckpointSaveStatus.AlreadySaved, result.Status);
        Assert.Equal(winner.Id, result.Checkpoint!.Id);
        Assert.Single(_checkpoints.Store);
    }

    [Fact]
    public async Task Save_ConcurrentSaveOfDifferentDataWinsTheMoment_IsAConflict()
    {
        var id = NewSession();
        var winner = new GameCheckpoint
        {
            Id = Guid.NewGuid(), GameSessionId = id, Source = CheckpointSource.Manual, CreatedUtc = DateTime.UtcNow, Entry = Entry(1, 0, 18, 15)
        };
        _checkpoints.BeforeWrite = repo => { if (repo.Store.Count == 0) repo.Store.Add(winner); };

        var result = await _sut.SaveAsync(id, Entry(1, 0, 20, 15), CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.MomentOccupied, result.Status);
        Assert.Equal(winner.Id, result.Checkpoint!.Id);
        Assert.Single(_checkpoints.Store);
    }

    // ---- Format changes between validation and commit

    [Fact]
    public async Task Save_FormatEditedAfterValidation_IsRevalidated_AndNeverCommitsUnderTheOldFormat()
    {
        var id = NewSession();
        // Q1 9:00 is valid in 4x10 but not in 4x8.
        _checkpoints.BeforeWrite = repo =>
        {
            var s = repo.Sessions.Store[id];
            if (s.Details.GameFormat.RegulationPeriodMinutes == 10)
                repo.Sessions.Store[id] = s with { Details = s.Details with { GameFormat = Fiba with { RegulationPeriodMinutes = 8 } } };
        };

        var result = await _sut.SaveAsync(id, Entry(1, 9, 2, 0), CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.InvalidTiming, result.Status);
        Assert.Empty(_checkpoints.Store);
        Assert.False(_sessions.Store[id].FormatLocked);
    }

    [Fact]
    public async Task Save_FormatEditedAfterValidation_StillValid_CommitsUnderTheNewFormat()
    {
        var id = NewSession();
        var newFormat = Fiba with { RegulationPeriodMinutes = 12 };
        _checkpoints.BeforeWrite = repo =>
        {
            var s = repo.Sessions.Store[id];
            if (!s.Details.GameFormat.HasSameTimeStructure(newFormat))
                repo.Sessions.Store[id] = s with { Details = s.Details with { GameFormat = newFormat } };
        };

        var result = await _sut.SaveAsync(id, Entry(1, 9, 2, 0), CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.Created, result.Status);
        Assert.True(Assert.Single(_checkpoints.CommittedWithFormats).HasSameTimeStructure(newFormat));
    }

    [Fact]
    public async Task Save_FormatKeepsChanging_GivesUpWithFormatChanged()
    {
        var id = NewSession();
        var minutes = 10;
        _checkpoints.BeforeWrite = repo =>
        {
            var s = repo.Sessions.Store[id];
            minutes++;
            repo.Sessions.Store[id] = s with { Details = s.Details with { GameFormat = Fiba with { RegulationPeriodMinutes = minutes } } };
        };

        var result = await _sut.SaveAsync(id, Entry(1, 5, 2, 0), CheckpointSource.Manual);

        Assert.Equal(CheckpointSaveStatus.FormatChanged, result.Status);
        Assert.Empty(_checkpoints.Store);
    }

    // ---- Corrections

    [Fact]
    public async Task Correct_ChangesScoresAndStats_KeepsIdSourceAndCreatedUtc()
    {
        var id = NewSession();
        var created = (await _sut.SaveAsync(id, Entry(2, 0, 30, 28), CheckpointSource.PeriodEnd)).Checkpoint!;

        var correctedEntry = Entry(2, 0, 31, 28) with { AwayStats = new CheckpointTeamStats { PersonalFouls = 10 } };
        var result = await _sut.CorrectAsync(id, created.Id, 1, correctedEntry);

        Assert.Equal(CheckpointSaveStatus.Corrected, result.Status);
        var stored = Assert.Single(_checkpoints.Store);
        Assert.Equal(created.Id, stored.Id);
        Assert.Equal(CheckpointSource.PeriodEnd, stored.Source);
        Assert.Equal(created.CreatedUtc, stored.CreatedUtc);
        Assert.NotNull(stored.CorrectedUtc);
        Assert.Equal(31, stored.Entry.HomeScore);
        Assert.Equal(10, stored.Entry.AwayStats.PersonalFouls);
    }

    [Fact]
    public async Task Correct_SameEntry_IsUnchanged()
    {
        var id = NewSession();
        var created = (await _sut.SaveAsync(id, Entry(3, 4, 44, 44), CheckpointSource.Manual)).Checkpoint!;

        var result = await _sut.CorrectAsync(id, created.Id, 1, Entry(3, 4, 44, 44));

        Assert.Equal(CheckpointSaveStatus.Unchanged, result.Status);
        Assert.Null(Assert.Single(_checkpoints.Store).CorrectedUtc);
    }

    [Fact]
    public async Task Correct_MoveToFreeMoment_Succeeds()
    {
        var id = NewSession();
        var created = (await _sut.SaveAsync(id, Entry(3, 4, 44, 44), CheckpointSource.Manual)).Checkpoint!;

        var result = await _sut.CorrectAsync(id, created.Id, 1, Entry(3, 3, 44, 44, seconds: 30));

        Assert.Equal(CheckpointSaveStatus.Corrected, result.Status);
        Assert.Equal(new TimeSpan(0, 3, 30), Assert.Single(_checkpoints.Store).Entry.Timing.ClockRemaining);
    }

    [Fact]
    public async Task Correct_MoveOntoAnotherCheckpoint_IsAConflict()
    {
        var id = NewSession();
        var q3At6 = (await _sut.SaveAsync(id, Entry(3, 6, 40, 30), CheckpointSource.Manual)).Checkpoint!;
        var q3At4 = (await _sut.SaveAsync(id, Entry(3, 4, 44, 44), CheckpointSource.Manual)).Checkpoint!;

        var result = await _sut.CorrectAsync(id, q3At4.Id, 1, Entry(3, 6, 44, 44));

        Assert.Equal(CheckpointSaveStatus.MomentOccupied, result.Status);
        Assert.Equal(q3At6.Id, result.Checkpoint!.Id);
        Assert.Equal(TimeSpan.FromMinutes(4), _checkpoints.Store.Single(c => c.Id == q3At4.Id).Entry.Timing.ClockRemaining);
    }

    [Fact]
    public async Task Correct_PeriodEndCheckpoint_CanMoveToAnotherPeriodEnd_ButNotOffZero()
    {
        var id = NewSession();
        var created = (await _sut.SaveAsync(id, Entry(2, 0, 30, 28), CheckpointSource.PeriodEnd)).Checkpoint!;

        var offZero = await _sut.CorrectAsync(id, created.Id, 1, Entry(2, 1, 30, 28));
        var otherPeriod = await _sut.CorrectAsync(id, created.Id, 1, Entry(3, 0, 30, 28));

        Assert.Equal(CheckpointSaveStatus.InvalidTiming, offZero.Status);
        Assert.Equal(CheckpointSaveStatus.Corrected, otherPeriod.Status);
        Assert.Equal(3, Assert.Single(_checkpoints.Store).Entry.Timing.CurrentPeriod);
    }

    [Fact]
    public async Task Correct_InvalidClockForTheFormat_IsRejected()
    {
        var id = NewSession();
        var created = (await _sut.SaveAsync(id, Entry(5, 3, 80, 80), CheckpointSource.Manual)).Checkpoint!;

        var result = await _sut.CorrectAsync(id, created.Id, 1, Entry(5, 7, 80, 80)); // OT is 5 minutes

        Assert.Equal(CheckpointSaveStatus.InvalidTiming, result.Status);
    }

    [Fact]
    public async Task Correct_UnknownCheckpoint_ReturnsCheckpointNotFound()
    {
        var id = NewSession();

        var result = await _sut.CorrectAsync(id, Guid.NewGuid(), 1, Entry(1, 5, 0, 0));

        Assert.Equal(CheckpointSaveStatus.CheckpointNotFound, result.Status);
    }

    [Fact]
    public async Task Correct_CheckpointOfAnotherSession_IsNotFound()
    {
        var mine = NewSession();
        var other = NewSession();
        var created = (await _sut.SaveAsync(other, Entry(1, 5, 2, 0), CheckpointSource.Manual)).Checkpoint!;

        var result = await _sut.CorrectAsync(mine, created.Id, 1, Entry(1, 5, 4, 0));

        Assert.Equal(CheckpointSaveStatus.CheckpointNotFound, result.Status);
    }
}
