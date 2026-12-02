namespace CoachHoopsAI.Domain.StretchReviews
{
    // The two checkpoints of a stretch review, in a fixed order that does not depend
    // on which one the coach picked first: selecting the same two checkpoints in
    // reverse order is the same pair, so it opens the same shared draft.
    //
    // The order is .NET's Guid ordering. It is only a storage key (the stretch itself
    // is always shown in game order), and every lookup normalizes the same way.
    public readonly record struct StretchPair
    {
        public Guid FirstCheckpointId { get; }
        public Guid SecondCheckpointId { get; }

        private StretchPair(Guid first, Guid second)
        {
            FirstCheckpointId = first;
            SecondCheckpointId = second;
        }

        public static StretchPair Of(Guid a, Guid b)
        {
            if (a == Guid.Empty || b == Guid.Empty)
                throw new ArgumentException("Both checkpoint ids are required.");
            if (a == b)
                throw new ArgumentException("A stretch needs two different checkpoints.");

            return a.CompareTo(b) < 0 ? new StretchPair(a, b) : new StretchPair(b, a);
        }

        public bool Contains(Guid checkpointId) => checkpointId == FirstCheckpointId || checkpointId == SecondCheckpointId;
    }
}
