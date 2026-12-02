namespace CoachHoopsAI.Domain.StretchReviews
{
    // The predefined question set of the guided stretch review, by stable id. The
    // coach-facing labels live in the client (Admin); the ids are the contract, so a
    // saved draft keeps its meaning however a label is worded later.
    public static class StretchQuestions
    {
        public const string SlowGettingBack = "slow-back";

        public static IReadOnlyList<string> ChoiceIds { get; } =
            [SlowGettingBack, "hard-shots", "turnovers", "second-chances", "defense-held", "good-shots"];

        // Optional follow-up of SlowGettingBack: when the coach noticed it.
        public static IReadOnlyList<string> SlowGettingBackWhenIds { get; } =
            ["after-turnovers", "after-shots", "both", "not-sure"];

        public const int OtherMaxLength = 300;
    }

    // A coach's answers to "What stood out in this stretch?". Stored with a saved
    // draft exactly as answered: choices in question order, an optional follow-up, an
    // optional "Other" text (empty when ticked without details), "I'm not sure", or
    // skipped. Answers are the coach's view, not findings.
    public sealed record StretchAnswers
    {
        public IReadOnlyList<string> Choices { get; init; } = [];
        public string? SlowBackWhen { get; init; }

        // Null: "Other" not ticked. Empty: ticked without details.
        public string? Other { get; init; }

        public bool NotSure { get; init; }
        public bool Skipped { get; init; }

        // What is wrong with these answers, if anything. A skipped question carries no
        // other answer; a follow-up needs its choice; ids must be known and unique.
        public IReadOnlyList<string> Problems()
        {
            var problems = new List<string>();
            if (Choices.Any(c => !StretchQuestions.ChoiceIds.Contains(c)))
                problems.Add("Unknown choice.");
            if (Choices.Distinct().Count() != Choices.Count)
                problems.Add("A choice is listed twice.");
            if (SlowBackWhen is not null && !StretchQuestions.SlowGettingBackWhenIds.Contains(SlowBackWhen))
                problems.Add("Unknown follow-up answer.");
            if (SlowBackWhen is not null && !Choices.Contains(StretchQuestions.SlowGettingBack))
                problems.Add("The follow-up answer needs its choice.");
            if (Other is { Length: > StretchQuestions.OtherMaxLength })
                problems.Add($"\"Other\" can be at most {StretchQuestions.OtherMaxLength} characters.");
            if (Skipped && (Choices.Count > 0 || Other is not null || NotSure))
                problems.Add("A skipped question has no other answers.");
            return problems;
        }

        // Choices in question order and Other trimmed, so equal answers compare equal.
        public StretchAnswers Normalized() => this with
        {
            Choices = StretchQuestions.ChoiceIds.Where(Choices.Contains).ToList(),
            Other = Other?.Trim()
        };

        // Value equality including the choice list (records compare lists by reference).
        public bool SameAs(StretchAnswers other)
        {
            ArgumentNullException.ThrowIfNull(other);
            return Choices.SequenceEqual(other.Choices)
                && SlowBackWhen == other.SlowBackWhen
                && Other == other.Other
                && NotSure == other.NotSure
                && Skipped == other.Skipped;
        }
    }
}
