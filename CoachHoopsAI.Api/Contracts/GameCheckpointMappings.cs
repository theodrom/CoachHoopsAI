using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;

namespace CoachHoopsAI.Api.Contracts
{
    public static class GameCheckpointMappings
    {
        // Null/blank means a manual save. Explicit name matching rather than
        // Enum.TryParse, which would also accept numeric strings.
        public static bool TryParseSource(string? value, out CheckpointSource source)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                source = CheckpointSource.Manual;
                return true;
            }

            switch (value.Trim().ToLowerInvariant())
            {
                case "manual": source = CheckpointSource.Manual; return true;
                case "periodend": source = CheckpointSource.PeriodEnd; return true;
                default: source = default; return false;
            }
        }

        // Assumes the request already passed its validator.
        public static CheckpointEntry ToCheckpointEntry(this GameCheckpointRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            var timing = request.Timing ?? throw new ArgumentException("Timing is required.", nameof(request));

            return new CheckpointEntry
            {
                Timing = new GameTiming
                {
                    CurrentPeriod = timing.CurrentPeriod,
                    ClockRemaining = TimeSpan.FromSeconds(timing.ClockRemainingSeconds)
                },
                HomeScore = request.HomeScore ?? throw new ArgumentException("HomeScore is required.", nameof(request)),
                AwayScore = request.AwayScore ?? throw new ArgumentException("AwayScore is required.", nameof(request)),
                HomeStats = ToStats(request.HomeStats),
                AwayStats = ToStats(request.AwayStats)
            };
        }

        public static CheckpointSource ToSource(this CreateGameCheckpointRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return TryParseSource(request.Source, out var source)
                ? source
                : throw new ArgumentException($"Invalid Source value '{request.Source}'.", nameof(request));
        }

        public static GameCheckpointResponse ToResponse(this GameCheckpoint checkpoint)
        {
            ArgumentNullException.ThrowIfNull(checkpoint);
            var e = checkpoint.Entry;

            return new GameCheckpointResponse
            {
                Id = checkpoint.Id,
                GameSessionId = checkpoint.GameSessionId,
                Timing = new GameTimingDto
                {
                    CurrentPeriod = e.Timing.CurrentPeriod,
                    ClockRemainingSeconds = (int)e.Timing.ClockRemaining.TotalSeconds
                },
                HomeScore = e.HomeScore,
                AwayScore = e.AwayScore,
                HomeStats = ToDto(e.HomeStats),
                AwayStats = ToDto(e.AwayStats),
                Source = checkpoint.Source.ToString(),
                CreatedUtc = checkpoint.CreatedUtc,
                CorrectedUtc = checkpoint.CorrectedUtc,
                Revision = checkpoint.Revision,
                Verification = new CheckpointVerificationResponse
                {
                    Status = checkpoint.VerificationStatus.ToString(),
                    VerifiedRevision = checkpoint.Verification?.Revision,
                    VerifiedUtc = checkpoint.Verification?.VerifiedUtc
                }
            };
        }

        private static CheckpointTeamStats ToStats(CheckpointTeamStatsDto? dto) => dto == null
            ? CheckpointTeamStats.Unknown
            : new CheckpointTeamStats
            {
                Points = dto.Points,
                FieldGoalsMade = dto.FieldGoalsMade,
                FieldGoalsAttempted = dto.FieldGoalsAttempted,
                ThreePointsMade = dto.ThreePointsMade,
                ThreePointsAttempted = dto.ThreePointsAttempted,
                FreeThrowsMade = dto.FreeThrowsMade,
                FreeThrowsAttempted = dto.FreeThrowsAttempted,
                OffensiveRebounds = dto.OffensiveRebounds,
                DefensiveRebounds = dto.DefensiveRebounds,
                Assists = dto.Assists,
                Turnovers = dto.Turnovers,
                Steals = dto.Steals,
                Blocks = dto.Blocks,
                PersonalFouls = dto.PersonalFouls
            };

        private static CheckpointTeamStatsDto ToDto(CheckpointTeamStats s) => new()
        {
            Points = s.Points,
            FieldGoalsMade = s.FieldGoalsMade,
            FieldGoalsAttempted = s.FieldGoalsAttempted,
            ThreePointsMade = s.ThreePointsMade,
            ThreePointsAttempted = s.ThreePointsAttempted,
            FreeThrowsMade = s.FreeThrowsMade,
            FreeThrowsAttempted = s.FreeThrowsAttempted,
            OffensiveRebounds = s.OffensiveRebounds,
            DefensiveRebounds = s.DefensiveRebounds,
            Assists = s.Assists,
            Turnovers = s.Turnovers,
            Steals = s.Steals,
            Blocks = s.Blocks,
            PersonalFouls = s.PersonalFouls
        };
    }
}
