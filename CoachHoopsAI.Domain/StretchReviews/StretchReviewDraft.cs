namespace CoachHoopsAI.Domain.StretchReviews
{
    // The saved draft of a guided stretch review: one shared draft per game and
    // checkpoint pair (local handoff prototype). It holds the coach's answers and the
    // evidence they were reviewed against; the draft text itself is generated
    // deterministically from the two, so it is not stored.
    //
    // There is no author and no approval status: anyone reviewing the pair can
    // replace it with an explicit save, and nothing about a draft is verified.
    //
    // Version starts at 1 and increases with every save. A save names the version it
    // replaces, so a save based on an older version never overwrites a newer one.
    // LastOperationId is the client-generated id of the save that wrote this version:
    // a retry of that save (after a lost response) is recognized and changes nothing.
    public sealed record StretchReviewDraft
    {
        public const int FirstVersion = 1;

        public required Guid Id { get; init; }
        public required Guid GameSessionId { get; init; }
        public required StretchPair Pair { get; init; }
        public required int Version { get; init; }
        public required StretchAnswers Answers { get; init; }
        public required StretchEvidence Evidence { get; init; }
        public required string EvidenceFingerprint { get; init; }
        public required DateTime CreatedUtc { get; init; }
        public required DateTime SavedUtc { get; init; }
        public required Guid LastOperationId { get; init; }

        // This version is exactly what the given save would write.
        public bool IsSameSave(StretchAnswers answers, string evidenceFingerprint)
        {
            ArgumentNullException.ThrowIfNull(answers);
            return EvidenceFingerprint == evidenceFingerprint && Answers.SameAs(answers.Normalized());
        }
    }
}
