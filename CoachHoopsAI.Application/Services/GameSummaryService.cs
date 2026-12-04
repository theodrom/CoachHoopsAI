using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSummaries;

namespace CoachHoopsAI.Application.Services
{
    // The game's post-game summary: one saved summary per game, written from the stored
    // checkpoints with fixed rules (GameSummaryWriter) - never from client input. A save
    // creates version 1 or refreshes the summary to the current data as a new version.
    //
    // A save writes only when the coach's view of the summary is current: a retry of an
    // applied save (same operation id) returns that version, and a refresh based on an
    // older version is refused. The evidence is read here, then re-derived and compared
    // by the repository inside its write transaction (see IGameSummaryRepository). If the
    // data changed in between, nothing is written and the save starts again from the new
    // data, a bounded number of times - the same retry shape as GameSessionService.
    public sealed class GameSummaryService(
        IGameSessionRepository sessions,
        IGameCheckpointRepository checkpoints,
        IGameSummaryRepository summaries) : IGameSummaryService
    {
        // A change between the read and the write is rare and short-lived (each one is a
        // single committed edit), so a few attempts are enough; the bound guarantees
        // termination.
        public const int MaxSaveAttempts = 3;

        public async Task<GameSummaryState?> GetAsync(Guid gameSessionId)
        {
            var session = await sessions.GetByIdAsync(gameSessionId);
            if (session == null)
                return null;

            var current = await checkpoints.ListAsync(gameSessionId);
            var saved = await summaries.GetAsync(gameSessionId);
            if (saved == null)
                return new GameSummaryState(session, current.Count, null, GameSummaryStatus.None, [], []);

            var verification = GameSummaryVerification.Current(saved.Evidence, current);
            if (current.Count == 0)
            {
                // Only possible when rows were removed outside the app: nothing remains to
                // compare with, so every checkpoint the summary used is listed as gone.
                var gone = saved.Evidence.Checkpoints
                    .Select(c => new GameSummaryLine($"removed-{c.Id}", $"{GameSummaryLabels.Moment(c, saved.Evidence.Game)} is no longer recorded."))
                    .ToList();
                return new GameSummaryState(session, 0, saved, GameSummaryStatus.DataChanged, gone, verification);
            }

            var evidence = GameSummaryEvidence.For(session.Details, current);
            return evidence.Fingerprint() == saved.EvidenceFingerprint
                ? new GameSummaryState(session, current.Count, saved, GameSummaryStatus.UpToDate, [], verification)
                : new GameSummaryState(session, current.Count, saved, GameSummaryStatus.DataChanged,
                    GameSummaryChanges.Between(saved.Evidence, evidence), verification);
        }

        public async Task<GameSummarySaveResult> SaveAsync(Guid gameSessionId, Guid operationId, int? expectedVersion)
        {
            if (operationId == Guid.Empty)
                throw new ArgumentException("An operation id is required.", nameof(operationId));

            for (var attempt = 1; attempt <= MaxSaveAttempts; attempt++)
            {
                var session = await sessions.GetByIdAsync(gameSessionId);
                if (session == null)
                    return new GameSummarySaveResult(GameSummarySaveStatus.SessionNotFound);

                var existing = await summaries.GetAsync(gameSessionId);

                // A retry of the save that wrote the stored version: report it, write nothing.
                if (existing != null && existing.LastOperationId == operationId)
                    return new GameSummarySaveResult(GameSummarySaveStatus.AlreadySaved, existing);

                // Someone saved after the version this coach saw: never overwrite it.
                if (existing != null && expectedVersion != existing.Version)
                    return new GameSummarySaveResult(GameSummarySaveStatus.SummaryConflict, existing);

                var recorded = await checkpoints.ListAsync(gameSessionId);
                if (recorded.Count == 0)
                    return new GameSummarySaveResult(GameSummarySaveStatus.NoCheckpoints, existing);

                var evidence = GameSummaryEvidence.For(session.Details, recorded);
                var fingerprint = evidence.Fingerprint();

                // Nothing to refresh: keep the version and its change note exactly as they are.
                if (existing != null && existing.EvidenceFingerprint == fingerprint)
                    return new GameSummarySaveResult(GameSummarySaveStatus.Unchanged, existing);

                var document = GameSummaryWriter.Write(evidence);

                // Captured from this read, while the summary is prepared. The repository's
                // re-check keeps the revisions current at commit but not verification (it
                // is not evidence), so this is a reference snapshot, never the current state.
                var verification = evidence.Checkpoints
                    .Select(c => GameSummaryVerificationAtSave.Of(recorded.Single(r => r.Id == c.Id)))
                    .ToList();
                var now = DateTime.UtcNow;

                GameSummary written;
                GameSummaryWriteStatus write;
                if (existing == null)
                {
                    written = new GameSummary
                    {
                        Id = Guid.NewGuid(),
                        GameSessionId = gameSessionId,
                        Version = GameSummary.FirstVersion,
                        Generator = GameSummaryWriter.Generator,
                        Evidence = evidence,
                        EvidenceFingerprint = fingerprint,
                        Document = document,
                        VerificationAtSave = verification,
                        ChangeNote = null,
                        CreatedUtc = now,
                        SavedUtc = now,
                        LastOperationId = operationId
                    };
                    write = await summaries.CreateAsync(written);
                }
                else
                {
                    written = existing with
                    {
                        Version = existing.Version + 1,
                        Generator = GameSummaryWriter.Generator,
                        Evidence = evidence,
                        EvidenceFingerprint = fingerprint,
                        Document = document,
                        VerificationAtSave = verification,
                        ChangeNote = new GameSummaryChangeNote
                        {
                            FromVersion = existing.Version,
                            TextChanged = !existing.Document.SameAs(document),
                            Lines = GameSummaryChanges.Between(existing.Evidence, evidence)
                        },
                        SavedUtc = now,
                        LastOperationId = operationId
                    };
                    write = await summaries.UpdateAsync(written, existing.Version);
                }

                switch (write)
                {
                    case GameSummaryWriteStatus.Written:
                        return new GameSummarySaveResult(
                            existing == null ? GameSummarySaveStatus.Created : GameSummarySaveStatus.Updated, written);

                    case GameSummaryWriteStatus.GameNotFound:
                        return new GameSummarySaveResult(GameSummarySaveStatus.SessionNotFound);

                    case GameSummaryWriteStatus.EvidenceChanged:
                        // The data changed after it was read here; nothing was written.
                        // Start again from the data now.
                        continue;
                }

                // A concurrent save committed first: either a retry of this very save, or
                // someone else's.
                var winner = await summaries.GetAsync(gameSessionId)
                    ?? throw new InvalidOperationException("A concurrent game summary save was reported but no summary could be read.");
                return winner.LastOperationId == operationId
                    ? new GameSummarySaveResult(GameSummarySaveStatus.AlreadySaved, winner)
                    : new GameSummarySaveResult(GameSummarySaveStatus.SummaryConflict, winner);
            }

            return new GameSummarySaveResult(GameSummarySaveStatus.EvidenceKeptChanging, await summaries.GetAsync(gameSessionId));
        }
    }
}
