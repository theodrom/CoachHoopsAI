using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Repositories
{
    public sealed class GameSessionRepository(CoachHoopsAIDbContext db) : IGameSessionRepository
    {
        public async Task AddAsync(GameSession session)
        {
            var entity = new GameSessionEntity
            {
                Id = session.Id,
                CreatedUtc = session.CreatedUtc
            };
            Apply(session, entity);

            db.GameSessions.Add(entity);
            await db.SaveChangesAsync();
        }

        public async Task<GameSession?> GetByIdAsync(Guid id)
        {
            var entity = await db.GameSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            return entity == null ? null : ToDomain(entity);
        }

        public async Task<GameSessionWriteStatus> UpdateAsync(GameSession session)
        {
            var entity = await db.GameSessions.FirstOrDefaultAsync(x => x.Id == session.Id);
            if (entity == null)
                return GameSessionWriteStatus.NotFound;

            // The caller checked the format-lock rule against session.FormatLocked. If
            // the stored value already differs, that check is stale.
            if (entity.FormatLocked != session.FormatLocked)
                return GameSessionWriteStatus.Conflict;

            // Id, CreatedUtc, and FormatLocked are deliberately left untouched.
            Apply(session, entity);

            try
            {
                // FormatLocked is a concurrency token: the UPDATE matches only while it
                // still holds the value read above. A first checkpoint committing in
                // between (it locks this row) makes the UPDATE match no row.
                await db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return await db.GameSessions.AnyAsync(x => x.Id == session.Id)
                    ? GameSessionWriteStatus.Conflict
                    : GameSessionWriteStatus.NotFound;
            }

            return GameSessionWriteStatus.Updated;
        }

        public async Task<PagedResult<GameSession>> ListAsync(int page, int pageSize)
        {
            pageSize = Math.Clamp(pageSize, 1, 100);
            page = page < 1 ? 1 : page;

            var query = db.GameSessions.AsNoTracking();
            var total = await query.CountAsync();

            var entities = await query
                .OrderByDescending(x => x.GameDate)
                .ThenByDescending(x => x.CreatedUtc)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return new PagedResult<GameSession>
            {
                Page = page,
                PageSize = pageSize,
                Total = total,
                Items = entities.Select(ToDomain).ToList()
            };
        }

        private static void Apply(GameSession session, GameSessionEntity entity)
        {
            var d = session.Details;

            entity.UpdatedUtc = session.UpdatedUtc;
            entity.HomeTeamName = d.HomeTeamName;
            entity.AwayTeamName = d.AwayTeamName;
            entity.MyTeamSide = d.MyTeam;
            entity.GameDate = d.GameDate;
            entity.RegulationPeriods = d.GameFormat.RegulationPeriods;
            entity.RegulationPeriodMinutes = d.GameFormat.RegulationPeriodMinutes;
            entity.OvertimePeriodMinutes = d.GameFormat.OvertimePeriodMinutes;
            entity.GameFormatName = d.GameFormat.Name;
            entity.Competition = d.Competition;
            entity.Season = d.Season;
            entity.VenueName = d.VenueName;
            entity.City = d.City;
            entity.NeutralSite = d.NeutralSite;
            entity.Officials = d.Officials.ToList();
            entity.PeriodEndCaptureEnabled = d.PeriodEndCaptureEnabled;
        }

        private static GameSession ToDomain(GameSessionEntity e) => new()
        {
            Id = e.Id,
            CreatedUtc = e.CreatedUtc,
            UpdatedUtc = e.UpdatedUtc,
            FormatLocked = e.FormatLocked,
            Details = new GameSessionDetails
            {
                HomeTeamName = e.HomeTeamName,
                AwayTeamName = e.AwayTeamName,
                MyTeam = e.MyTeamSide,
                GameDate = e.GameDate,
                GameFormat = new GameFormat
                {
                    RegulationPeriods = e.RegulationPeriods,
                    RegulationPeriodMinutes = e.RegulationPeriodMinutes,
                    OvertimePeriodMinutes = e.OvertimePeriodMinutes,
                    Name = e.GameFormatName
                },
                Competition = e.Competition,
                Season = e.Season,
                VenueName = e.VenueName,
                City = e.City,
                NeutralSite = e.NeutralSite,
                Officials = e.Officials.ToList(),
                PeriodEndCaptureEnabled = e.PeriodEndCaptureEnabled
            }
        };
    }
}
