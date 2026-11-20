namespace CoachHoopsAI.Api.Contracts
{
    // Body for both POST /api/game-sessions (create) and PUT /api/game-sessions/{id}
    // (update). An update is a full replacement of the details; the Id comes from the
    // route and is never taken from the body.
    public class GameSessionRequest
    {
        // Required
        public string? HomeTeamName { get; set; }
        public string? AwayTeamName { get; set; }

        // "Home" or "Away" (case-insensitive). The coach's own team.
        public string? MyTeam { get; set; }

        public DateOnly? GameDate { get; set; }
        public GameFormatDto? GameFormat { get; set; }

        // Optional
        public string? Competition { get; set; }
        public string? Season { get; set; }
        public string? VenueName { get; set; }
        public string? City { get; set; }

        // "Yes", "No", or "Unknown" (case-insensitive). Omitted/null means "Unknown".
        public string? NeutralSite { get; set; }

        public List<string>? Officials { get; set; }

        // M4B: confirm each period end with a 0:00 checkpoint. Omitted/null means
        // enabled (the default); false is the coach's per-game opt-out.
        public bool? PeriodEndCaptureEnabled { get; set; }
    }
}
