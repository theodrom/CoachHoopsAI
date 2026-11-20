using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Domain.Tests.GameSessions;

public class GameFormatLockTests
{
    private static readonly GameFormat Fiba = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5, Name = "FIBA" };

    private static GameSession Session(bool formatLocked) => new()
    {
        Id = Guid.NewGuid(),
        CreatedUtc = DateTime.UtcNow,
        UpdatedUtc = DateTime.UtcNow,
        FormatLocked = formatLocked,
        Details = new GameSessionDetails
        {
            HomeTeamName = "Falcons",
            AwayTeamName = "Hawks",
            MyTeam = TeamSide.Home,
            GameDate = new DateOnly(2026, 11, 20),
            GameFormat = Fiba
        }
    };

    [Fact]
    public void HasSameTimeStructure_IgnoresTheDescriptiveName()
    {
        Assert.True(Fiba.HasSameTimeStructure(Fiba with { Name = "Club rules" }));
        Assert.True(Fiba.HasSameTimeStructure(Fiba with { Name = null }));
    }

    [Theory]
    [InlineData(2, 10, 5)]
    [InlineData(4, 12, 5)]
    [InlineData(4, 10, 3)]
    public void HasSameTimeStructure_AnyTimeDefiningChange_IsDifferent(int periods, int minutes, int otMinutes)
    {
        var other = new GameFormat { RegulationPeriods = periods, RegulationPeriodMinutes = minutes, OvertimePeriodMinutes = otMinutes, Name = "FIBA" };

        Assert.False(Fiba.HasSameTimeStructure(other));
    }

    [Fact]
    public void UnlockedSession_AllowsAnyFormatChange()
    {
        Assert.True(Session(formatLocked: false).AllowsFormatChangeTo(Fiba with { RegulationPeriodMinutes = 12 }));
    }

    [Fact]
    public void LockedSession_RejectsTimeStructureChange_ButAllowsRenamingTheFormat()
    {
        var session = Session(formatLocked: true);

        Assert.False(session.AllowsFormatChangeTo(Fiba with { RegulationPeriodMinutes = 12 }));
        Assert.False(session.AllowsFormatChangeTo(Fiba with { OvertimePeriodMinutes = 3 }));
        Assert.True(session.AllowsFormatChangeTo(Fiba with { Name = "FIBA 2026" }));
    }

    [Fact]
    public void CurrentPeriodLength_UsesRegulationOrOvertimeLength()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), new GameTiming { CurrentPeriod = 4 }.CurrentPeriodLength(Fiba));
        Assert.Equal(TimeSpan.FromMinutes(5), new GameTiming { CurrentPeriod = 5 }.CurrentPeriodLength(Fiba));
    }

    [Fact]
    public void PeriodEndCapture_IsEnabledByDefault()
    {
        Assert.True(Session(formatLocked: false).Details.PeriodEndCaptureEnabled);
    }
}
