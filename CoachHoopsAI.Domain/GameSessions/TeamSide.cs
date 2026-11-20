namespace CoachHoopsAI.Domain.GameSessions
{
    // Which designated side of a game a team is on. Persisted by name (not ordinal),
    // so adding a member later can never change the meaning of a stored row.
    public enum TeamSide
    {
        Home,
        Away
    }
}
