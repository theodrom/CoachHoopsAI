using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;

namespace CoachHoopsAI.Application.Services
{
    // M4B: capture, list, and correct game checkpoints. Staff review: verify the
    // recorded data of a checkpoint's current revision. Format-independent input
    // checks happen at the API boundary; this service validates the period and clock
    // against the session's stored GameFormat, applies the one-checkpoint-per-moment
    // and period-end rules, and owns identity and timestamps.
    public sealed class GameCheckpointService(
        IGameSessionRepository sessions,
        IGameCheckpointRepository checkpoints) : IGameCheckpointService
    {
        // A FormatChanged write means the format changed between validation and
        // commit. The first committed checkpoint locks the format, so a retry
        // re-validates against a format that can no longer move under it.
        internal const int MaxWriteAttempts = 3;

        public async Task<IReadOnlyList<GameCheckpoint>?> ListAsync(Guid gameSessionId)
        {
            if (await sessions.GetByIdAsync(gameSessionId) == null)
                return null;

            return CheckpointRules.InGameOrder(await checkpoints.ListAsync(gameSessionId));
        }

        public Task<GameCheckpoint?> GetAsync(Guid gameSessionId, Guid checkpointId) =>
            checkpoints.GetAsync(gameSessionId, checkpointId);

        public async Task<CheckpointSaveResult> SaveAsync(Guid gameSessionId, CheckpointEntry entry, CheckpointSource source)
        {
            ArgumentNullException.ThrowIfNull(entry);

            for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
            {
                var session = await sessions.GetByIdAsync(gameSessionId);
                if (session == null)
                    return new CheckpointSaveResult(CheckpointSaveStatus.SessionNotFound);

                if (source == CheckpointSource.PeriodEnd)
                {
                    if (!session.Details.PeriodEndCaptureEnabled)
                        return new CheckpointSaveResult(CheckpointSaveStatus.PeriodEndCaptureDisabled);

                    if (entry.Timing.ClockRemaining != CheckpointRules.PeriodEndClock)
                        return Invalid("A period-end checkpoint is always at 0:00.");
                }

                var format = session.Details.GameFormat;
                var timingError = CheckpointRules.ValidateTiming(entry.Timing, format);
                if (timingError != null)
                    return Invalid(timingError);

                var existing = await checkpoints.GetAtAsync(gameSessionId, entry.Timing);
                if (existing != null)
                    return MatchExisting(existing, entry);

                var checkpoint = new GameCheckpoint
                {
                    Id = Guid.NewGuid(),
                    GameSessionId = gameSessionId,
                    Source = source,
                    CreatedUtc = DateTime.UtcNow,
                    Entry = entry
                };

                switch (await checkpoints.AddAsync(checkpoint, format))
                {
                    case CheckpointWriteStatus.Written:
                        return new CheckpointSaveResult(CheckpointSaveStatus.Created, checkpoint);

                    case CheckpointWriteStatus.SessionNotFound:
                        return new CheckpointSaveResult(CheckpointSaveStatus.SessionNotFound);

                    case CheckpointWriteStatus.MomentOccupied:
                        // A concurrent save took the moment first: a retry of the same
                        // data is still safe, different data is a conflict.
                        var winner = await checkpoints.GetAtAsync(gameSessionId, entry.Timing);
                        if (winner != null)
                            return MatchExisting(winner, entry);
                        continue;

                    case CheckpointWriteStatus.FormatChanged:
                        continue;
                }
            }

            return new CheckpointSaveResult(CheckpointSaveStatus.FormatChanged);
        }

        public async Task<CheckpointSaveResult> CorrectAsync(Guid gameSessionId, Guid checkpointId, int revision, CheckpointEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);

            for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
            {
                var session = await sessions.GetByIdAsync(gameSessionId);
                if (session == null)
                    return new CheckpointSaveResult(CheckpointSaveStatus.SessionNotFound);

                var current = await checkpoints.GetAsync(gameSessionId, checkpointId);
                if (current == null)
                    return new CheckpointSaveResult(CheckpointSaveStatus.CheckpointNotFound);

                // The correction was made to the revision the coach opened. If another
                // correction has changed the checkpoint since, nothing is written: the
                // coach sees the current data and decides whether to reapply their edit.
                // A stale correction is never replayed silently. The one exception writes
                // nothing either: when the current data already is exactly this entry (for
                // example a retry of a correction that did commit), it is Unchanged.
                if (current.Revision != revision)
                {
                    return current.Entry == entry
                        ? new CheckpointSaveResult(CheckpointSaveStatus.Unchanged, current)
                        : new CheckpointSaveResult(CheckpointSaveStatus.RevisionConflict, current);
                }

                // Keep the capture source truthful: a period-end checkpoint can be moved
                // to another period (the wrong one was confirmed) but stays at 0:00.
                if (current.Source == CheckpointSource.PeriodEnd
                    && entry.Timing.ClockRemaining != CheckpointRules.PeriodEndClock)
                {
                    return Invalid("A period-end checkpoint is always at 0:00. Save a new checkpoint to record another clock.");
                }

                var format = session.Details.GameFormat;
                var timingError = CheckpointRules.ValidateTiming(entry.Timing, format);
                if (timingError != null)
                    return Invalid(timingError);

                if (current.Entry == entry)
                    return new CheckpointSaveResult(CheckpointSaveStatus.Unchanged, current);

                if (!current.Entry.IsSameMomentAs(entry))
                {
                    var occupant = await checkpoints.GetAtAsync(gameSessionId, entry.Timing);
                    if (occupant != null && occupant.Id != current.Id)
                        return new CheckpointSaveResult(CheckpointSaveStatus.MomentOccupied, occupant);
                }

                // The next revision: a staff verification of the previous one no longer
                // applies to this data.
                var corrected = current.Corrected(entry, DateTime.UtcNow);

                switch (await checkpoints.UpdateAsync(corrected, format))
                {
                    case CheckpointWriteStatus.Written:
                        return new CheckpointSaveResult(CheckpointSaveStatus.Corrected, corrected);

                    case CheckpointWriteStatus.SessionNotFound:
                        return new CheckpointSaveResult(CheckpointSaveStatus.SessionNotFound);

                    case CheckpointWriteStatus.CheckpointNotFound:
                        return new CheckpointSaveResult(CheckpointSaveStatus.CheckpointNotFound);

                    case CheckpointWriteStatus.MomentOccupied:
                    case CheckpointWriteStatus.FormatChanged:
                    case CheckpointWriteStatus.RevisionChanged:
                        // Re-read and re-check. The next attempt reports the occupant or,
                        // when another correction committed first (RevisionChanged), a
                        // RevisionConflict with the current checkpoint - never a replay.
                        continue;
                }
            }

            return new CheckpointSaveResult(CheckpointSaveStatus.FormatChanged);
        }

        public async Task<CheckpointVerifyResult> VerifyAsync(Guid gameSessionId, Guid checkpointId, int revision)
        {
            if (await sessions.GetByIdAsync(gameSessionId) == null)
                return new CheckpointVerifyResult(CheckpointVerifyStatus.SessionNotFound);

            var current = await checkpoints.GetAsync(gameSessionId, checkpointId);
            if (current == null)
                return new CheckpointVerifyResult(CheckpointVerifyStatus.CheckpointNotFound);

            if (current.Revision != revision)
                return new CheckpointVerifyResult(CheckpointVerifyStatus.RevisionChanged, current);

            if (current.VerificationStatus == CheckpointVerificationStatus.Verified)
                return new CheckpointVerifyResult(CheckpointVerifyStatus.AlreadyVerified, current);

            var verified = current.Verified(DateTime.UtcNow);
            switch (await checkpoints.VerifyAsync(gameSessionId, checkpointId, verified.Verification!))
            {
                case CheckpointVerifyWriteStatus.Written:
                    return new CheckpointVerifyResult(CheckpointVerifyStatus.Verified, verified);

                case CheckpointVerifyWriteStatus.CheckpointNotFound:
                    return new CheckpointVerifyResult(CheckpointVerifyStatus.CheckpointNotFound);

                default:
                    // A correction committed after the read above: report the new data.
                    var latest = await checkpoints.GetAsync(gameSessionId, checkpointId);
                    return latest == null
                        ? new CheckpointVerifyResult(CheckpointVerifyStatus.CheckpointNotFound)
                        : new CheckpointVerifyResult(CheckpointVerifyStatus.RevisionChanged, latest);
            }
        }

        private static CheckpointSaveResult MatchExisting(GameCheckpoint existing, CheckpointEntry entry) =>
            existing.Entry == entry
                ? new CheckpointSaveResult(CheckpointSaveStatus.AlreadySaved, existing)
                : new CheckpointSaveResult(CheckpointSaveStatus.MomentOccupied, existing);

        private static CheckpointSaveResult Invalid(string error) =>
            new(CheckpointSaveStatus.InvalidTiming, Error: error);
    }
}
