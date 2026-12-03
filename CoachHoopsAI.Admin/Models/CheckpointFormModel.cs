using System.ComponentModel.DataAnnotations;
using CoachHoopsAI.Admin.Helpers;

namespace CoachHoopsAI.Admin.Models;

/// <summary>
/// Backing model for the checkpoint form (save and correct). Quick client-side checks
/// only; the API validates the period and clock against the game's format, the
/// box-score consistency, and one-checkpoint-per-moment, and its errors are shown.
/// </summary>
public sealed class CheckpointFormModel
{
    [Range(1, 99, ErrorMessage = "Choose a period.")]
    public int Period { get; set; } = 1;

    // As typed: 2-4 digits ("745") or m:ss. The page checks it against the selected
    // period (ClockEntry) and normalizes it to m:ss when the field loses focus or on save.
    [Required(ErrorMessage = "Enter the clock remaining, e.g. 400 for 4:00.")]
    public string? Clock { get; set; }

    [Required(ErrorMessage = "Enter the home score.")]
    [Range(0, 999, ErrorMessage = "Score must be between 0 and 999.")]
    public int? HomeScore { get; set; }

    [Required(ErrorMessage = "Enter the away score.")]
    [Range(0, 999, ErrorMessage = "Score must be between 0 and 999.")]
    public int? AwayScore { get; set; }

    public CheckpointTeamStatsDto HomeStats { get; set; } = new();
    public CheckpointTeamStatsDto AwayStats { get; set; } = new();

    public bool HasStats => HomeStats.HasAnyValue || AwayStats.HasAnyValue;

    /// <param name="revision">For a correction: the revision of the checkpoint being edited.</param>
    public GameCheckpointRequestDto ToRequest(string? source = null, int? revision = null) => new()
    {
        Revision = revision,
        Timing = new GameTimingDto
        {
            CurrentPeriod = Period,
            ClockRemainingSeconds = ClockEntry.TryParse(Clock, out var seconds) ? seconds : 0
        },
        HomeScore = HomeScore,
        AwayScore = AwayScore,
        // Unknown sides are omitted entirely; known counts are sent as-is. Copies, so
        // the request is a snapshot that later form edits cannot change.
        HomeStats = HomeStats.HasAnyValue ? HomeStats.Clone() : null,
        AwayStats = AwayStats.HasAnyValue ? AwayStats.Clone() : null,
        Source = source
    };

    public static CheckpointFormModel FromCheckpoint(GameCheckpointDto c) => new()
    {
        Period = c.Timing.CurrentPeriod,
        Clock = DisplayFormatting.FormatClock(c.Timing.ClockRemainingSeconds),
        HomeScore = c.HomeScore,
        AwayScore = c.AwayScore,
        HomeStats = c.HomeStats.Clone(),
        AwayStats = c.AwayStats.Clone()
    };
}
