using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Repositories
{
    // Every write runs in one transaction that first claims the session row with a
    // conditional UPDATE: "set FormatLocked = 1 where the format still has the time
    // structure the caller validated against". That statement takes the row's
    // exclusive lock until commit, so:
    //  - a checkpoint commits only under the format it was validated with (0 rows
    //    updated means the format changed: nothing is written, FormatChanged), and
    //  - the first checkpoint and a concurrent format edit are serialized on the same
    //    row - the edit either commits first (and this save sees FormatChanged) or
    //    waits, then fails its FormatLocked concurrency check (GameSessionRepository).
    public sealed class GameCheckpointRepository(CoachHoopsAIDbContext db) : IGameCheckpointRepository
    {
        public async Task<IReadOnlyList<GameCheckpoint>> ListAsync(Guid gameSessionId)
        {
            var entities = await db.GameCheckpoints.AsNoTracking()
                .Where(x => x.GameSessionId == gameSessionId)
                .OrderBy(x => x.Period)
                .ThenByDescending(x => x.ClockRemainingSeconds)
                .ToListAsync();

            return entities.Select(ToDomain).ToList();
        }

        public async Task<GameCheckpoint?> GetAsync(Guid gameSessionId, Guid checkpointId)
        {
            var entity = await db.GameCheckpoints.AsNoTracking()
                .FirstOrDefaultAsync(x => x.GameSessionId == gameSessionId && x.Id == checkpointId);
            return entity == null ? null : ToDomain(entity);
        }

        public async Task<GameCheckpoint?> GetAtAsync(Guid gameSessionId, GameTiming timing)
        {
            var clockSeconds = ToClockSeconds(timing.ClockRemaining);
            var entity = await db.GameCheckpoints.AsNoTracking()
                .FirstOrDefaultAsync(x => x.GameSessionId == gameSessionId
                    && x.Period == timing.CurrentPeriod
                    && x.ClockRemainingSeconds == clockSeconds);
            return entity == null ? null : ToDomain(entity);
        }

        public async Task<CheckpointWriteStatus> AddAsync(GameCheckpoint checkpoint, GameFormat validatedFormat)
        {
            await using var tx = await db.Database.BeginTransactionAsync();

            var claim = await ClaimSessionAsync(checkpoint.GameSessionId, validatedFormat);
            if (claim != CheckpointWriteStatus.Written)
                return claim;

            var entity = new GameCheckpointEntity
            {
                Id = checkpoint.Id,
                GameSessionId = checkpoint.GameSessionId,
                Source = checkpoint.Source,
                CreatedUtc = checkpoint.CreatedUtc,
                Revision = checkpoint.Revision
            };
            Apply(checkpoint, entity);
            db.GameCheckpoints.Add(entity);

            return await SaveAndCommitAsync(tx);
        }

        public async Task<CheckpointWriteStatus> UpdateAsync(GameCheckpoint checkpoint, GameFormat validatedFormat)
        {
            await using var tx = await db.Database.BeginTransactionAsync();

            var claim = await ClaimSessionAsync(checkpoint.GameSessionId, validatedFormat);
            if (claim != CheckpointWriteStatus.Written)
                return claim;

            var entity = await db.GameCheckpoints
                .FirstOrDefaultAsync(x => x.GameSessionId == checkpoint.GameSessionId && x.Id == checkpoint.Id);
            if (entity == null)
                return CheckpointWriteStatus.CheckpointNotFound;

            // The correction was made from the previous revision. If another one has
            // committed since, write nothing: the service reports a RevisionConflict
            // with the current data. The Revision concurrency token repeats this
            // check in the UPDATE itself.
            if (entity.Revision != checkpoint.Revision - 1)
                return CheckpointWriteStatus.RevisionChanged;

            // Id, GameSessionId, Source, CreatedUtc, and the verification columns are
            // deliberately left untouched: a recorded verification keeps naming the
            // revision that was checked, which is now an earlier one.
            Apply(checkpoint, entity);
            entity.Revision = checkpoint.Revision;

            return await SaveAndCommitAsync(tx);
        }

        // One conditional UPDATE: it only matches while the stored revision is the one
        // being verified. Under SQL Server it waits for an in-flight correction of the
        // row to finish, then re-checks the revision, so it can never attach to data
        // committed after the staff member loaded it. It does not claim the session
        // row: verifying changes no recorded data.
        public async Task<CheckpointVerifyWriteStatus> VerifyAsync(Guid gameSessionId, Guid checkpointId, CheckpointVerification verification)
        {
            ArgumentNullException.ThrowIfNull(verification);

            var updated = await db.GameCheckpoints
                .Where(x => x.GameSessionId == gameSessionId && x.Id == checkpointId && x.Revision == verification.Revision)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.VerifiedRevision, verification.Revision)
                    .SetProperty(x => x.VerifiedUtc, verification.VerifiedUtc));

            if (updated == 1)
                return CheckpointVerifyWriteStatus.Written;

            return await db.GameCheckpoints.AnyAsync(x => x.GameSessionId == gameSessionId && x.Id == checkpointId)
                ? CheckpointVerifyWriteStatus.RevisionChanged
                : CheckpointVerifyWriteStatus.CheckpointNotFound;
        }

        // Locks the session row and its format for the rest of the transaction. An
        // early return disposes the transaction, which rolls it back.
        private async Task<CheckpointWriteStatus> ClaimSessionAsync(Guid gameSessionId, GameFormat validatedFormat)
        {
            var claimed = await db.GameSessions
                .Where(s => s.Id == gameSessionId
                    && s.RegulationPeriods == validatedFormat.RegulationPeriods
                    && s.RegulationPeriodMinutes == validatedFormat.RegulationPeriodMinutes
                    && s.OvertimePeriodMinutes == validatedFormat.OvertimePeriodMinutes)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.FormatLocked, true));

            if (claimed == 1)
                return CheckpointWriteStatus.Written;

            return await db.GameSessions.AnyAsync(s => s.Id == gameSessionId)
                ? CheckpointWriteStatus.FormatChanged
                : CheckpointWriteStatus.SessionNotFound;
        }

        private async Task<CheckpointWriteStatus> SaveAndCommitAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx)
        {
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                // The Revision token: another correction committed after this one read
                // the row.
                db.ChangeTracker.Clear();
                return CheckpointWriteStatus.RevisionChanged;
            }
            catch (DbUpdateException ex) when (DbExceptions.IsUniqueViolation(ex))
            {
                db.ChangeTracker.Clear();
                return CheckpointWriteStatus.MomentOccupied;
            }

            await tx.CommitAsync();
            return CheckpointWriteStatus.Written;
        }

        private static int ToClockSeconds(TimeSpan clock) => (int)clock.TotalSeconds;

        private static void Apply(GameCheckpoint checkpoint, GameCheckpointEntity entity)
        {
            var e = checkpoint.Entry;
            entity.Period = e.Timing.CurrentPeriod;
            entity.ClockRemainingSeconds = ToClockSeconds(e.Timing.ClockRemaining);
            entity.HomeScore = e.HomeScore;
            entity.AwayScore = e.AwayScore;
            entity.CorrectedUtc = checkpoint.CorrectedUtc;
            entity.HomeStats = ToColumns(e.HomeStats);
            entity.AwayStats = ToColumns(e.AwayStats);
        }

        private static GameCheckpoint ToDomain(GameCheckpointEntity e) => new()
        {
            Id = e.Id,
            GameSessionId = e.GameSessionId,
            Source = e.Source,
            CreatedUtc = e.CreatedUtc,
            CorrectedUtc = e.CorrectedUtc,
            Revision = e.Revision,
            Verification = e.VerifiedRevision is int verifiedRevision && e.VerifiedUtc is DateTime verifiedUtc
                ? new CheckpointVerification { Revision = verifiedRevision, VerifiedUtc = verifiedUtc }
                : null,
            Entry = new CheckpointEntry
            {
                Timing = new GameTiming
                {
                    CurrentPeriod = e.Period,
                    ClockRemaining = TimeSpan.FromSeconds(e.ClockRemainingSeconds)
                },
                HomeScore = e.HomeScore,
                AwayScore = e.AwayScore,
                HomeStats = ToStats(e.HomeStats),
                AwayStats = ToStats(e.AwayStats)
            }
        };

        private static CheckpointStatsColumns ToColumns(CheckpointTeamStats s) => new()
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

        private static CheckpointTeamStats ToStats(CheckpointStatsColumns c) => new()
        {
            Points = c.Points,
            FieldGoalsMade = c.FieldGoalsMade,
            FieldGoalsAttempted = c.FieldGoalsAttempted,
            ThreePointsMade = c.ThreePointsMade,
            ThreePointsAttempted = c.ThreePointsAttempted,
            FreeThrowsMade = c.FreeThrowsMade,
            FreeThrowsAttempted = c.FreeThrowsAttempted,
            OffensiveRebounds = c.OffensiveRebounds,
            DefensiveRebounds = c.DefensiveRebounds,
            Assists = c.Assists,
            Turnovers = c.Turnovers,
            Steals = c.Steals,
            Blocks = c.Blocks,
            PersonalFouls = c.PersonalFouls
        };
    }
}
