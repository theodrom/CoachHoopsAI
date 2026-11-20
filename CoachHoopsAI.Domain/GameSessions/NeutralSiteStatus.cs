namespace CoachHoopsAI.Domain.GameSessions
{
    // Whether a game is played at a neutral site. Unknown means "not recorded" and is
    // deliberately distinct from an explicit No - it is never collapsed into No.
    // A neutral-site game still has a designated Home and Away team.
    // Persisted by name (not ordinal).
    public enum NeutralSiteStatus
    {
        Unknown,
        Yes,
        No
    }
}
