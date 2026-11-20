using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Persistence.Entities
{
    // One row per game session (M4A). Unlike AnalysisRecordEntity this row is mutable:
    // a coach completes or corrects the details later, under the same Id.
    public sealed class GameSessionEntity
    {
        public Guid Id { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime UpdatedUtc { get; set; }

        public string HomeTeamName { get; set; } = "";
        public string AwayTeamName { get; set; } = "";

        // Stored explicitly (as "Home"/"Away"), never derived from a team name.
        public TeamSide MyTeamSide { get; set; }

        public DateOnly GameDate { get; set; }

        // GameFormat, flattened into columns.
        public int RegulationPeriods { get; set; }
        public int RegulationPeriodMinutes { get; set; }
        public int OvertimePeriodMinutes { get; set; }
        public string? GameFormatName { get; set; }

        public string? Competition { get; set; }
        public string? Season { get; set; }
        public string? VenueName { get; set; }
        public string? City { get; set; }

        // Stored as "Unknown"/"Yes"/"No".
        public NeutralSiteStatus NeutralSite { get; set; } = NeutralSiteStatus.Unknown;

        // Officials' names, stored as a JSON array in a text column.
        public List<string> Officials { get; set; } = new();
    }
}
