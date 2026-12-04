namespace CoachHoopsAI.Persistence.Entities
{
    // The saved post-game summary of one game (at most one per game). The evidence, the
    // text, the verification snapshot and the change note are JSON snapshots, written
    // together with every version.
    //
    // There is deliberately no foreign key to the checkpoints: a summary stays readable
    // from its saved evidence whatever happens to them later.
    public sealed class GameSummaryEntity
    {
        public Guid Id { get; set; }
        public Guid GameSessionId { get; set; }

        // Starts at 1; every refresh increments it. An update writes only if the stored
        // version is still the one the refresh replaces.
        public int Version { get; set; }

        public string Generator { get; set; } = "";

        public string EvidenceJson { get; set; } = "";
        public string EvidenceFingerprint { get; set; } = "";
        public string DocumentJson { get; set; } = "";
        public string VerificationJson { get; set; } = "";

        // Null for the first version.
        public string? ChangeNoteJson { get; set; }

        public DateTime CreatedUtc { get; set; }
        public DateTime SavedUtc { get; set; }

        // Client-generated id of the save that wrote this version (retry detection).
        public Guid LastOperationId { get; set; }
    }
}
