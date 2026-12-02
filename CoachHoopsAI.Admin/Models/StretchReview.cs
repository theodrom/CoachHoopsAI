using CoachHoopsAI.Admin.Helpers;

namespace CoachHoopsAI.Admin.Models;

// The guided post-game review of one stretch: the stretch between two checkpoints. The
// questions, the coach's answers while they work on them, and the deterministic draft
// text. The draft is always built from evidence the API derived from the stored data
// (StretchEvidenceDto) - a preview from the evidence now, a saved draft from the evidence
// it was saved with - so nothing is calculated here that the API does not provide.

/// <summary>One predefined answer to "What stood out in this stretch?".</summary>
public sealed record StretchChoice(string Id, string Label);

/// <summary>An answer to the optional follow-up of a choice.</summary>
public sealed record StretchFollowUpOption(string Id, string Label, string DraftText);

/// <summary>The predefined questions. They ask what the coach saw, so they work however sparse
/// the recorded data is (a score alone is enough). The ids are the API contract.</summary>
public static class StretchQuestions
{
    public const string Question = "What stood out in this stretch?";

    public const string SlowGettingBack = "slow-back";

    public static IReadOnlyList<StretchChoice> Choices { get; } =
    [
        new(SlowGettingBack, "We were slow getting back"),
        new("hard-shots", "We had trouble getting good shots"),
        new("turnovers", "We turned the ball over"),
        new("second-chances", "They got second chances"),
        new("defense-held", "Our defense held up"),
        new("good-shots", "Our offense found good shots"),
    ];

    // The optional follow-up shown under "We were slow getting back".
    public const string SlowGettingBackFollowUp = "When did you notice it?";

    public static IReadOnlyList<StretchFollowUpOption> SlowGettingBackWhen { get; } =
    [
        new("after-turnovers", "After our turnovers", "noticed after our turnovers"),
        new("after-shots", "After our shots", "noticed after our shots"),
        new("both", "In both situations", "noticed after both turnovers and shots"),
        new("not-sure", "Not sure", "not sure when"),
    ];

    public static string Label(string choiceId) => Choices.FirstOrDefault(c => c.Id == choiceId)?.Label ?? choiceId;
}

/// <summary>The coach's answers while they work on them. Sent only by an explicit save.</summary>
public sealed class StretchAnswers
{
    public HashSet<string> Choices { get; } = new();
    public string? SlowBackWhen { get; set; }
    public bool OtherChecked { get; set; }
    public string? OtherText { get; set; }

    /// <summary>"I'm not sure" - on its own or alongside picked choices.</summary>
    public bool NotSure { get; set; }

    /// <summary>The coach chose to skip the question.</summary>
    public bool Skipped { get; set; }

    public void Clear()
    {
        Choices.Clear();
        SlowBackWhen = null;
        OtherChecked = false;
        OtherText = null;
        NotSure = false;
    }

    /// <summary>Replaces the answers with saved ones.</summary>
    public void Load(StretchAnswersDto saved)
    {
        Clear();
        foreach (var id in saved.Choices) Choices.Add(id);
        SlowBackWhen = saved.SlowBackWhen;
        OtherChecked = saved.Other is not null;
        OtherText = saved.Other;
        NotSure = saved.NotSure;
        Skipped = saved.Skipped;
    }

    /// <summary>What the answers say, normalized: hidden or empty inputs do not count.</summary>
    public StretchAnswerSnapshot Snapshot()
    {
        var choices = StretchQuestions.Choices.Where(c => Choices.Contains(c.Id)).Select(c => c.Id).ToList();
        var other = OtherChecked ? (OtherText ?? "").Trim() : null;
        var followUp = choices.Contains(StretchQuestions.SlowGettingBack) ? SlowBackWhen : null;
        var nothing = choices.Count == 0 && other is null && !NotSure;
        return new StretchAnswerSnapshot(string.Join(",", choices), followUp, other, NotSure, Skipped || nothing);
    }
}

/// <summary>Value-equal answers, so the page can tell when they changed.</summary>
public sealed record StretchAnswerSnapshot(string ChoiceIds, string? SlowBackWhen, string? Other, bool NotSure, bool Skipped)
{
    public IReadOnlyList<string> ChoiceList => ChoiceIds.Length == 0 ? [] : ChoiceIds.Split(',');
}

/// <summary>One line of a draft or change list; <see cref="Key"/> names what it says.</summary>
public sealed record StretchLine(string Key, string Text);

/// <summary>Draft text, built once from one evidence snapshot and one set of answers.</summary>
public sealed record StretchDraft(
    string Fingerprint,
    StretchEvidenceDto Evidence,
    StretchAnswerSnapshot Answers,
    IReadOnlyList<StretchLine> Recorded,
    IReadOnlyList<StretchLine> AnswerLines,
    IReadOnlyList<StretchEvidenceObservationDto> Observations,
    IReadOnlyList<StretchLine> Open);

/// <summary>Builds the draft. Deterministic: the same evidence and answers always give the same
/// text. It describes what was recorded and what the coach said; it never adds a cause, a
/// judgment, or a claim that the game ended.</summary>
public static class StretchDraftBuilder
{
    public static StretchDraft Build(StretchEvidenceDto evidence, StretchAnswerSnapshot answers) =>
        new(evidence.Fingerprint,
            evidence,
            answers,
            Describe(evidence),
            AnswerLines(answers),
            evidence.Observations,
            OpenItems(evidence, answers));

    public static string MomentLabel(StretchEvidenceDto e, StretchEvidenceCheckpointDto c) =>
        DisplayFormatting.MomentLabel(c.CurrentPeriod, c.ClockRemainingSeconds, e.Format);

    public static string SideName(StretchEvidenceDto e, string side) => side == "Home" ? e.Game.HomeTeamName : e.Game.AwayTeamName;

    /// <summary>The recorded change between the two moments, from the evidence as returned.</summary>
    public static IReadOnlyList<StretchLine> Describe(StretchEvidenceDto e)
    {
        var g = e.Game;
        var from = MomentLabel(e, e.From);
        var to = MomentLabel(e, e.To);
        var lines = new List<StretchLine>();

        lines.Add(e.ElapsedGameSeconds == 0
            ? new("elapsed", $"{from} and {to} are at the same game time ({DisplayFormatting.FormatClock(e.FromElapsedGameSeconds)}), so no game time passed between them.")
            : new("elapsed", $"From {from} to {to}: {DisplayFormatting.FormatClock(e.ElapsedGameSeconds)} of game time " +
                             $"(game time {DisplayFormatting.FormatClock(e.FromElapsedGameSeconds)} to {DisplayFormatting.FormatClock(e.ToElapsedGameSeconds)})."));

        lines.Add(new("scores",
            $"Score at {from}: {g.HomeTeamName} {e.From.HomeScore}, {g.AwayTeamName} {e.From.AwayScore}. " +
            $"Score at {to}: {g.HomeTeamName} {e.To.HomeScore}, {g.AwayTeamName} {e.To.AwayScore}."));

        var fromMargin = DisplayFormatting.MarginText(e.FromMyTeamMargin).ToLowerInvariant();
        var toMargin = DisplayFormatting.MarginText(e.ToMyTeamMargin).ToLowerInvariant();
        if (e.ScoresConsistent && e.MyTeamMarginChange is int change)
        {
            lines.Add(new("points", $"Points in this stretch: {g.HomeTeamName} {e.HomePoints}, {g.AwayTeamName} {e.AwayPoints}."));
            lines.Add(new("margin", change == 0
                ? $"Margin for {g.MyTeamName}: {fromMargin} at both moments (no change)."
                : $"Margin for {g.MyTeamName}: {fromMargin} to {toMargin} (change {DisplayFormatting.Signed(change)})."));
        }
        else
        {
            var sides = string.Join(" and ", e.DecreasedScoreSides.Select(s => SideName(e, s)));
            lines.Add(new("inconsistent",
                $"The recorded score for {sides} is lower at {to} than at {from}. A score cannot go down, so points and the margin " +
                $"change for this stretch are not given until the entries are corrected. As recorded, {g.MyTeamName} " +
                $"{(e.FromMyTeamMargin == 0 ? "were tied" : $"were {fromMargin}")} at {from} and " +
                $"{(e.ToMyTeamMargin == 0 ? "tied" : toMargin)} at {to}."));
        }

        lines.Add(new("verification", $"Verification: {from} {StatusText(e.From.VerificationStatus)}; {to} {StatusText(e.To.VerificationStatus)}."));
        // What a comparison is, and is not: the change between the two selected
        // checkpoints. Other checkpoints and box-score counts may exist in between; the
        // comparison does not use them and cannot establish a cause.
        lines.Add(new("comparison-scope", "This comparison shows the change between the two selected checkpoints. On its own it cannot establish what caused that change."));
        return lines;
    }

    public static string StatusText(string verificationStatus) => verificationStatus switch
    {
        CheckpointVerificationDto.Verified => "verified",
        CheckpointVerificationDto.ChangedSinceVerified => "corrected since verified (not checked again)",
        _ => "not verified"
    };

    private static IReadOnlyList<StretchLine> AnswerLines(StretchAnswerSnapshot a)
    {
        if (a.Skipped)
            return [new("skipped", "Question skipped - no answer given.")];

        var lines = new List<StretchLine>();
        foreach (var id in a.ChoiceList)
        {
            var text = StretchQuestions.Label(id);
            if (id == StretchQuestions.SlowGettingBack)
            {
                var when = StretchQuestions.SlowGettingBackWhen.FirstOrDefault(w => w.Id == a.SlowBackWhen);
                text += when is null ? " (when: not answered)." : $" - {when.DraftText}.";
            }
            else
            {
                text += ".";
            }
            lines.Add(new($"choice-{id}", text));
        }

        if (a.Other is { } other)
            lines.Add(new("other", other.Length == 0 ? "Other (no details given)." : $"Other: \"{other}\""));

        if (a.NotSure)
            lines.Add(new("not-sure", lines.Count == 0
                ? "Not sure what stood out."
                : "Also marked \"I'm not sure\" - these are tentative."));

        return lines;
    }

    private static IReadOnlyList<StretchLine> OpenItems(StretchEvidenceDto e, StretchAnswerSnapshot a)
    {
        var open = new List<StretchLine>();
        foreach (var cp in new[] { e.From, e.To }.Where(cp => cp.VerificationStatus != CheckpointVerificationDto.Verified))
            open.Add(new($"unverified-{cp.Id}", $"{MomentLabel(e, cp)} is {StatusText(cp.VerificationStatus)}: its recorded score has not been checked."));

        if (!e.ScoresConsistent)
            open.Add(new("inconsistent", "The recorded scores at these two moments need review."));

        if (a.Skipped)
            open.Add(new("answer-skipped", "What stood out in this stretch was not answered."));
        else if (a.NotSure)
            open.Add(new("answer-not-sure", "You were not sure what stood out."));

        if (!a.Skipped && a.ChoiceList.Contains(StretchQuestions.SlowGettingBack) && a.SlowBackWhen is null or "not-sure")
            open.Add(new("followup-open", "When the team was slow getting back is not known."));

        if (e.Observations.Count > 0)
            open.Add(new("observations-scope", "The staff observations are not linked to this stretch; the record does not say whether any of them relate to it."));

        open.Add(new("no-cause", "The comparison alone cannot establish what caused the change, so this draft does not give a cause."));
        return open;
    }
}

/// <summary>What differs between two evidence snapshots of the same pair, in words. Compares the
/// values the API returned; computes nothing new.</summary>
public static class StretchEvidenceChanges
{
    public static IReadOnlyList<StretchLine> Describe(StretchEvidenceDto before, StretchEvidenceDto now)
    {
        var lines = new List<StretchLine>();
        if (before.Fingerprint == now.Fingerprint)
            return lines;

        var (b, n) = (before.Game, now.Game);
        if (b.HomeTeamName != n.HomeTeamName || b.AwayTeamName != n.AwayTeamName || b.MyTeam != n.MyTeam)
            lines.Add(new("teams", $"Team details changed: {b.HomeTeamName} (Home) vs {b.AwayTeamName} (Away), my team {b.MyTeamName} " +
                                   $"→ {n.HomeTeamName} (Home) vs {n.AwayTeamName} (Away), my team {n.MyTeamName}."));

        foreach (var old in new[] { before.From, before.To })
        {
            var cur = now.From.Id == old.Id ? now.From : now.To.Id == old.Id ? now.To : null;
            var label = StretchDraftBuilder.MomentLabel(before, old);
            if (cur is null)
            {
                lines.Add(new($"missing-{old.Id}", $"{label} is no longer part of this stretch."));
                continue;
            }

            if (cur.Revision != old.Revision)
            {
                var details = new List<string>();
                var newLabel = StretchDraftBuilder.MomentLabel(now, cur);
                if (newLabel != label)
                    details.Add($"moment {label} → {newLabel}");
                if (cur.HomeScore != old.HomeScore || cur.AwayScore != old.AwayScore)
                    details.Add($"score {b.HomeTeamName} {old.HomeScore}, {b.AwayTeamName} {old.AwayScore} → " +
                                $"{n.HomeTeamName} {cur.HomeScore}, {n.AwayTeamName} {cur.AwayScore}");
                lines.Add(new($"corrected-{old.Id}",
                    $"{label} was corrected (revision {old.Revision} → {cur.Revision})" +
                    (details.Count == 0 ? " - its box score or other recorded details changed." : $": {string.Join("; ", details)}.")));
            }

            if (cur.VerificationStatus != old.VerificationStatus)
                lines.Add(new($"verification-{old.Id}",
                    $"{label}: {StretchDraftBuilder.StatusText(old.VerificationStatus)} → {StretchDraftBuilder.StatusText(cur.VerificationStatus)}."));
        }

        if (before.ElapsedGameSeconds != now.ElapsedGameSeconds)
            lines.Add(new("elapsed", $"Game time in this stretch: {DisplayFormatting.FormatClock(before.ElapsedGameSeconds)} → {DisplayFormatting.FormatClock(now.ElapsedGameSeconds)}."));

        if (before.HomePoints != now.HomePoints || before.AwayPoints != now.AwayPoints)
            lines.Add(new("points", $"Points in this stretch: {Points(before)} → {Points(now)}."));

        if (before.MyTeamMarginChange != now.MyTeamMarginChange)
            lines.Add(new("margin", $"Margin change for {n.MyTeamName}: {Change(before.MyTeamMarginChange)} → {Change(now.MyTeamMarginChange)}."));

        var beforeIds = before.Observations.ToDictionary(o => o.Id);
        var nowIds = now.Observations.ToDictionary(o => o.Id);
        foreach (var o in now.Observations.Where(o => !beforeIds.ContainsKey(o.Id)))
            lines.Add(new($"observation-added-{o.Id}", $"New staff observation by {o.AuthorName} (name not verified, not linked to this stretch)."));
        foreach (var o in before.Observations.Where(o => !nowIds.ContainsKey(o.Id)))
            lines.Add(new($"observation-removed-{o.Id}", $"A staff observation by {o.AuthorName} is no longer listed."));
        foreach (var o in now.Observations.Where(o => beforeIds.TryGetValue(o.Id, out var was) && (was.Text != o.Text || was.AuthorName != o.AuthorName)))
            lines.Add(new($"observation-changed-{o.Id}", $"A staff observation by {o.AuthorName} reads differently."));

        if (lines.Count == 0)
            lines.Add(new("other", "The recorded data for this stretch changed."));
        return lines;

        string Points(StretchEvidenceDto e) => e.ScoresConsistent
            ? $"{e.Game.HomeTeamName} {e.HomePoints}, {e.Game.AwayTeamName} {e.AwayPoints}"
            : "withheld (a recorded score goes down)";

        static string Change(int? change) => change is int c ? (c == 0 ? "no change" : DisplayFormatting.Signed(c)) : "withheld";
    }
}
