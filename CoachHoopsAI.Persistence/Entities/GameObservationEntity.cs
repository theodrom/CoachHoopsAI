namespace CoachHoopsAI.Persistence.Entities
{
    // One row per staff observation (staff review). Append-only: rows are inserted and
    // never updated or deleted by the app.
    public sealed class GameObservationEntity
    {
        public Guid Id { get; set; }
        public Guid GameSessionId { get; set; }

        // Client-generated id of the submission; unique per game, so a retry can never
        // store a second row.
        public Guid OperationId { get; set; }

        // Self-declared by the writer; not a verified identity.
        public string AuthorName { get; set; } = "";

        public string Text { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
    }
}
