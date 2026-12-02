namespace CoachHoopsAI.Admin.Models;

/// <summary>
/// Mirrors <c>GameCheckpointResponse</c> from <c>/api/game-sessions/{id}/checkpoints</c>.
/// Scores and stats are always the designated Home and Away sides.
/// </summary>
public sealed class GameCheckpointDto
{
    public Guid Id { get; init; }
    public Guid GameSessionId { get; init; }
    public GameTimingDto Timing { get; init; } = new();
    public int HomeScore { get; init; }
    public int AwayScore { get; init; }
    public CheckpointTeamStatsDto HomeStats { get; init; } = new();
    public CheckpointTeamStatsDto AwayStats { get; init; } = new();

    /// <summary>"Manual" or "PeriodEnd".</summary>
    public string Source { get; init; } = "";

    public DateTime CreatedUtc { get; init; }
    public DateTime? CorrectedUtc { get; init; }

    /// <summary>Version of the recorded data; sent back when verifying it.</summary>
    public int Revision { get; init; }

    public CheckpointVerificationDto Verification { get; init; } = new();
}

/// <summary>
/// Staff verification status as computed by the API. Distinct from a "PeriodEnd"
/// <see cref="GameCheckpointDto.Source"/>, which is only how the checkpoint was captured.
/// </summary>
public sealed class CheckpointVerificationDto
{
    public const string NotVerified = "NotVerified";
    public const string Verified = "Verified";
    public const string ChangedSinceVerified = "ChangedSinceVerified";

    /// <summary>"NotVerified", "Verified", or "ChangedSinceVerified".</summary>
    public string Status { get; init; } = NotVerified;

    public int? VerifiedRevision { get; init; }
    public DateTime? VerifiedUtc { get; init; }

    public bool IsVerified => Status == Verified;
}

/// <summary>
/// Optional cumulative box-score counts for one side. Null means "not recorded".
/// Same field names as <see cref="TeamStatsDto"/>.
/// </summary>
public sealed class CheckpointTeamStatsDto
{
    public int? Points { get; set; }
    public int? FieldGoalsMade { get; set; }
    public int? FieldGoalsAttempted { get; set; }
    public int? ThreePointsMade { get; set; }
    public int? ThreePointsAttempted { get; set; }
    public int? FreeThrowsMade { get; set; }
    public int? FreeThrowsAttempted { get; set; }
    public int? OffensiveRebounds { get; set; }
    public int? DefensiveRebounds { get; set; }
    public int? Assists { get; set; }
    public int? Turnovers { get; set; }
    public int? Steals { get; set; }
    public int? Blocks { get; set; }
    public int? PersonalFouls { get; set; }

    /// <summary>The stat rows the checkpoint form shows, in box-score order.</summary>
    public static IReadOnlyList<(string Label, Func<CheckpointTeamStatsDto, int?> Get, Action<CheckpointTeamStatsDto, int?> Set)> Fields { get; } =
    [
        ("Points", s => s.Points, (s, v) => s.Points = v),
        ("FG made", s => s.FieldGoalsMade, (s, v) => s.FieldGoalsMade = v),
        ("FG attempted", s => s.FieldGoalsAttempted, (s, v) => s.FieldGoalsAttempted = v),
        ("3P made", s => s.ThreePointsMade, (s, v) => s.ThreePointsMade = v),
        ("3P attempted", s => s.ThreePointsAttempted, (s, v) => s.ThreePointsAttempted = v),
        ("FT made", s => s.FreeThrowsMade, (s, v) => s.FreeThrowsMade = v),
        ("FT attempted", s => s.FreeThrowsAttempted, (s, v) => s.FreeThrowsAttempted = v),
        ("Offensive rebounds", s => s.OffensiveRebounds, (s, v) => s.OffensiveRebounds = v),
        ("Defensive rebounds", s => s.DefensiveRebounds, (s, v) => s.DefensiveRebounds = v),
        ("Assists", s => s.Assists, (s, v) => s.Assists = v),
        ("Turnovers", s => s.Turnovers, (s, v) => s.Turnovers = v),
        ("Steals", s => s.Steals, (s, v) => s.Steals = v),
        ("Blocks", s => s.Blocks, (s, v) => s.Blocks = v),
        ("Personal fouls", s => s.PersonalFouls, (s, v) => s.PersonalFouls = v)
    ];

    public bool HasAnyValue => Fields.Any(f => f.Get(this).HasValue);

    public CheckpointTeamStatsDto Clone()
    {
        var copy = new CheckpointTeamStatsDto();
        foreach (var f in Fields)
            f.Set(copy, f.Get(this));
        return copy;
    }
}

/// <summary>
/// Body for saving (POST, with <see cref="Source"/>) and correcting (PUT, Source
/// ignored) a checkpoint.
/// </summary>
public sealed class GameCheckpointRequestDto
{
    public GameTimingDto? Timing { get; init; }
    public int? HomeScore { get; init; }
    public int? AwayScore { get; init; }
    public CheckpointTeamStatsDto? HomeStats { get; init; }
    public CheckpointTeamStatsDto? AwayStats { get; init; }
    public string? Source { get; init; }

    /// <summary>
    /// Correction (PUT) only: the revision of the checkpoint that was opened for editing.
    /// The API refuses the correction (409 with the current checkpoint) if it has changed.
    /// </summary>
    public int? Revision { get; init; }
}
