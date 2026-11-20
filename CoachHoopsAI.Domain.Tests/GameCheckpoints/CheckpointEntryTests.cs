using CoachHoopsAI.Domain.Entities;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Domain.Tests.GameCheckpoints;

public class CheckpointEntryTests
{
    private static CheckpointEntry Entry(int home = 40, int away = 30, CheckpointTeamStats? homeStats = null) => new()
    {
        Timing = new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(6) },
        HomeScore = home,
        AwayScore = away,
        HomeStats = homeStats ?? CheckpointTeamStats.Unknown
    };

    [Fact]
    public void EqualValues_AreTheSameData()
    {
        var a = Entry(homeStats: new CheckpointTeamStats { PersonalFouls = 7 });
        var b = Entry(homeStats: new CheckpointTeamStats { PersonalFouls = 7 });

        Assert.Equal(a, b);
    }

    [Fact]
    public void DifferentScore_IsDifferentData_AtTheSameMoment()
    {
        var a = Entry(home: 40);
        var b = Entry(home: 42);

        Assert.NotEqual(a, b);
        Assert.True(a.IsSameMomentAs(b));
    }

    [Fact]
    public void DifferentStats_IsDifferentData()
    {
        Assert.NotEqual(Entry(), Entry(homeStats: new CheckpointTeamStats { PersonalFouls = 7 }));
    }

    [Fact]
    public void StatsDefaultToUnknown_AndAllNullStatsAreUnknown()
    {
        var entry = Entry();

        Assert.True(entry.HomeStats.IsUnknown);
        Assert.True(entry.AwayStats.IsUnknown);
        Assert.True(new CheckpointTeamStats().IsUnknown);
        Assert.False(new CheckpointTeamStats { Assists = 0 }.IsUnknown); // a known zero is not unknown
    }

    [Fact]
    public void ScoresAndStats_AreReadBySide()
    {
        var stats = new CheckpointTeamStats { Turnovers = 5 };
        var entry = Entry(home: 40, away: 30, homeStats: stats);

        Assert.Equal(40, entry.Score(TeamSide.Home));
        Assert.Equal(30, entry.Score(TeamSide.Away));
        Assert.Same(stats, entry.Stats(TeamSide.Home));
        Assert.True(entry.Stats(TeamSide.Away).IsUnknown);
    }

    // CheckpointTeamStats reuses the TeamStats model: the same 14 counts, nullable.
    [Fact]
    public void CheckpointTeamStats_MirrorsTeamStatsFieldForField()
    {
        var teamStats = typeof(TeamStats).GetProperties().Select(p => p.Name).OrderBy(n => n);
        var checkpointStats = typeof(CheckpointTeamStats).GetProperties()
            .Where(p => p.PropertyType == typeof(int?))
            .Select(p => p.Name)
            .OrderBy(n => n);

        Assert.Equal(teamStats, checkpointStats);
    }
}
