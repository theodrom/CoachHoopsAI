namespace CoachHoopsAI.Admin.Models;

/// <summary>Mirrors <c>GameReviewResponse</c> from <c>/api/game-sessions/{id}/review</c>.</summary>
public sealed class GameReviewDto
{
    public GameSessionDto Game { get; init; } = new();
    public List<ReviewTimelineEntryDto> Timeline { get; init; } = new();
    public bool CanCompare { get; init; }

    public VerificationSummaryDto Verification { get; init; } = new();
}

/// <summary>Mirrors <c>VerificationSummaryResponse</c>: staff verification across the game's checkpoints.</summary>
public sealed class VerificationSummaryDto
{
    public int Total { get; init; }
    public int Verified { get; init; }
    public int NotVerified { get; init; }
    public int ChangedSinceVerified { get; init; }
    public int NeedsVerification { get; init; }
    public bool AllVerified { get; init; }
}

public sealed class ReviewTimelineEntryDto
{
    public GameCheckpointDto Checkpoint { get; init; } = new();
    public int ElapsedGameSeconds { get; init; }
    public int? SincePreviousSeconds { get; init; }
    public int MyTeamMargin { get; init; }
    public bool ScoreDecreasedSincePrevious { get; init; }
}

/// <summary>
/// Mirrors <c>CheckpointComparisonResponse</c>. Every number is computed by the API
/// (Domain <c>GameReviewCalculator</c>); the page only formats it.
/// </summary>
public sealed class CheckpointComparisonDto
{
    public GameCheckpointDto From { get; init; } = new();
    public GameCheckpointDto To { get; init; } = new();
    public int FromElapsedGameSeconds { get; init; }
    public int ToElapsedGameSeconds { get; init; }
    public int ElapsedGameSeconds { get; init; }
    public string MyTeam { get; init; } = "";
    public bool ScoresConsistent { get; init; }
    public List<string> DecreasedScoreSides { get; init; } = new();
    public int? HomePoints { get; init; }
    public int? AwayPoints { get; init; }
    public int? MyTeamPoints { get; init; }
    public int? OpponentPoints { get; init; }
    public int FromMyTeamMargin { get; init; }
    public int ToMyTeamMargin { get; init; }
    public int? MyTeamMarginChange { get; init; }
    public IntervalTeamStatsDto HomeStats { get; init; } = new();
    public IntervalTeamStatsDto AwayStats { get; init; } = new();
}

public sealed class IntervalTeamStatsDto
{
    public List<IntervalCountDto> Counts { get; init; } = new();
    public IntervalPercentageDto FieldGoalPercentage { get; init; } = new();
    public IntervalPercentageDto ThreePointPercentage { get; init; } = new();
    public IntervalPercentageDto FreeThrowPercentage { get; init; } = new();

    public IntervalCountDto? Count(string stat) => Counts.FirstOrDefault(c => c.Stat == stat);
}

public sealed class IntervalCountDto
{
    public string Stat { get; init; } = "";
    public int? From { get; init; }
    public int? To { get; init; }
    public int? Value { get; init; }

    /// <summary>"Known", "Unknown", or "Decreased".</summary>
    public string Status { get; init; } = "";
}

public sealed class IntervalPercentageDto
{
    /// <summary>"Available", "NoAttempts", "Unknown", or "Inconsistent".</summary>
    public string Status { get; init; } = "";
    public double? Value { get; init; }
}
