namespace CoachHoopsAI.Api.Contracts
{
    public class GameSessionResponse
    {
        public Guid Id { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime UpdatedUtc { get; set; }

        public string HomeTeamName { get; set; } = "";
        public string AwayTeamName { get; set; } = "";

        // "Home" or "Away" - the stored role.
        public string MyTeam { get; set; } = "";

        // Derived from MyTeam and the current team names, for convenience. Not stored.
        public string MyTeamName { get; set; } = "";
        public string OpponentTeamName { get; set; } = "";

        public DateOnly GameDate { get; set; }
        public GameFormatDto GameFormat { get; set; } = new();

        public string? Competition { get; set; }
        public string? Season { get; set; }
        public string? VenueName { get; set; }
        public string? City { get; set; }

        // "Unknown", "Yes", or "No".
        public string NeutralSite { get; set; } = "";

        public List<string> Officials { get; set; } = new();

        // M4B
        public bool PeriodEndCaptureEnabled { get; set; }

        // True once the game has a checkpoint: the format's regulation periods,
        // period length, and overtime length can no longer change.
        public bool FormatLocked { get; set; }
    }
}
