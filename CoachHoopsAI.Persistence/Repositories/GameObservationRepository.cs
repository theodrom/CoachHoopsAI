using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameObservations;
using CoachHoopsAI.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Repositories
{
    // Append-only: insert and read. There is deliberately no update or delete. A
    // unique index on (GameSessionId, OperationId) makes a retried submission
    // impossible to store twice, even when two retries race.
    //
    // An add claims the game's session row first (a no-op conditional UPDATE held until
    // commit), like checkpoint writes. The game's observations are part of a stretch
    // review's evidence, and a draft write holds the same claim while it re-checks that
    // evidence (StretchReviewRepository): an observation commits either before that
    // check or after the draft is written, never in between.
    public sealed class GameObservationRepository(CoachHoopsAIDbContext db) : IGameObservationRepository
    {
        public async Task<IReadOnlyList<GameObservation>> ListAsync(Guid gameSessionId)
        {
            var entities = await db.GameObservations.AsNoTracking()
                .Where(x => x.GameSessionId == gameSessionId)
                .OrderBy(x => x.CreatedUtc)
                .ThenBy(x => x.Id)
                .ToListAsync();

            return entities.Select(ToDomain).ToList();
        }

        public async Task<GameObservation?> GetByOperationAsync(Guid gameSessionId, Guid operationId)
        {
            var entity = await db.GameObservations.AsNoTracking()
                .FirstOrDefaultAsync(x => x.GameSessionId == gameSessionId && x.OperationId == operationId);
            return entity == null ? null : ToDomain(entity);
        }

        public async Task<ObservationWriteStatus> AddAsync(GameObservation observation)
        {
            ArgumentNullException.ThrowIfNull(observation);

            // An early return or exception disposes the transaction, which rolls it back.
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.GameSessions
                .Where(s => s.Id == observation.GameSessionId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.FormatLocked, x => x.FormatLocked));

            db.GameObservations.Add(new GameObservationEntity
            {
                Id = observation.Id,
                GameSessionId = observation.GameSessionId,
                OperationId = observation.OperationId,
                AuthorName = observation.AuthorName,
                Text = observation.Text,
                CreatedUtc = observation.CreatedUtc
            });

            try
            {
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                return ObservationWriteStatus.Added;
            }
            catch (DbUpdateException ex) when (DbExceptions.IsUniqueViolation(ex))
            {
                return ObservationWriteStatus.OperationExists;
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        private static GameObservation ToDomain(GameObservationEntity e) => new()
        {
            Id = e.Id,
            GameSessionId = e.GameSessionId,
            OperationId = e.OperationId,
            AuthorName = e.AuthorName,
            Text = e.Text,
            CreatedUtc = e.CreatedUtc
        };
    }
}
