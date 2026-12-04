using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;

namespace CoachHoopsAI.Application.Interfaces
{
    public interface ICompetitionFeedMappingRepository
    {
        // By country, then competition name, then season (newest first).
        Task<IReadOnlyList<CompetitionFeedMapping>> ListAsync();

        Task<CompetitionFeedMapping?> GetAsync(Guid id);

        // The mapping for this provider competition and season (a null season is its own
        // value), if any.
        Task<CompetitionFeedMapping?> FindByKeyAsync(string providerId, string externalCompetitionId, string? season);

        // Written or DuplicateKey.
        Task<CompetitionFeedWriteStatus> AddAsync(CompetitionFeedMapping mapping);

        // Replaces details, Enabled, Version and UpdatedUtc only if the stored version is
        // still expectedVersion: Written, VersionChanged or DuplicateKey.
        Task<CompetitionFeedWriteStatus> UpdateAsync(CompetitionFeedMapping mapping, int expectedVersion);
    }
}
