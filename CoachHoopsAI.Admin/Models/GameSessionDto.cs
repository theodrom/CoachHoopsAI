namespace CoachHoopsAI.Admin.Models;

/// <summary>
/// Mirrors <c>GameSessionResponse</c> as returned by <c>/api/game-sessions</c>.
/// </summary>
public sealed class GameSessionDto
{
    public Guid Id { get; init; }
    public DateTime CreatedUtc { get; init; }
    public DateTime UpdatedUtc { get; init; }

    public string HomeTeamName { get; init; } = "";
    public string AwayTeamName { get; init; } = "";

    /// <summary>"Home" or "Away" - the stored role.</summary>
    public string MyTeam { get; init; } = "";
    public string MyTeamName { get; init; } = "";
    public string OpponentTeamName { get; init; } = "";

    public DateOnly GameDate { get; init; }
    public GameFormatDto GameFormat { get; init; } = new();

    public string? Competition { get; init; }
    public string? Season { get; init; }
    public string? VenueName { get; init; }
    public string? City { get; init; }

    /// <summary>"Unknown", "Yes", or "No".</summary>
    public string NeutralSite { get; init; } = "Unknown";

    public List<string> Officials { get; init; } = new();

    /// <summary>M4B: confirm each period end with a 0:00 checkpoint (default on).</summary>
    public bool PeriodEndCaptureEnabled { get; init; } = true;

    /// <summary>True once the game has a checkpoint: the format's time structure can no longer change.</summary>
    public bool FormatLocked { get; init; }
}
