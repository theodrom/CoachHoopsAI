using CoachHoopsAI.Domain.GameContext;

namespace CoachHoopsAI.Domain.GameSessions
{
    // The coach-editable description of a game session: everything except its
    // identity and timestamps. Creating a session and updating one both take a full
    // GameSessionDetails, so an update can never change the session's Id.
    //
    // MyTeam is stored as an explicit side (Home/Away), never inferred from a name or
    // from display order, so it stays correct when a team name is edited.
    public sealed record GameSessionDetails
    {
        public required string HomeTeamName { get; init; }
        public required string AwayTeamName { get; init; }
        public required TeamSide MyTeam { get; init; }
        public required DateOnly GameDate { get; init; }

        // Reuses the same GameFormat as analyses. Independent of competition Level.
        public required GameFormat GameFormat { get; init; }

        public string? Competition { get; init; }
        public string? Season { get; init; }
        public string? VenueName { get; init; }
        public string? City { get; init; }
        public NeutralSiteStatus NeutralSite { get; init; } = NeutralSiteStatus.Unknown;
        public IReadOnlyList<string> Officials { get; init; } = Array.Empty<string>();

        // M4B: whether the coach confirms each period end, which saves a 0:00
        // checkpoint for that period. On by default; the coach can turn it off per
        // game (e.g. EasyBasket games where it is unnecessary). A session has no
        // competition Level, so this is never inferred from one. Manual checkpoints
        // are available either way.
        public bool PeriodEndCaptureEnabled { get; init; } = true;

        public TeamSide OpponentSide => MyTeam == TeamSide.Home ? TeamSide.Away : TeamSide.Home;

        public string TeamName(TeamSide side) => side == TeamSide.Home ? HomeTeamName : AwayTeamName;

        public string MyTeamName => TeamName(MyTeam);
        public string OpponentTeamName => TeamName(OpponentSide);
    }
}
