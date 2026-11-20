using System.ComponentModel.DataAnnotations;

namespace CoachHoopsAI.Admin.Models;

/// <summary>
/// Backing model for the game setup/edit form. Client-side checks mirror the API's
/// required fields and length limits for quick feedback; the API remains the
/// authority and its validation errors are shown as well.
/// </summary>
public sealed class GameSessionFormModel
{
    public const string Home = "Home";
    public const string Away = "Away";

    [Required(ErrorMessage = "Enter the home team.")]
    [StringLength(80)]
    public string? HomeTeamName { get; set; }

    [Required(ErrorMessage = "Enter the away team.")]
    [StringLength(80)]
    public string? AwayTeamName { get; set; }

    // No default: the coach must pick a side explicitly.
    [Required(ErrorMessage = "Choose which side is your team.")]
    public string? MyTeam { get; set; }

    [Required(ErrorMessage = "Enter the game date.")]
    public DateOnly? GameDate { get; set; }

    public GameFormatDto GameFormat { get; set; } = new();

    [StringLength(120)]
    public string? Competition { get; set; }

    [StringLength(20)]
    public string? Season { get; set; }

    [StringLength(120)]
    public string? VenueName { get; set; }

    [StringLength(80)]
    public string? City { get; set; }

    public string NeutralSite { get; set; } = "Unknown";

    /// <summary>One official per line.</summary>
    public string? OfficialsText { get; set; }

    /// <summary>M4B: confirm each period end with a 0:00 checkpoint. On by default; the per-game opt-out.</summary>
    public bool PeriodEndCaptureEnabled { get; set; } = true;

    /// <summary>Read-only: the game has checkpoints, so the format's time structure is fixed.</summary>
    public bool FormatLocked { get; set; }

    public bool HasOptionalDetails =>
        !string.IsNullOrWhiteSpace(Competition)
        || !string.IsNullOrWhiteSpace(Season)
        || !string.IsNullOrWhiteSpace(VenueName)
        || !string.IsNullOrWhiteSpace(City)
        || NeutralSite != "Unknown"
        || !string.IsNullOrWhiteSpace(OfficialsText);

    public GameSessionRequestDto ToRequest() => new()
    {
        HomeTeamName = HomeTeamName,
        AwayTeamName = AwayTeamName,
        MyTeam = MyTeam,
        GameDate = GameDate,
        GameFormat = GameFormat,
        Competition = Competition,
        Season = Season,
        VenueName = VenueName,
        City = City,
        NeutralSite = NeutralSite,
        Officials = (OfficialsText ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList(),
        PeriodEndCaptureEnabled = PeriodEndCaptureEnabled
    };

    public static GameSessionFormModel FromSession(GameSessionDto s) => new()
    {
        HomeTeamName = s.HomeTeamName,
        AwayTeamName = s.AwayTeamName,
        MyTeam = s.MyTeam,
        GameDate = s.GameDate,
        GameFormat = new GameFormatDto
        {
            RegulationPeriods = s.GameFormat.RegulationPeriods,
            RegulationPeriodMinutes = s.GameFormat.RegulationPeriodMinutes,
            OvertimePeriodMinutes = s.GameFormat.OvertimePeriodMinutes,
            Name = s.GameFormat.Name
        },
        Competition = s.Competition,
        Season = s.Season,
        VenueName = s.VenueName,
        City = s.City,
        NeutralSite = s.NeutralSite,
        OfficialsText = string.Join("\n", s.Officials),
        PeriodEndCaptureEnabled = s.PeriodEndCaptureEnabled,
        FormatLocked = s.FormatLocked
    };
}
