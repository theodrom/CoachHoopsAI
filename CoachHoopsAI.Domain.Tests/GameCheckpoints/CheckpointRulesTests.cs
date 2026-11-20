using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;

namespace CoachHoopsAI.Domain.Tests.GameCheckpoints;

public class CheckpointRulesTests
{
    // 4 x 10 regulation, 5-minute overtime.
    private static readonly GameFormat Fiba = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    private static GameTiming At(int period, int minutes, int seconds = 0) =>
        new() { CurrentPeriod = period, ClockRemaining = new TimeSpan(0, minutes, seconds) };

    [Theory]
    [InlineData(1, 10, 0)] // start of Q1 (full clock)
    [InlineData(3, 4, 0)]
    [InlineData(4, 0, 0)]  // end of regulation
    [InlineData(5, 5, 0)]  // start of OT1 (full overtime clock)
    [InlineData(5, 0, 0)]  // end of OT1
    [InlineData(7, 2, 30)] // OT3 - overtime is sequential and open-ended
    public void ValidateTiming_MomentInsideTheGame_IsValid(int period, int minutes, int seconds)
    {
        Assert.Null(CheckpointRules.ValidateTiming(At(period, minutes, seconds), Fiba));
    }

    [Fact]
    public void ValidateTiming_RegulationClockLongerThanPeriod_IsRejected()
    {
        var error = CheckpointRules.ValidateTiming(At(2, 10, 1), Fiba);

        Assert.NotNull(error);
        Assert.Contains("regulation period", error);
        Assert.Contains("10:00", error);
    }

    [Fact]
    public void ValidateTiming_OvertimeClockCappedByOvertimeLength_NotRegulationLength()
    {
        // 6:00 fits a 10-minute regulation period but not a 5-minute overtime.
        var error = CheckpointRules.ValidateTiming(At(5, 6), Fiba);

        Assert.NotNull(error);
        Assert.Contains("overtime period", error);
        Assert.Contains("5:00", error);
    }

    [Fact]
    public void ValidateTiming_OvertimeLongerThanRegulation_UsesOvertimeLength()
    {
        var format = new GameFormat { RegulationPeriods = 8, RegulationPeriodMinutes = 4, OvertimePeriodMinutes = 5 };

        Assert.NotNull(CheckpointRules.ValidateTiming(At(8, 5), format)); // regulation: max 4:00
        Assert.Null(CheckpointRules.ValidateTiming(At(9, 5), format));    // OT1: max 5:00
    }

    [Fact]
    public void ValidateTiming_PeriodZero_IsRejected()
    {
        Assert.NotNull(CheckpointRules.ValidateTiming(At(0, 5), Fiba));
    }

    [Fact]
    public void ValidateTiming_NegativeClock_IsRejected()
    {
        var timing = new GameTiming { CurrentPeriod = 1, ClockRemaining = TimeSpan.FromSeconds(-1) };

        Assert.NotNull(CheckpointRules.ValidateTiming(timing, Fiba));
    }

    [Fact]
    public void ValidateTiming_FractionOfASecond_IsRejected()
    {
        var timing = new GameTiming { CurrentPeriod = 1, ClockRemaining = TimeSpan.FromMilliseconds(4500) };

        Assert.NotNull(CheckpointRules.ValidateTiming(timing, Fiba));
    }

    [Fact]
    public void InGameOrder_SortsByPeriodThenClockDescending_RegardlessOfEntryOrder()
    {
        var q3At4 = Checkpoint(At(3, 4));
        var q1At2 = Checkpoint(At(1, 2));
        var q3At6 = Checkpoint(At(3, 6));
        var ot1At3 = Checkpoint(At(5, 3));
        var q1At9 = Checkpoint(At(1, 9));

        var ordered = CheckpointRules.InGameOrder(new[] { q3At4, q1At2, ot1At3, q3At6, q1At9 });

        Assert.Equal(new[] { q1At9.Id, q1At2.Id, q3At6.Id, q3At4.Id, ot1At3.Id }, ordered.Select(c => c.Id));
    }

    [Fact]
    public void EndOfQ2AndStartOfQ3_ShareElapsedTime_ButAreDistinctOrderedMoments()
    {
        var endOfQ2 = Checkpoint(At(2, 0));
        var startOfQ3 = Checkpoint(At(3, 10));

        Assert.Equal(endOfQ2.Entry.Timing.ElapsedGameTime(Fiba), startOfQ3.Entry.Timing.ElapsedGameTime(Fiba));
        Assert.False(endOfQ2.Entry.IsSameMomentAs(startOfQ3.Entry));

        var ordered = CheckpointRules.InGameOrder(new[] { startOfQ3, endOfQ2 });
        Assert.Equal(new[] { endOfQ2.Id, startOfQ3.Id }, ordered.Select(c => c.Id));
    }

    [Fact]
    public void EndOfRegulationAndStartOfOvertime_AreDistinctOrderedMoments()
    {
        var endOfQ4 = Checkpoint(At(4, 0));
        var startOfOt1 = Checkpoint(At(5, 5));

        var ordered = CheckpointRules.InGameOrder(new[] { startOfOt1, endOfQ4 });

        Assert.Equal(new[] { endOfQ4.Id, startOfOt1.Id }, ordered.Select(c => c.Id));
    }

    private static GameCheckpoint Checkpoint(GameTiming timing) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = Guid.Empty,
        Source = CheckpointSource.Manual,
        CreatedUtc = new DateTime(2026, 11, 20, 18, 0, 0, DateTimeKind.Utc),
        Entry = new CheckpointEntry { Timing = timing, HomeScore = 0, AwayScore = 0 }
    };
}
