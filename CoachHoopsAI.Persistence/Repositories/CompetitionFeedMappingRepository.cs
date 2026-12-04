using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;
using CoachHoopsAI.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Repositories
{
    // Competition feed mappings. A unique index on (ProviderId, ExternalCompetitionId,
    // Season) keeps one mapping per provider competition and season, even when two adds
    // race. An update is one conditional UPDATE ... WHERE Version = @expected, so an edit
    // or switch made from an older version never overwrites a newer one.
    public sealed class CompetitionFeedMappingRepository(CoachHoopsAIDbContext db) : ICompetitionFeedMappingRepository
    {
        public async Task<IReadOnlyList<CompetitionFeedMapping>> ListAsync()
        {
            var entities = await db.CompetitionFeedMappings.AsNoTracking()
                .OrderBy(x => x.Country)
                .ThenBy(x => x.CompetitionName)
                .ThenByDescending(x => x.Season)
                .ThenBy(x => x.Id)
                .ToListAsync();
            return entities.Select(ToDomain).ToList();
        }

        public async Task<CompetitionFeedMapping?> GetAsync(Guid id)
        {
            var entity = await db.CompetitionFeedMappings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            return entity is null ? null : ToDomain(entity);
        }

        public async Task<CompetitionFeedMapping?> FindByKeyAsync(string providerId, string externalCompetitionId, string? season)
        {
            var seasonKey = season ?? "";
            var entity = await db.CompetitionFeedMappings.AsNoTracking().FirstOrDefaultAsync(x =>
                x.ProviderId == providerId && x.ExternalCompetitionId == externalCompetitionId && x.Season == seasonKey);
            return entity is null ? null : ToDomain(entity);
        }

        public async Task<CompetitionFeedWriteStatus> AddAsync(CompetitionFeedMapping mapping)
        {
            ArgumentNullException.ThrowIfNull(mapping);

            db.CompetitionFeedMappings.Add(ToEntity(mapping));
            try
            {
                await db.SaveChangesAsync();
                return CompetitionFeedWriteStatus.Written;
            }
            catch (DbUpdateException ex) when (DbExceptions.IsUniqueViolation(ex))
            {
                return CompetitionFeedWriteStatus.DuplicateKey;
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        public async Task<CompetitionFeedWriteStatus> UpdateAsync(CompetitionFeedMapping mapping, int expectedVersion)
        {
            ArgumentNullException.ThrowIfNull(mapping);
            var d = mapping.Details;
            var season = d.Season ?? "";

            try
            {
                var rows = await db.CompetitionFeedMappings
                    .Where(x => x.Id == mapping.Id && x.Version == expectedVersion)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.CompetitionName, d.CompetitionName)
                        .SetProperty(x => x.Country, d.Country)
                        .SetProperty(x => x.Season, season)
                        .SetProperty(x => x.ProviderId, d.ProviderId)
                        .SetProperty(x => x.ExternalCompetitionId, d.ExternalCompetitionId)
                        .SetProperty(x => x.Enabled, mapping.Enabled)
                        .SetProperty(x => x.Version, mapping.Version)
                        .SetProperty(x => x.UpdatedUtc, mapping.UpdatedUtc));

                return rows == 1 ? CompetitionFeedWriteStatus.Written : CompetitionFeedWriteStatus.VersionChanged;
            }
            catch (Exception ex) when (DbExceptions.IsUniqueViolation(ex))
            {
                return CompetitionFeedWriteStatus.DuplicateKey;
            }
        }

        private static CompetitionFeedMappingEntity ToEntity(CompetitionFeedMapping m) => new()
        {
            Id = m.Id,
            CompetitionName = m.Details.CompetitionName,
            Country = m.Details.Country,
            Season = m.Details.Season ?? "",
            ProviderId = m.Details.ProviderId,
            ExternalCompetitionId = m.Details.ExternalCompetitionId,
            Enabled = m.Enabled,
            Version = m.Version,
            CreatedUtc = m.CreatedUtc,
            UpdatedUtc = m.UpdatedUtc
        };

        private static CompetitionFeedMapping ToDomain(CompetitionFeedMappingEntity e) => new()
        {
            Id = e.Id,
            Details = new CompetitionFeedMappingDetails
            {
                CompetitionName = e.CompetitionName,
                Country = e.Country,
                Season = e.Season.Length == 0 ? null : e.Season,
                ProviderId = e.ProviderId,
                ExternalCompetitionId = e.ExternalCompetitionId
            },
            Enabled = e.Enabled,
            Version = e.Version,
            CreatedUtc = e.CreatedUtc,
            UpdatedUtc = e.UpdatedUtc
        };
    }
}
