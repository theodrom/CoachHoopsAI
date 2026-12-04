using static CoachHoopsAI.Domain.GameSummaries.GameSummaryLabels;

namespace CoachHoopsAI.Domain.GameSummaries
{
    // What differs between two evidence snapshots of one game, in short lines: used for
    // the "data changed since this summary was saved" list and for the note a refresh
    // leaves on the new version. Compares recorded values only; verification is not
    // evidence and never appears here.
    public static class GameSummaryChanges
    {
        public static IReadOnlyList<GameSummaryLine> Between(GameSummaryEvidence before, GameSummaryEvidence now)
        {
            ArgumentNullException.ThrowIfNull(before);
            ArgumentNullException.ThrowIfNull(now);

            var lines = new List<GameSummaryLine>();
            var (b, n) = (before.Game, now.Game);
            if (b.HomeTeamName != n.HomeTeamName || b.AwayTeamName != n.AwayTeamName || b.MyTeam != n.MyTeam)
                lines.Add(new("teams", $"Team details changed: {b.HomeTeamName} vs {b.AwayTeamName} (my team {b.MyTeamName()}) " +
                                       $"→ {n.HomeTeamName} vs {n.AwayTeamName} (my team {n.MyTeamName()})."));

            foreach (var old in before.Checkpoints)
            {
                var label = Moment(old, b);
                var cur = now.FindCheckpoint(old.Id);
                if (cur is null)
                {
                    lines.Add(new($"removed-{old.Id}", $"{label} is no longer recorded."));
                    continue;
                }
                if (cur.Revision == old.Revision)
                    continue;

                var details = new List<string>();
                var newLabel = Moment(cur, n);
                if (newLabel != label)
                    details.Add($"moment {label} → {newLabel}");
                if (cur.HomeScore != old.HomeScore)
                    details.Add($"{n.HomeTeamName} {old.HomeScore} → {cur.HomeScore}");
                if (cur.AwayScore != old.AwayScore)
                    details.Add($"{n.AwayTeamName} {old.AwayScore} → {cur.AwayScore}");

                lines.Add(new($"corrected-{old.Id}",
                    $"{label} corrected (revision {old.Revision} → {cur.Revision})" +
                    (details.Count == 0 ? ": the score and moment are unchanged; its box score or other recorded details changed." : $": {string.Join("; ", details)}.")));
            }

            foreach (var added in now.Checkpoints.Where(c => before.FindCheckpoint(c.Id) is null))
                lines.Add(new($"added-{added.Id}",
                    $"{Moment(added, n)} added: {n.HomeTeamName} {added.HomeScore}, {n.AwayTeamName} {added.AwayScore}."));

            if (lines.Count == 0 && before.Fingerprint() != now.Fingerprint())
                lines.Add(new("other", "The recorded data changed."));
            return lines;
        }
    }
}
