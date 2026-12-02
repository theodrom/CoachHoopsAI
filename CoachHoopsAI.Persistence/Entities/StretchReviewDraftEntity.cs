namespace CoachHoopsAI.Persistence.Entities
{
    // One row per saved stretch-review draft: at most one per game and checkpoint pair.
    // The pair is stored in StretchPair order (FirstCheckpointId < SecondCheckpointId by
    // Guid ordering), so the two selection orders find the same row.
    //
    // There is deliberately no foreign key to GameCheckpoints: a draft stays readable
    // after one of its checkpoints is gone, from the evidence saved with it.
    public sealed class StretchReviewDraftEntity
    {
        public Guid Id { get; set; }
        public Guid GameSessionId { get; set; }
        public Guid FirstCheckpointId { get; set; }
        public Guid SecondCheckpointId { get; set; }

        // Starts at 1; every save increments it. An update writes only if the stored
        // version is still the one the save replaces.
        public int Version { get; set; }

        // The coach's answers and the server-derived evidence, as JSON snapshots.
        public string AnswersJson { get; set; } = "";
        public string EvidenceJson { get; set; } = "";
        public string EvidenceFingerprint { get; set; } = "";

        public DateTime CreatedUtc { get; set; }
        public DateTime SavedUtc { get; set; }

        // Client-generated id of the save that wrote this version (retry detection).
        public Guid LastOperationId { get; set; }
    }
}
