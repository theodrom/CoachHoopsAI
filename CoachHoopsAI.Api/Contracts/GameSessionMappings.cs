using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Api.Contracts
{
    public static class GameSessionMappings
    {
        // Explicit name matching rather than Enum.TryParse, which would also accept
        // numeric strings such as "0" or "7".
        public static bool TryParseTeamSide(string? value, out TeamSide side)
        {
            switch (value?.Trim().ToLowerInvariant())
            {
                case "home": side = TeamSide.Home; return true;
                case "away": side = TeamSide.Away; return true;
                default: side = default; return false;
            }
        }

        // Null/blank means "not recorded" and maps to Unknown - never to No.
        public static bool TryParseNeutralSite(string? value, out NeutralSiteStatus status)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                status = NeutralSiteStatus.Unknown;
                return true;
            }

            switch (value.Trim().ToLowerInvariant())
            {
                case "unknown": status = NeutralSiteStatus.Unknown; return true;
                case "yes": status = NeutralSiteStatus.Yes; return true;
                case "no": status = NeutralSiteStatus.No; return true;
                default: status = default; return false;
            }
        }

        // Assumes the request already passed GameSessionRequestValidator.
        public static GameSessionDetails ToGameSessionDetails(this GameSessionRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (!TryParseTeamSide(request.MyTeam, out var myTeam))
                throw new ArgumentException($"Invalid MyTeam value '{request.MyTeam}'.", nameof(request));

            if (!TryParseNeutralSite(request.NeutralSite, out var neutralSite))
                throw new ArgumentException($"Invalid NeutralSite value '{request.NeutralSite}'.", nameof(request));

            return new GameSessionDetails
            {
                HomeTeamName = request.HomeTeamName?.Trim() ?? throw new ArgumentException("HomeTeamName is required.", nameof(request)),
                AwayTeamName = request.AwayTeamName?.Trim() ?? throw new ArgumentException("AwayTeamName is required.", nameof(request)),
                MyTeam = myTeam,
                GameDate = request.GameDate ?? throw new ArgumentException("GameDate is required.", nameof(request)),
                GameFormat = AnalyzeGameMappings.ToGameFormat(request.GameFormat)
                    ?? throw new ArgumentException("GameFormat is required.", nameof(request)),
                Competition = TrimToNull(request.Competition),
                Season = TrimToNull(request.Season),
                VenueName = TrimToNull(request.VenueName),
                City = TrimToNull(request.City),
                NeutralSite = neutralSite,
                Officials = (request.Officials ?? new List<string>())
                    .Where(o => !string.IsNullOrWhiteSpace(o))
                    .Select(o => o.Trim())
                    .ToList(),
                PeriodEndCaptureEnabled = request.PeriodEndCaptureEnabled ?? true
            };
        }

        public static GameSessionResponse ToResponse(this GameSession session)
        {
            ArgumentNullException.ThrowIfNull(session);
            var d = session.Details;

            return new GameSessionResponse
            {
                Id = session.Id,
                CreatedUtc = session.CreatedUtc,
                UpdatedUtc = session.UpdatedUtc,
                HomeTeamName = d.HomeTeamName,
                AwayTeamName = d.AwayTeamName,
                MyTeam = d.MyTeam.ToString(),
                MyTeamName = d.MyTeamName,
                OpponentTeamName = d.OpponentTeamName,
                GameDate = d.GameDate,
                GameFormat = ToGameFormatDto(d.GameFormat),
                Competition = d.Competition,
                Season = d.Season,
                VenueName = d.VenueName,
                City = d.City,
                NeutralSite = d.NeutralSite.ToString(),
                Officials = d.Officials.ToList(),
                PeriodEndCaptureEnabled = d.PeriodEndCaptureEnabled,
                FormatLocked = session.FormatLocked
            };
        }

        private static GameFormatDto ToGameFormatDto(GameFormat format) => new()
        {
            RegulationPeriods = format.RegulationPeriods,
            RegulationPeriodMinutes = format.RegulationPeriodMinutes,
            OvertimePeriodMinutes = format.OvertimePeriodMinutes,
            Name = format.Name
        };

        private static string? TrimToNull(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
