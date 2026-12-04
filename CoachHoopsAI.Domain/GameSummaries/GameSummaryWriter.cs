using System.Globalization;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameReview;
using CoachHoopsAI.Domain.GameSessions;
using static CoachHoopsAI.Domain.GameSummaries.GameSummaryLabels;

namespace CoachHoopsAI.Domain.GameSummaries
{
    // Writes a game summary from its evidence with fixed rules: the same evidence always
    // gives the same text. It describes recorded scores, margins and counts only. It
    // never names a cause, a "run", a winner, or a final score: the latest checkpoint is
    // the latest recorded score, even at the end of regulation.
    //
    // Section keys (in order; a section without content is left out):
    //   coverage        - latest recorded score and time, what the record covers
    //   margin-changes  - up to two margin changes (3+ checkpoints, see the evidence)
    //   development     - every interval between consecutive checkpoints
    //   periods         - points by period where both ends are recorded
    //   extremes        - largest lead/deficit at a checkpoint (2+ checkpoints)
    //   box-score       - the latest checkpoint's box score, missing counts kept missing
    //   scope           - what the record cannot show
    public static class GameSummaryWriter
    {
        // Identifies these rules in a saved summary, so a later writer (or a phrased
        // version) can be told apart from text written by this one.
        public const string Generator = "rules-1";

        public static GameSummaryDocument Write(GameSummaryEvidence evidence)
        {
            ArgumentNullException.ThrowIfNull(evidence);

            var sections = new List<GameSummarySection> { Coverage(evidence) };
            if (MarginChanges(evidence) is { } changes) sections.Add(changes);
            sections.Add(Development(evidence));
            if (Periods(evidence) is { } periods) sections.Add(periods);
            if (Extremes(evidence) is { } extremes) sections.Add(extremes);
            sections.Add(BoxScore(evidence));
            sections.Add(new GameSummarySection
            {
                Key = "scope",
                Title = "What this summary cannot show",
                Lines = [new("no-cause", "These checkpoints show how the score changed between recorded moments. They cannot show what caused a change.")]
            });

            return new GameSummaryDocument { Sections = sections };
        }

        private static GameSummarySection Coverage(GameSummaryEvidence e)
        {
            var g = e.Game;
            var latest = e.LatestCheckpoint();
            var moment = Moment(latest, g);
            var lines = new List<GameSummaryLine>
            {
                new("latest", $"Latest recorded score: {Score(g, latest.HomeScore, latest.AwayScore)} at {moment} ({GameTime(e, latest)})."),
                new("latest-margin", latest.MyTeamMargin == 0
                    ? "The teams were tied at that moment."
                    : $"{g.MyTeamName()} {MarginWords(latest.MyTeamMargin)} at that moment."),
                new("not-final", $"Nothing is recorded after {moment}. A checkpoint does not establish that the game ended, so this is not a final score.")
            };

            if (e.Checkpoints.Count == 1)
            {
                lines.Add(new("checkpoints", $"1 checkpoint, at {moment}. How the score developed before or after it is not recorded."));
            }
            else
            {
                lines.Add(new("checkpoints", $"{e.Checkpoints.Count} checkpoints, {Moment(e.Checkpoints[0], g)} to {moment}."));
                if (e.LongestGap.Seconds > 0)
                {
                    var from = e.LongestGap.FromCheckpointId is Guid id ? Moment(e.FindCheckpoint(id)!, g) : "the start of the game";
                    lines.Add(new("longest-gap",
                        $"Longest stretch with no checkpoint: {Clock(e.LongestGap.Seconds)} of game time, {from} to {Moment(e.FindCheckpoint(e.LongestGap.ToCheckpointId)!, g)}."));
                }
            }

            return new GameSummarySection { Key = "coverage", Title = "What this covers", Lines = lines };
        }

        private static GameSummarySection? MarginChanges(GameSummaryEvidence e)
        {
            if (e.MarginChanges.Count == 0)
                return null;

            var g = e.Game;
            var lines = e.MarginChanges.Select((c, i) =>
            {
                var from = Moment(e.FindCheckpoint(c.FromCheckpointId)!, g);
                var to = Moment(e.FindCheckpoint(c.ToCheckpointId)!, g);
                return new GameSummaryLine($"margin-change-{i + 1}",
                    $"{g.MyTeamName()} went from {Standing(c.FromMyTeamMargin)} at {from} to {Standing(c.ToMyTeamMargin)} at {to} " +
                    $"({Signed(c.ToMyTeamMargin - c.FromMyTeamMargin)}).");
            }).ToList();

            return new GameSummarySection { Key = "margin-changes", Title = "How the margin changed", Lines = lines };
        }

        private static GameSummarySection Development(GameSummaryEvidence e)
        {
            var g = e.Game;
            var first = e.Checkpoints[0];
            var lines = new List<GameSummaryLine>
            {
                new("first", $"By {Moment(first, g)} ({Clock(first.ElapsedGameSeconds)} played): {Score(g, first.HomeScore, first.AwayScore)}. " +
                             $"{MarginSentence(g, first.MyTeamMargin)}.")
            };

            for (var i = 0; i < e.Steps.Count; i++)
            {
                var s = e.Steps[i];
                var from = Moment(e.FindCheckpoint(s.FromCheckpointId)!, g);
                var to = Moment(e.FindCheckpoint(s.ToCheckpointId)!, g);
                var duration = s.ElapsedGameSeconds == 0 ? "same game time" : Clock(s.ElapsedGameSeconds);
                var margins = $"{g.MyTeamName()} {MarginWords(s.FromMyTeamMargin)} → {MarginWords(s.ToMyTeamMargin)}";

                lines.Add(new($"step-{i + 1}", s.MyTeamMarginChange is int change
                    ? $"{from} → {to} ({duration}): {Score(g, s.HomePoints!.Value, s.AwayPoints!.Value)}. " +
                      $"{margins} ({(change == 0 ? "no change" : Signed(change))})."
                    : $"{from} → {to} ({duration}): the recorded score for {Sides(g, s.DecreasedScoreSides)} is lower at {to} than at {from}, " +
                      $"so points for this interval are withheld until the entries are corrected. As recorded, {margins}."));
            }

            return new GameSummarySection { Key = "development", Title = "How the score developed", Lines = lines };
        }

        private static GameSummarySection? Periods(GameSummaryEvidence e)
        {
            if (e.PeriodTotals.Count == 0)
                return null;

            var g = e.Game;
            var lines = e.PeriodTotals.Select(p =>
            {
                var label = p.EndClockRemainingSeconds == 0
                    ? Period(p.Period, g.RegulationPeriods)
                    : $"{Period(p.Period, g.RegulationPeriods)} through {Clock(p.EndClockRemainingSeconds)} remaining";
                var key = $"period-{p.Period}";
                if (p.HomePoints is int home && p.AwayPoints is int away)
                    return new GameSummaryLine(key, $"{label}: {Score(g, home, away)}.");

                var start = Moment(e.FindCheckpoint(p.StartCheckpointId!.Value)!, g);
                var end = Moment(e.FindCheckpoint(p.EndCheckpointId)!, g);
                return new GameSummaryLine(key,
                    $"{label}: withheld - the recorded score for {Sides(g, p.DecreasedScoreSides)} is lower at {end} than at {start}.");
            }).ToList();

            lines.Add(new("periods-scope",
                "A period is listed only when the score at its start and at its end (or at its latest checkpoint) is recorded. " +
                "A partial period is labelled with the latest clock recorded in it."));

            return new GameSummarySection { Key = "periods", Title = "Points by period", Lines = lines };
        }

        private static GameSummarySection? Extremes(GameSummaryEvidence e)
        {
            if (e.Checkpoints.Count < 2)
                return null;

            var g = e.Game;
            var my = g.MyTeamName();
            return new GameSummarySection
            {
                Key = "extremes",
                Title = "At recorded checkpoints",
                Lines =
                [
                    new("largest-lead", e.LargestLead is { } lead
                        ? $"Largest {my} lead at a checkpoint: {lead.MyTeamMargin} ({Moment(e.FindCheckpoint(lead.CheckpointId)!, g)})."
                        : $"{my} were not ahead at any checkpoint."),
                    new("largest-deficit", e.LargestDeficit is { } deficit
                        ? $"Largest {my} deficit at a checkpoint: {-deficit.MyTeamMargin} ({Moment(e.FindCheckpoint(deficit.CheckpointId)!, g)})."
                        : $"{my} were not behind at any checkpoint."),
                    new("between", "These are the margins at the saved checkpoints; the margin between checkpoints is not recorded.")
                ]
            };
        }

        private static GameSummarySection BoxScore(GameSummaryEvidence e)
        {
            var g = e.Game;
            var latest = Moment(e.FindCheckpoint(e.BoxScore.CheckpointId)!, g);
            var (home, away) = (e.BoxScore.Home, e.BoxScore.Away);
            var title = $"Box score as of {latest}";

            if (NothingRecorded(home) && NothingRecorded(away))
            {
                return new GameSummarySection
                {
                    Key = "box-score",
                    Title = title,
                    Lines = [new("none", $"No box-score counts were recorded at {latest}, the latest checkpoint.")]
                };
            }

            var rows = new List<GameSummaryTableRow>
            {
                Shooting("field-goals", "Field goals", home.FieldGoalsMade, home.FieldGoalsAttempted, away.FieldGoalsMade, away.FieldGoalsAttempted),
                Shooting("three-pointers", "Three-pointers", home.ThreePointsMade, home.ThreePointsAttempted, away.ThreePointsMade, away.ThreePointsAttempted),
                Shooting("free-throws", "Free throws", home.FreeThrowsMade, home.FreeThrowsAttempted, away.FreeThrowsMade, away.FreeThrowsAttempted),
                Count("offensive-rebounds", "Offensive rebounds", home.OffensiveRebounds, away.OffensiveRebounds),
                Count("defensive-rebounds", "Defensive rebounds", home.DefensiveRebounds, away.DefensiveRebounds),
                Count("assists", "Assists", home.Assists, away.Assists),
                Count("turnovers", "Turnovers", home.Turnovers, away.Turnovers),
                Count("steals", "Steals", home.Steals, away.Steals),
                Count("blocks", "Blocks", home.Blocks, away.Blocks),
                Count("personal-fouls", "Personal fouls", home.PersonalFouls, away.PersonalFouls)
            };

            return new GameSummarySection
            {
                Key = "box-score",
                Title = title,
                Table = new GameSummaryTable { HomeHeading = g.HomeTeamName, AwayHeading = g.AwayTeamName, Rows = rows },
                Lines =
                [
                    new("box-score-scope", $"Counts are cumulative at {latest}, the latest checkpoint. A count not recorded there is shown as " +
                                           "not recorded, even if an earlier checkpoint has it.")
                ]
            };
        }

        private const string NotRecorded = "not recorded";

        private static GameSummaryTableRow Count(string key, string label, int? home, int? away) =>
            new(key, label, home?.ToString(CultureInfo.InvariantCulture) ?? NotRecorded, away?.ToString(CultureInfo.InvariantCulture) ?? NotRecorded);

        private static GameSummaryTableRow Shooting(string key, string label, int? homeMade, int? homeAttempted, int? awayMade, int? awayAttempted) =>
            new(key, label, ShootingText(homeMade, homeAttempted), ShootingText(awayMade, awayAttempted));

        // Makes and attempts as recorded, with a percentage only when the two are valid
        // together - the same rule as an interval percentage, over the game so far.
        private static string ShootingText(int? made, int? attempted)
        {
            if (made is null && attempted is null) return NotRecorded;
            if (attempted is null) return $"{made} made (attempts not recorded)";
            if (made is null) return $"{attempted} attempted (makes not recorded)";

            var percentage = IntervalPercentage.From(new IntervalCount("made", 0, made), new IntervalCount("attempted", 0, attempted));
            return percentage.Status switch
            {
                IntervalPercentageStatus.Available => $"{made}/{attempted} ({Percent(percentage.Value!.Value)})",
                IntervalPercentageStatus.NoAttempts => $"{made}/{attempted} (no attempts)",
                _ => $"{made}/{attempted} (more makes than attempts - needs review)"
            };
        }

        private static bool NothingRecorded(CheckpointTeamStats s) =>
            s.Points is null && s.FieldGoalsMade is null && s.FieldGoalsAttempted is null && s.ThreePointsMade is null
            && s.ThreePointsAttempted is null && s.FreeThrowsMade is null && s.FreeThrowsAttempted is null
            && s.OffensiveRebounds is null && s.DefensiveRebounds is null && s.Assists is null && s.Turnovers is null
            && s.Steals is null && s.Blocks is null && s.PersonalFouls is null;

        // Display rounding (one decimal) of a full-precision ratio.
        private static string Percent(double ratio) => (ratio * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

        private static string GameTime(GameSummaryEvidence e, GameSummaryCheckpoint c) =>
            c.ElapsedGameSeconds <= e.RegulationSeconds
                ? $"game time {Clock(c.ElapsedGameSeconds)} of {Clock(e.RegulationSeconds)}"
                : $"game time {Clock(c.ElapsedGameSeconds)}: {Clock(e.RegulationSeconds)} of regulation and " +
                  $"{Clock(c.ElapsedGameSeconds - e.RegulationSeconds)} of overtime";

        private static string Score(GameSummaryGame g, int home, int away) => $"{g.HomeTeamName} {home}, {g.AwayTeamName} {away}";

        private static string Sides(GameSummaryGame g, IEnumerable<TeamSide> sides) => string.Join(" and ", sides.Select(g.TeamName));

        // "up 3", "down 5", "tied".
        private static string MarginWords(int margin) => margin == 0 ? "tied" : margin > 0 ? $"up {margin}" : $"down {-margin}";

        // "5 ahead", "5 behind", "tied".
        private static string Standing(int margin) => margin == 0 ? "tied" : margin > 0 ? $"{margin} ahead" : $"{-margin} behind";

        private static string MarginSentence(GameSummaryGame g, int margin) =>
            margin == 0 ? "Tied" : $"{g.MyTeamName()} {MarginWords(margin)}";
    }
}
