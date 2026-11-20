using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Domain.GameCheckpoints
{
    // What the coach records at a checkpoint: the moment (period + clock remaining)
    // and the cumulative score for both designated sides, plus optional cumulative
    // box-score counts. Saving and correcting a checkpoint both take a full entry.
    //
    // Everything is stored against Home and Away. MyTeam only changes how a coach
    // sees the numbers, so changing it later never rewrites a checkpoint.
    //
    // Value equality is the definition of "the same data": a repeated save of an
    // equal entry is a safe no-op, while a different entry at the same moment is a
    // conflict.
    public sealed record CheckpointEntry
    {
        // Sequential period (1..RegulationPeriods, then OT1, OT2, ...) and the clock
        // remaining in it.
        public required GameTiming Timing { get; init; }

        public required int HomeScore { get; init; }
        public required int AwayScore { get; init; }

        public CheckpointTeamStats HomeStats { get; init; } = CheckpointTeamStats.Unknown;
        public CheckpointTeamStats AwayStats { get; init; } = CheckpointTeamStats.Unknown;

        public int Score(TeamSide side) => side == TeamSide.Home ? HomeScore : AwayScore;

        public CheckpointTeamStats Stats(TeamSide side) => side == TeamSide.Home ? HomeStats : AwayStats;

        // Two entries are at the same moment when period and clock match. End of Q2
        // (period 2, 0:00) and start of Q3 (period 3, full clock) share an elapsed
        // game time but are different moments.
        public bool IsSameMomentAs(CheckpointEntry other)
        {
            ArgumentNullException.ThrowIfNull(other);
            return Timing == other.Timing;
        }
    }
}
