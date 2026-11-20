namespace CoachHoopsAI.Admin.Models;

/// <summary>
/// Mirrors <c>GameSessionRequest</c>: the body for creating (POST) and updating (PUT)
/// a game session.
/// </summary>
public sealed class GameSessionRequestDto
{
    public string? HomeTeamName { get; init; }
    public string? AwayTeamName { get; init; }
    public string? MyTeam { get; init; }
    public DateOnly? GameDate { get; init; }
    public GameFormatDto? GameFormat { get; init; }

    public string? Competition { get; init; }
    public string? Season { get; init; }
    public string? VenueName { get; init; }
    public string? City { get; init; }
    public string? NeutralSite { get; init; }
    public List<string>? Officials { get; init; }
    public bool? PeriodEndCaptureEnabled { get; init; }
}
