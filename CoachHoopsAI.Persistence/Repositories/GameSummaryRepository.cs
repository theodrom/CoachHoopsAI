using System.Text.Json;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameSummaries;
using CoachHoopsAI.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Repositories
{
    // Saved post-game summaries. A unique index on the game keeps one summary per game
    // even when two first saves race; an update is one conditional UPDATE on the expected
    // version, so a refresh can never overwrite a version it did not replace.
    //
    // Every write runs in one transaction (READ COMMITTED, like every other write here)
    // that first claims the game's session row with a no-op conditional UPDATE, whose
    // exclusive lock is held until commit. Every supported writer of the summary's
    // evidence takes that row before it commits:
    //  - checkpoint saves and corrections claim it first (GameCheckpointRepository), so a
    //    new checkpoint or a new revision cannot commit while a summary write holds it;
    //  - a game-detail update (team names, My team) updates it.
    // Holding it, the write re-reads the game and its checkpoints, re-derives the evidence
    // (GameSummaryEvidence.For) and writes only if the fingerprint is still the one the
    // service derived. An evidence change therefore either commits before the claim (the
    // write sees it: EvidenceChanged, nothing written) or waits for this commit (the
    // summary is then reported as stale when reopened).
    //
    // Checkpoint rows are NOT claimed. Verification (VerifyAsync) is the only supported
    // write that does not take the session row, and verification is not part of the
    // evidence: it changes no data and no revision, so it may commit at any point and the
    // summary stays up to date. The app has no checkpoint or game deletion; a row removed
    // outside the app after this write read it is reported by the next read as
    // "no longer recorded" (stale), never silently dropped.
    public sealed class GameSummaryRepository(CoachHoopsAIDbContext db) : IGameSummaryRepository
    {
        private static JsonSerializerOptions Json => StretchReviewRepository.Json;

        public async Task<GameSummary?> GetAsync(Guid gameSessionId)
        {
            var entity = await db.GameSummaries.AsNoTracking().FirstOrDefaultAsync(x => x.GameSessionId == gameSessionId);
            return entity == null ? null : ToDomain(entity);
        }

        public async Task<GameSummaryWriteStatus> CreateAsync(GameSummary summary)
        {
            ArgumentNullException.ThrowIfNull(summary);
            if (summary.Version != GameSummary.FirstVersion)
                throw new ArgumentException("A new summary starts at the first version.", nameof(summary));

            // An early return disposes the transaction, which rolls it back.
            await using var tx = await db.Database.BeginTransactionAsync();
            var guard = await ClaimAndCheckEvidenceAsync(summary);
            if (guard != GameSummaryWriteStatus.Written)
                return guard;

            var json = Serialize(summary);
            db.GameSummaries.Add(new GameSummaryEntity
            {
                Id = summary.Id,
                GameSessionId = summary.GameSessionId,
                Version = summary.Version,
                Generator = summary.Generator,
                EvidenceJson = json.Evidence,
                EvidenceFingerprint = summary.EvidenceFingerprint,
                DocumentJson = json.Document,
                VerificationJson = json.Verification,
                ChangeNoteJson = json.ChangeNote,
                CreatedUtc = summary.CreatedUtc,
                SavedUtc = summary.SavedUtc,
                LastOperationId = summary.LastOperationId
            });

            try
            {
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                return GameSummaryWriteStatus.Written;
            }
            catch (DbUpdateException ex) when (DbExceptions.IsUniqueViolation(ex))
            {
                return GameSummaryWriteStatus.SummaryExists;
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        public async Task<GameSummaryWriteStatus> UpdateAsync(GameSummary summary, int expectedVersion)
        {
            ArgumentNullException.ThrowIfNull(summary);
            var json = Serialize(summary);

            // An early return disposes the transaction, which rolls it back.
            await using var tx = await db.Database.BeginTransactionAsync();
            var guard = await ClaimAndCheckEvidenceAsync(summary);
            if (guard != GameSummaryWriteStatus.Written)
                return guard;

            // One statement: the version predicate is evaluated against the committed row
            // under its update lock, so of two refreshes from the same version only one
            // wins. (The session claim already serializes summary writes of one game; the
            // predicate is what refuses a refresh whose version check is now stale.)
            var updated = await db.GameSummaries
                .Where(x => x.Id == summary.Id && x.GameSessionId == summary.GameSessionId && x.Version == expectedVersion)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Version, summary.Version)
                    .SetProperty(x => x.Generator, summary.Generator)
                    .SetProperty(x => x.EvidenceJson, json.Evidence)
                    .SetProperty(x => x.EvidenceFingerprint, summary.EvidenceFingerprint)
                    .SetProperty(x => x.DocumentJson, json.Document)
                    .SetProperty(x => x.VerificationJson, json.Verification)
                    .SetProperty(x => x.ChangeNoteJson, json.ChangeNote)
                    .SetProperty(x => x.SavedUtc, summary.SavedUtc)
                    .SetProperty(x => x.LastOperationId, summary.LastOperationId));

            if (updated != 1)
                return GameSummaryWriteStatus.VersionChanged;

            await tx.CommitAsync();
            return GameSummaryWriteStatus.Written;
        }

        // Claims the game's session row for the rest of the transaction (see the class
        // comment), then re-derives the evidence from the stored data and compares it with
        // the evidence the service derived.
        private async Task<GameSummaryWriteStatus> ClaimAndCheckEvidenceAsync(GameSummary summary)
        {
            var game = summary.GameSessionId;

            // No-op assignment: the point is the exclusive row lock, not a change. It
            // leaves FormatLocked as it is, so a concurrent game-detail update's
            // FormatLocked concurrency check still passes after this commits.
            var claimed = await db.GameSessions
                .Where(s => s.Id == game)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.FormatLocked, x => x.FormatLocked));
            if (claimed == 0)
                return GameSummaryWriteStatus.GameNotFound;

            // Read through the same context, so inside this transaction.
            var session = await new GameSessionRepository(db).GetByIdAsync(game)
                ?? throw new InvalidOperationException("A claimed game session could not be read.");
            var checkpoints = await new GameCheckpointRepository(db).ListAsync(game);
            if (checkpoints.Count == 0)
                return GameSummaryWriteStatus.EvidenceChanged;

            return GameSummaryEvidence.For(session.Details, checkpoints).Fingerprint() == summary.EvidenceFingerprint
                ? GameSummaryWriteStatus.Written
                : GameSummaryWriteStatus.EvidenceChanged;
        }

        private static (string Evidence, string Document, string Verification, string? ChangeNote) Serialize(GameSummary s) =>
            (JsonSerializer.Serialize(s.Evidence, Json),
             JsonSerializer.Serialize(s.Document, Json),
             JsonSerializer.Serialize(s.VerificationAtSave, Json),
             s.ChangeNote is null ? null : JsonSerializer.Serialize(s.ChangeNote, Json));

        private static GameSummary ToDomain(GameSummaryEntity e) => new()
        {
            Id = e.Id,
            GameSessionId = e.GameSessionId,
            Version = e.Version,
            Generator = e.Generator,
            Evidence = JsonSerializer.Deserialize<GameSummaryEvidence>(e.EvidenceJson, Json)
                ?? throw new InvalidOperationException($"Game summary {e.Id} has no evidence."),
            EvidenceFingerprint = e.EvidenceFingerprint,
            Document = JsonSerializer.Deserialize<GameSummaryDocument>(e.DocumentJson, Json)
                ?? throw new InvalidOperationException($"Game summary {e.Id} has no text."),
            VerificationAtSave = JsonSerializer.Deserialize<List<GameSummaryVerificationAtSave>>(e.VerificationJson, Json)
                ?? throw new InvalidOperationException($"Game summary {e.Id} has no verification snapshot."),
            ChangeNote = e.ChangeNoteJson is null ? null : JsonSerializer.Deserialize<GameSummaryChangeNote>(e.ChangeNoteJson, Json),
            CreatedUtc = e.CreatedUtc,
            SavedUtc = e.SavedUtc,
            LastOperationId = e.LastOperationId
        };
    }
}
