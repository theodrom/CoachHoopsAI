using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameSummaries;

namespace CoachHoopsAI.Api.Contracts
{
    // Post-game summary: one saved summary per game, written by the server from the
    // recorded checkpoints with fixed rules.

    // PUT /api/game-sessions/{sessionId}/summary
    public class GameSummarySaveRequest
    {
        // Required: a client-generated id for this save, repeated unchanged only to retry
        // it (e.g. after a lost response). A retry of an applied save returns that
        // version (200) and writes nothing.
        public Guid? OperationId { get; set; }

        // The saved version the coach saw; omit (null) to create the first summary. A
        // refresh based on an older version is refused (409, reason SummaryConflict).
        public int? ExpectedVersion { get; set; }
    }

    // GET /api/game-sessions/{sessionId}/summary
    public class GameSummaryStateResponse
    {
        public GameSessionResponse Game { get; set; } = new();

        public int CheckpointCount { get; set; }

        // A summary needs at least one recorded checkpoint.
        public bool CanCreate { get; set; }

        // "None" (nothing saved), "UpToDate", or "DataChanged" (refresh to use the current
        // data; the saved text stays readable until then).
        public string Status { get; set; } = "";

        public GameSummaryResponse? Saved { get; set; }

        // What differs between the saved summary's data and the data now (DataChanged only).
        public List<GameSummaryLineResponse> ChangesSinceSaved { get; set; } = new();

        // The current verification of the checkpoints the saved summary used, against the
        // revision it used. Not part of the saved text. Null without a saved summary.
        public GameSummaryVerificationResponse? Verification { get; set; }
    }

    public class GameSummaryResponse
    {
        public Guid Id { get; set; }
        public Guid GameSessionId { get; set; }
        public int Version { get; set; }

        // Which writer produced the text, e.g. "rules-1".
        public string Generator { get; set; } = "";

        public string EvidenceFingerprint { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public DateTime SavedUtc { get; set; }

        // The saved text, in order. A section without content is left out.
        public List<GameSummarySectionResponse> Sections { get; set; } = new();

        // What changed since the previous version; null for version 1.
        public GameSummaryChangeNoteResponse? ChangeNote { get; set; }

        // The checkpoints (and revisions) the summary was written from, in game order.
        public List<GameSummaryUsedCheckpointResponse> Checkpoints { get; set; } = new();
    }

    public class GameSummarySectionResponse
    {
        public string Key { get; set; } = "";
        public string Title { get; set; } = "";
        public List<GameSummaryLineResponse> Lines { get; set; } = new();
        public GameSummaryTableResponse? Table { get; set; }
    }

    public class GameSummaryLineResponse
    {
        public string Key { get; set; } = "";
        public string Text { get; set; } = "";
    }

    public class GameSummaryTableResponse
    {
        public string HomeHeading { get; set; } = "";
        public string AwayHeading { get; set; } = "";
        public List<GameSummaryTableRowResponse> Rows { get; set; } = new();
    }

    public class GameSummaryTableRowResponse
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public string Home { get; set; } = "";
        public string Away { get; set; } = "";
    }

    public class GameSummaryChangeNoteResponse
    {
        public int FromVersion { get; set; }

        // False when the data changed (e.g. a revision) but the summary reads the same.
        public bool TextChanged { get; set; }

        public List<GameSummaryLineResponse> Lines { get; set; } = new();
    }

    public class GameSummaryUsedCheckpointResponse
    {
        public Guid Id { get; set; }
        public int Revision { get; set; }

        // "Q3 5:00", "End of Q4".
        public string Label { get; set; } = "";

        // NotVerified / Verified / ChangedSinceVerified as captured while the summary was
        // prepared (before its write transaction, not at commit). Reference only - see
        // GameSummaryStateResponse.Verification for the current, revision-matched state.
        public string VerificationAtSave { get; set; } = "";
    }

    public class GameSummaryVerificationResponse
    {
        // Checkpoints the summary used, and how many are in each state now.
        public int Checkpoints { get; set; }
        public int Verified { get; set; }
        public int NotVerified { get; set; }
        public int ChangedSinceSummary { get; set; }
        public int NoLongerRecorded { get; set; }

        // The latest checkpoint the summary used still has that revision and it is verified.
        public bool LatestVerified { get; set; }

        public List<GameSummaryCheckpointVerificationResponse> Items { get; set; } = new();
    }

    public class GameSummaryCheckpointVerificationResponse
    {
        public Guid CheckpointId { get; set; }

        // The moment as the summary used it.
        public string Label { get; set; } = "";

        // The revision the summary used, and the checkpoint's revision now (null if gone).
        public int Revision { get; set; }
        public int? CurrentRevision { get; set; }

        // "Verified" (the revision the summary used is current and verified),
        // "NotVerified", "ChangedSinceSummary" (corrected since; no verification of the
        // current data applies to the saved text), or "NoLongerRecorded".
        public string State { get; set; } = "";

        public bool IsLatest { get; set; }
    }

    public class GameSummarySaveResponse
    {
        // "Created", "Updated", "AlreadySaved" (a retry of an applied save), or
        // "Unchanged" (already up to date: nothing was written).
        public string Outcome { get; set; } = "";

        public GameSummaryResponse Summary { get; set; } = new();
    }

    public static class GameSummaryMappings
    {
        public static GameSummaryStateResponse ToResponse(this GameSummaryState state)
        {
            ArgumentNullException.ThrowIfNull(state);
            return new GameSummaryStateResponse
            {
                Game = state.Session.ToResponse(),
                CheckpointCount = state.CheckpointCount,
                CanCreate = state.CanCreate,
                Status = state.Status.ToString(),
                Saved = state.Saved?.ToResponse(),
                ChangesSinceSaved = state.ChangesSinceSaved.Select(ToResponse).ToList(),
                Verification = state.Saved is { } saved ? Verification(saved.Evidence, state.Verification) : null
            };
        }

        public static GameSummaryResponse ToResponse(this GameSummary summary)
        {
            ArgumentNullException.ThrowIfNull(summary);
            var game = summary.Evidence.Game;
            var atSave = summary.VerificationAtSave.ToDictionary(v => v.CheckpointId);
            return new GameSummaryResponse
            {
                Id = summary.Id,
                GameSessionId = summary.GameSessionId,
                Version = summary.Version,
                Generator = summary.Generator,
                EvidenceFingerprint = summary.EvidenceFingerprint,
                CreatedUtc = summary.CreatedUtc,
                SavedUtc = summary.SavedUtc,
                Sections = summary.Document.Sections.Select(s => new GameSummarySectionResponse
                {
                    Key = s.Key,
                    Title = s.Title,
                    Lines = s.Lines.Select(ToResponse).ToList(),
                    Table = s.Table is { } t
                        ? new GameSummaryTableResponse
                        {
                            HomeHeading = t.HomeHeading,
                            AwayHeading = t.AwayHeading,
                            Rows = t.Rows.Select(r => new GameSummaryTableRowResponse { Key = r.Key, Label = r.Label, Home = r.Home, Away = r.Away }).ToList()
                        }
                        : null
                }).ToList(),
                ChangeNote = summary.ChangeNote is { } note
                    ? new GameSummaryChangeNoteResponse
                    {
                        FromVersion = note.FromVersion,
                        TextChanged = note.TextChanged,
                        Lines = note.Lines.Select(ToResponse).ToList()
                    }
                    : null,
                Checkpoints = summary.Evidence.Checkpoints.Select(c => new GameSummaryUsedCheckpointResponse
                {
                    Id = c.Id,
                    Revision = c.Revision,
                    Label = GameSummaryLabels.Moment(c, game),
                    VerificationAtSave = atSave.TryGetValue(c.Id, out var v) ? v.Status.ToString() : CheckpointVerificationStatus.NotVerified.ToString()
                }).ToList()
            };
        }

        private static GameSummaryVerificationResponse Verification(
            GameSummaryEvidence used, IReadOnlyList<GameSummaryCheckpointVerification> items)
        {
            var latestId = used.LatestCheckpoint().Id;
            int Count(GameSummaryVerificationState state) => items.Count(i => i.State == state);
            return new GameSummaryVerificationResponse
            {
                Checkpoints = items.Count,
                Verified = Count(GameSummaryVerificationState.Verified),
                NotVerified = Count(GameSummaryVerificationState.NotVerified),
                ChangedSinceSummary = Count(GameSummaryVerificationState.ChangedSinceSummary),
                NoLongerRecorded = Count(GameSummaryVerificationState.NoLongerRecorded),
                LatestVerified = items.Any(i => i.CheckpointId == latestId && i.State == GameSummaryVerificationState.Verified),
                Items = items.Select(i => new GameSummaryCheckpointVerificationResponse
                {
                    CheckpointId = i.CheckpointId,
                    Label = GameSummaryLabels.Moment(used.FindCheckpoint(i.CheckpointId)!, used.Game),
                    Revision = i.Revision,
                    CurrentRevision = i.CurrentRevision,
                    State = i.State.ToString(),
                    IsLatest = i.CheckpointId == latestId
                }).ToList()
            };
        }

        private static GameSummaryLineResponse ToResponse(GameSummaryLine line) => new() { Key = line.Key, Text = line.Text };
    }
}
