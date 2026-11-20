using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;

namespace CoachHoopsAI.Api.Tests.Contracts;

public class GameCheckpointMappingsTests
{
    [Fact]
    public void ToCheckpointEntry_ScoreOnly_LeavesBothSidesStatsUnknown()
    {
        var request = new GameCheckpointRequest
        {
            Timing = new GameTimingDto { CurrentPeriod = 3, ClockRemainingSeconds = 240 },
            HomeScore = 44,
            AwayScore = 44
        };

        var entry = request.ToCheckpointEntry();

        Assert.Equal(new GameTiming { CurrentPeriod = 3, ClockRemaining = TimeSpan.FromMinutes(4) }, entry.Timing);
        Assert.Equal(44, entry.HomeScore);
        Assert.Equal(44, entry.AwayScore);
        Assert.True(entry.HomeStats.IsUnknown);
        Assert.True(entry.AwayStats.IsUnknown);
    }

    [Fact]
    public void ToCheckpointEntry_PartialStats_MissingCountsStayNull()
    {
        var request = new GameCheckpointRequest
        {
            Timing = new GameTimingDto { CurrentPeriod = 2, ClockRemainingSeconds = 0 },
            HomeScore = 30,
            AwayScore = 28,
            AwayStats = new CheckpointTeamStatsDto { PersonalFouls = 0, Turnovers = 7 }
        };

        var entry = request.ToCheckpointEntry();

        Assert.True(entry.HomeStats.IsUnknown);
        Assert.Equal(0, entry.AwayStats.PersonalFouls);
        Assert.Equal(7, entry.AwayStats.Turnovers);
        Assert.Null(entry.AwayStats.Points);
        Assert.Null(entry.AwayStats.Assists);
    }

    [Theory]
    [InlineData(null, CheckpointSource.Manual)]
    [InlineData("", CheckpointSource.Manual)]
    [InlineData("Manual", CheckpointSource.Manual)]
    [InlineData(" PERIODEND ", CheckpointSource.PeriodEnd)]
    public void TryParseSource_AcceptsNamesCaseInsensitively_DefaultsToManual(string? value, CheckpointSource expected)
    {
        Assert.True(GameCheckpointMappings.TryParseSource(value, out var source));
        Assert.Equal(expected, source);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("Period End")]
    public void TryParseSource_RejectsOrdinalsAndUnknownNames(string value)
    {
        Assert.False(GameCheckpointMappings.TryParseSource(value, out _));
    }

    [Fact]
    public void ToResponse_MapsHomeAwayScoresTimingSourceAndStats()
    {
        var checkpoint = new GameCheckpoint
        {
            Id = Guid.NewGuid(),
            GameSessionId = Guid.NewGuid(),
            Source = CheckpointSource.PeriodEnd,
            CreatedUtc = new DateTime(2026, 11, 20, 19, 0, 0, DateTimeKind.Utc),
            CorrectedUtc = new DateTime(2026, 11, 20, 21, 0, 0, DateTimeKind.Utc),
            Entry = new CheckpointEntry
            {
                Timing = new GameTiming { CurrentPeriod = 5, ClockRemaining = TimeSpan.Zero },
                HomeScore = 88,
                AwayScore = 85,
                HomeStats = new CheckpointTeamStats { PersonalFouls = 21 }
            }
        };

        var response = checkpoint.ToResponse();

        Assert.Equal(checkpoint.Id, response.Id);
        Assert.Equal(checkpoint.GameSessionId, response.GameSessionId);
        Assert.Equal(5, response.Timing.CurrentPeriod);
        Assert.Equal(0, response.Timing.ClockRemainingSeconds);
        Assert.Equal(88, response.HomeScore);
        Assert.Equal(85, response.AwayScore);
        Assert.Equal("PeriodEnd", response.Source);
        Assert.Equal(21, response.HomeStats.PersonalFouls);
        Assert.Null(response.HomeStats.Points);
        Assert.Null(response.AwayStats.PersonalFouls);
        Assert.Equal(checkpoint.CreatedUtc, response.CreatedUtc);
        Assert.Equal(checkpoint.CorrectedUtc, response.CorrectedUtc);
    }

    // The checkpoint stats DTO reuses the TeamStatsDto field names, nullable.
    [Fact]
    public void CheckpointTeamStatsDto_MirrorsTeamStatsDtoFieldForField()
    {
        var teamStats = typeof(TeamStatsDto).GetProperties().Select(p => p.Name).OrderBy(n => n);
        var checkpointStats = typeof(CheckpointTeamStatsDto).GetProperties()
            .Where(p => p.PropertyType == typeof(int?))
            .Select(p => p.Name)
            .OrderBy(n => n);

        Assert.Equal(teamStats, checkpointStats);
    }

    [Fact]
    public void Mapping_RoundTripsEveryStatField()
    {
        var dto = new CheckpointTeamStatsDto();
        var value = 1;
        foreach (var p in typeof(CheckpointTeamStatsDto).GetProperties())
            p.SetValue(dto, value++);

        var request = new GameCheckpointRequest
        {
            Timing = new GameTimingDto { CurrentPeriod = 1, ClockRemainingSeconds = 0 },
            HomeScore = 1,
            AwayScore = 0,
            HomeStats = dto
        };
        var checkpoint = new GameCheckpoint
        {
            Id = Guid.NewGuid(), GameSessionId = Guid.NewGuid(), Source = CheckpointSource.Manual,
            CreatedUtc = DateTime.UtcNow, Entry = request.ToCheckpointEntry()
        };

        var back = checkpoint.ToResponse().HomeStats;

        foreach (var p in typeof(CheckpointTeamStatsDto).GetProperties())
            Assert.Equal(p.GetValue(dto), p.GetValue(back));
    }
}
