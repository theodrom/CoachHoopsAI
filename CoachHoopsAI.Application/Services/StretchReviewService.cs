using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameObservations;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.StretchReviews;

namespace CoachHoopsAI.Application.Services
{
    // Saved guided stretch reviews (local handoff prototype): one shared draft per game
    // and checkpoint pair, in either order. The evidence a draft is saved with is
    // always derived here (StretchEvidence.ForPair), from the stored game, checkpoints
    // (via GameReviewCalculator) and observations - never taken from the client. The
    // client only proves which evidence it reviewed, by its fingerprint.
    //
    // A save writes only when the coach reviewed the current evidence AND opened the
    // current saved version; otherwise nothing is written and the result says why. A
    // retry of an applied save (same OperationId, same content) returns that version.
    public sealed class StretchReviewService(
        IGameSessionRepository sessions,
        IGameCheckpointRepository checkpoints,
        IGameObservationRepository observations,
        IStretchReviewRepository drafts) : IStretchReviewService
    {
        public async Task<IReadOnlyList<StretchReviewListItem>?> ListAsync(Guid gameSessionId)
        {
            var session = await sessions.GetByIdAsync(gameSessionId);
            if (session == null)
                return null;

            var saved = await drafts.ListAsync(gameSessionId);
            if (saved.Count == 0)
                return [];

            var byId = (await checkpoints.ListAsync(gameSessionId)).ToDictionary(c => c.Id);
            var notes = await observations.ListAsync(gameSessionId);

            return saved
                .Select(d => new StretchReviewListItem(d, Evidence(session.Details, d.Pair, byId, notes).StatusOf(d)))
                .ToList();
        }

        public async Task<StretchReviewPairResult> GetPairAsync(Guid gameSessionId, Guid firstCheckpointId, Guid secondCheckpointId)
        {
            if (firstCheckpointId == secondCheckpointId)
                return new StretchReviewPairResult(StretchReviewPairStatus.SameCheckpoint);

            var session = await sessions.GetByIdAsync(gameSessionId);
            if (session == null)
                return new StretchReviewPairResult(StretchReviewPairStatus.SessionNotFound);

            var pair = StretchPair.Of(firstCheckpointId, secondCheckpointId);
            var saved = await drafts.GetAsync(gameSessionId, pair);
            var current = await CurrentEvidenceAsync(session.Details, gameSessionId, pair);

            // Without a saved draft there is nothing to show for a pair that cannot be
            // compared. With one, the draft stays readable.
            if (saved == null && !current.Available)
                return new StretchReviewPairResult(StretchReviewPairStatus.CheckpointNotFound);

            return new StretchReviewPairResult(StretchReviewPairStatus.Found, saved, current);
        }

        public async Task<StretchReviewSaveResult> SaveAsync(
            Guid gameSessionId, Guid firstCheckpointId, Guid secondCheckpointId, StretchReviewSave save)
        {
            ArgumentNullException.ThrowIfNull(save);
            if (save.OperationId == Guid.Empty)
                throw new ArgumentException("An operation id is required.", nameof(save));
            ArgumentException.ThrowIfNullOrWhiteSpace(save.ReviewedEvidenceFingerprint);
            ArgumentNullException.ThrowIfNull(save.Answers);
            var problems = save.Answers.Problems();
            if (problems.Count > 0)
                throw new ArgumentException(string.Join(" ", problems), nameof(save));

            if (firstCheckpointId == secondCheckpointId)
                return new StretchReviewSaveResult(StretchReviewSaveStatus.SameCheckpoint);

            var session = await sessions.GetByIdAsync(gameSessionId);
            if (session == null)
                return new StretchReviewSaveResult(StretchReviewSaveStatus.SessionNotFound);

            var pair = StretchPair.Of(firstCheckpointId, secondCheckpointId);
            var answers = save.Answers.Normalized();
            var existing = await drafts.GetAsync(gameSessionId, pair);

            // A retry of the save that wrote the stored version: report it, write nothing.
            if (existing != null && existing.LastOperationId == save.OperationId)
                return MatchExisting(existing, save);

            // Someone saved after the version this coach opened. Their version is never
            // overwritten by a save that did not see it.
            if (existing != null && save.ExpectedVersion != existing.Version)
                return new StretchReviewSaveResult(StretchReviewSaveStatus.DraftConflict, existing);

            var current = await CurrentEvidenceAsync(session.Details, gameSessionId, pair);
            if (!current.Available)
                return new StretchReviewSaveResult(StretchReviewSaveStatus.CheckpointMissing, existing, current);
            if (current.Fingerprint != save.ReviewedEvidenceFingerprint)
                return new StretchReviewSaveResult(StretchReviewSaveStatus.EvidenceChanged, existing, current);

            // The checks above are re-made by the write itself: the repository holds the
            // rows the evidence comes from while it re-derives the evidence and writes,
            // so a change that commits after these checks is still caught (see
            // IStretchReviewRepository).
            var now = DateTime.UtcNow;
            StretchReviewDraft written;
            StretchReviewWriteStatus write;
            if (existing == null)
            {
                written = new StretchReviewDraft
                {
                    Id = Guid.NewGuid(),
                    GameSessionId = gameSessionId,
                    Pair = pair,
                    Version = StretchReviewDraft.FirstVersion,
                    Answers = answers,
                    Evidence = current.Evidence!,
                    EvidenceFingerprint = current.Fingerprint!,
                    CreatedUtc = now,
                    SavedUtc = now,
                    LastOperationId = save.OperationId
                };
                write = await drafts.CreateAsync(written);
            }
            else
            {
                written = existing with
                {
                    Version = existing.Version + 1,
                    Answers = answers,
                    Evidence = current.Evidence!,
                    EvidenceFingerprint = current.Fingerprint!,
                    SavedUtc = now,
                    LastOperationId = save.OperationId
                };
                write = await drafts.UpdateAsync(written, existing.Version);
            }

            switch (write)
            {
                case StretchReviewWriteStatus.Written:
                    return new StretchReviewSaveResult(
                        existing == null ? StretchReviewSaveStatus.Created : StretchReviewSaveStatus.Updated, written);

                case StretchReviewWriteStatus.GameNotFound:
                    return new StretchReviewSaveResult(StretchReviewSaveStatus.SessionNotFound);

                case StretchReviewWriteStatus.EvidenceChanged:
                case StretchReviewWriteStatus.CheckpointMissing:
                    return await AfterEvidenceRefusedAsync(gameSessionId, pair, save, existing);
            }

            // A concurrent save committed first: either a retry of this very save, or
            // someone else's.
            var winner = await drafts.GetAsync(gameSessionId, pair)
                ?? throw new InvalidOperationException("A concurrent stretch review save was reported but no draft could be read.");
            return winner.LastOperationId == save.OperationId
                ? MatchExisting(winner, save)
                : new StretchReviewSaveResult(StretchReviewSaveStatus.DraftConflict, winner);
        }

        // The write found the evidence changed after this save's checks; nothing was
        // written. Reports it like the checks above would have, in the same order: a
        // draft saved meanwhile comes first, then the data now. If the data now gives the
        // reviewed evidence again (a change that was undone), it is still reported as
        // EvidenceChanged: the coach previews the current data again before saving.
        private async Task<StretchReviewSaveResult> AfterEvidenceRefusedAsync(
            Guid gameSessionId, StretchPair pair, StretchReviewSave save, StretchReviewDraft? opened)
        {
            var stored = await drafts.GetAsync(gameSessionId, pair);
            if (stored != null && stored.LastOperationId == save.OperationId)
                return MatchExisting(stored, save);
            if (stored != null && stored.Version != opened?.Version)
                return new StretchReviewSaveResult(StretchReviewSaveStatus.DraftConflict, stored);

            var session = await sessions.GetByIdAsync(gameSessionId);
            if (session == null)
                return new StretchReviewSaveResult(StretchReviewSaveStatus.SessionNotFound);

            var current = await CurrentEvidenceAsync(session.Details, gameSessionId, pair);
            return new StretchReviewSaveResult(
                current.Available ? StretchReviewSaveStatus.EvidenceChanged : StretchReviewSaveStatus.CheckpointMissing,
                stored, current);
        }

        private static StretchReviewSaveResult MatchExisting(StretchReviewDraft existing, StretchReviewSave save) =>
            existing.IsSameSave(save.Answers, save.ReviewedEvidenceFingerprint)
                ? new StretchReviewSaveResult(StretchReviewSaveStatus.AlreadySaved, existing)
                : new StretchReviewSaveResult(StretchReviewSaveStatus.OperationIdReused, existing);

        private async Task<StretchCurrentEvidence> CurrentEvidenceAsync(GameSessionDetails details, Guid gameSessionId, StretchPair pair)
        {
            var byId = new Dictionary<Guid, GameCheckpoint>();
            foreach (var id in new[] { pair.FirstCheckpointId, pair.SecondCheckpointId })
            {
                var checkpoint = await checkpoints.GetAsync(gameSessionId, id);
                if (checkpoint != null)
                    byId[id] = checkpoint;
            }

            var notes = byId.Count == 2 ? await observations.ListAsync(gameSessionId) : [];
            return Evidence(details, pair, byId, notes);
        }

        private static StretchCurrentEvidence Evidence(
            GameSessionDetails details, StretchPair pair,
            IReadOnlyDictionary<Guid, GameCheckpoint> byId, IReadOnlyList<GameObservation> notes)
        {
            var missing = new[] { pair.FirstCheckpointId, pair.SecondCheckpointId }.Where(id => !byId.ContainsKey(id)).ToList();
            if (missing.Count > 0)
                return new StretchCurrentEvidence(null, null, missing);

            var evidence = StretchEvidence.ForPair(details, byId[pair.FirstCheckpointId], byId[pair.SecondCheckpointId], notes);
            return new StretchCurrentEvidence(evidence, evidence.Fingerprint(), []);
        }
    }
}
