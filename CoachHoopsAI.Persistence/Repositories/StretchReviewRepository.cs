using System.Text.Json;
using System.Text.Json.Serialization;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.StretchReviews;
using CoachHoopsAI.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Repositories
{
    // Saved stretch-review drafts. A unique index on (game, pair) keeps one draft per
    // pair even when two first saves race; an update is one conditional UPDATE on the
    // expected version, so a save can never overwrite a version it did not replace.
    //
    // Every write runs in one transaction that first claims the rows its evidence is
    // derived from, the same way checkpoint writes claim their session row:
    //  1. the game's session row (a no-op conditional UPDATE: its exclusive lock is held
    //     until commit). Checkpoint saves and corrections, game-detail updates and
    //     observation adds (GameObservationRepository) all claim or update this row
    //     first, so none of them can commit while a draft write holds it;
    //  2. both checkpoint rows of the pair (also a no-op UPDATE), which a verification
    //     or a deletion must lock too. Fewer than two rows means CheckpointMissing.
    // Holding those rows, it re-derives the evidence from the stored data
    // (StretchEvidence.ForPair) and writes only if the fingerprint is still the one the
    // service checked. An evidence change therefore either commits before the claims
    // (the write sees it: EvidenceChanged/CheckpointMissing, nothing written) or waits
    // for this commit (the saved draft is then reported as changed when reopened).
    // The lock order - session row, then checkpoint rows - is the order a checkpoint
    // correction takes them in, so the two cannot deadlock.
    public sealed class StretchReviewRepository(CoachHoopsAIDbContext db) : IStretchReviewRepository
    {
        // Enums by name, like every other stored enum, so a stored snapshot keeps its
        // meaning if a member is added later.
        internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        public async Task<StretchReviewDraft?> GetAsync(Guid gameSessionId, StretchPair pair)
        {
            var entity = await db.StretchReviewDrafts.AsNoTracking().FirstOrDefaultAsync(x =>
                x.GameSessionId == gameSessionId
                && x.FirstCheckpointId == pair.FirstCheckpointId
                && x.SecondCheckpointId == pair.SecondCheckpointId);
            return entity == null ? null : ToDomain(entity);
        }

        public async Task<IReadOnlyList<StretchReviewDraft>> ListAsync(Guid gameSessionId)
        {
            var entities = await db.StretchReviewDrafts.AsNoTracking()
                .Where(x => x.GameSessionId == gameSessionId)
                .OrderByDescending(x => x.SavedUtc)
                .ThenBy(x => x.Id)
                .ToListAsync();
            return entities.Select(ToDomain).ToList();
        }

        public async Task<StretchReviewWriteStatus> CreateAsync(StretchReviewDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);
            if (draft.Version != StretchReviewDraft.FirstVersion)
                throw new ArgumentException("A new draft starts at the first version.", nameof(draft));

            // An early return disposes the transaction, which rolls it back.
            await using var tx = await db.Database.BeginTransactionAsync();
            var guard = await ClaimAndCheckEvidenceAsync(draft);
            if (guard != StretchReviewWriteStatus.Written)
                return guard;

            db.StretchReviewDrafts.Add(new StretchReviewDraftEntity
            {
                Id = draft.Id,
                GameSessionId = draft.GameSessionId,
                FirstCheckpointId = draft.Pair.FirstCheckpointId,
                SecondCheckpointId = draft.Pair.SecondCheckpointId,
                Version = draft.Version,
                AnswersJson = JsonSerializer.Serialize(draft.Answers, Json),
                EvidenceJson = JsonSerializer.Serialize(draft.Evidence, Json),
                EvidenceFingerprint = draft.EvidenceFingerprint,
                CreatedUtc = draft.CreatedUtc,
                SavedUtc = draft.SavedUtc,
                LastOperationId = draft.LastOperationId
            });

            try
            {
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                return StretchReviewWriteStatus.Written;
            }
            catch (DbUpdateException ex) when (DbExceptions.IsUniqueViolation(ex))
            {
                return StretchReviewWriteStatus.PairExists;
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        public async Task<StretchReviewWriteStatus> UpdateAsync(StretchReviewDraft draft, int expectedVersion)
        {
            ArgumentNullException.ThrowIfNull(draft);

            var answersJson = JsonSerializer.Serialize(draft.Answers, Json);
            var evidenceJson = JsonSerializer.Serialize(draft.Evidence, Json);

            // An early return disposes the transaction, which rolls it back.
            await using var tx = await db.Database.BeginTransactionAsync();
            var guard = await ClaimAndCheckEvidenceAsync(draft);
            if (guard != StretchReviewWriteStatus.Written)
                return guard;

            // One statement: the version predicate is evaluated against the committed row
            // under its update lock, so of two saves from the same version only one wins.
            // (The session claim above already serializes saves of one game; the
            // predicate is what refuses a save whose version check is now stale.)
            var updated = await db.StretchReviewDrafts
                .Where(x => x.Id == draft.Id && x.GameSessionId == draft.GameSessionId && x.Version == expectedVersion)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Version, draft.Version)
                    .SetProperty(x => x.AnswersJson, answersJson)
                    .SetProperty(x => x.EvidenceJson, evidenceJson)
                    .SetProperty(x => x.EvidenceFingerprint, draft.EvidenceFingerprint)
                    .SetProperty(x => x.SavedUtc, draft.SavedUtc)
                    .SetProperty(x => x.LastOperationId, draft.LastOperationId));

            if (updated != 1)
                return StretchReviewWriteStatus.VersionChanged;

            await tx.CommitAsync();
            return StretchReviewWriteStatus.Written;
        }

        // Claims the session row and both checkpoint rows for the rest of the
        // transaction (see the class comment), then re-derives the pair's evidence from
        // the stored data and compares it with the evidence the service checked.
        private async Task<StretchReviewWriteStatus> ClaimAndCheckEvidenceAsync(StretchReviewDraft draft)
        {
            var game = draft.GameSessionId;
            var first = draft.Pair.FirstCheckpointId;
            var second = draft.Pair.SecondCheckpointId;

            // No-op assignments: the point is the exclusive row lock, not a change.
            var claimedGame = await db.GameSessions
                .Where(s => s.Id == game)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.FormatLocked, x => x.FormatLocked));
            if (claimedGame == 0)
                return StretchReviewWriteStatus.GameNotFound;

            var claimedCheckpoints = await db.GameCheckpoints
                .Where(c => c.GameSessionId == game && (c.Id == first || c.Id == second))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Revision, x => x.Revision));
            if (claimedCheckpoints != 2)
                return StretchReviewWriteStatus.CheckpointMissing;

            // Read through the same context, so inside this transaction.
            var session = await new GameSessionRepository(db).GetByIdAsync(game)
                ?? throw new InvalidOperationException("A claimed game session could not be read.");
            var checkpoints = new GameCheckpointRepository(db);
            var firstCheckpoint = await checkpoints.GetAsync(game, first)
                ?? throw new InvalidOperationException("A claimed checkpoint could not be read.");
            var secondCheckpoint = await checkpoints.GetAsync(game, second)
                ?? throw new InvalidOperationException("A claimed checkpoint could not be read.");
            var observations = await new GameObservationRepository(db).ListAsync(game);

            var evidence = StretchEvidence.ForPair(session.Details, firstCheckpoint, secondCheckpoint, observations);
            return evidence.Fingerprint() == draft.EvidenceFingerprint
                ? StretchReviewWriteStatus.Written
                : StretchReviewWriteStatus.EvidenceChanged;
        }

        private static StretchReviewDraft ToDomain(StretchReviewDraftEntity e) => new()
        {
            Id = e.Id,
            GameSessionId = e.GameSessionId,
            Pair = StretchPair.Of(e.FirstCheckpointId, e.SecondCheckpointId),
            Version = e.Version,
            Answers = JsonSerializer.Deserialize<StretchAnswers>(e.AnswersJson, Json)
                ?? throw new InvalidOperationException($"Stretch review draft {e.Id} has no answers."),
            Evidence = JsonSerializer.Deserialize<StretchEvidence>(e.EvidenceJson, Json)
                ?? throw new InvalidOperationException($"Stretch review draft {e.Id} has no evidence."),
            EvidenceFingerprint = e.EvidenceFingerprint,
            CreatedUtc = e.CreatedUtc,
            SavedUtc = e.SavedUtc,
            LastOperationId = e.LastOperationId
        };
    }
}
