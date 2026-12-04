using System.Text.RegularExpressions;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.GameSummaries;

namespace CoachHoopsAI.Domain.Tests.GameSummaries;

// Synthetic games for the summary tests. Harbor Hawks (Home) vs Riverside Lions (Away,
// My team), 4x10 with 5-minute overtime.
internal static class SummaryGames
{
    public static readonly Guid GameId = Guid.NewGuid();

    public static readonly GameSessionDetails Details = new()
    {
        HomeTeamName = "Harbor Hawks",
        AwayTeamName = "Riverside Lions",
        MyTeam = TeamSide.Away,
        GameDate = new DateOnly(2026, 11, 28),
        GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
    };

    public static GameCheckpoint Checkpoint(int period, string clock, int home, int away,
        CheckpointTeamStats? homeStats = null, CheckpointTeamStats? awayStats = null) => new()
    {
        Id = Guid.NewGuid(),
        GameSessionId = GameId,
        Source = clock == "0:00" ? CheckpointSource.PeriodEnd : CheckpointSource.Manual,
        CreatedUtc = new DateTime(2026, 11, 28, 20, 0, 0, DateTimeKind.Utc),
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.Parse("0:" + clock) },
            HomeScore = home,
            AwayScore = away,
            HomeStats = homeStats ?? CheckpointTeamStats.Unknown,
            AwayStats = awayStats ?? CheckpointTeamStats.Unknown
        }
    };

    // The partial Q4 record: recorded deep into Q4, nothing after Q4 1:12.
    public static List<GameCheckpoint> PartialQ4() =>
    [
        Checkpoint(1, "0:00", 14, 18).Verified(new DateTime(2026, 11, 28, 21, 0, 0, DateTimeKind.Utc)),
        Checkpoint(2, "0:00", 30, 35,
            new CheckpointTeamStats { Turnovers = 6, PersonalFouls = 9 },
            new CheckpointTeamStats { Turnovers = 7, PersonalFouls = 11 }).Verified(new DateTime(2026, 11, 28, 21, 0, 0, DateTimeKind.Utc)),
        Checkpoint(3, "5:00", 43, 38),
        Checkpoint(3, "0:00", 50, 49),
        Checkpoint(4, "1:12", 61, 64,
            new CheckpointTeamStats { Turnovers = 10, PersonalFouls = 17 },
            new CheckpointTeamStats
            {
                FieldGoalsMade = 23, FieldGoalsAttempted = 55, ThreePointsMade = 7, ThreePointsAttempted = 21,
                FreeThrowsMade = 11, FreeThrowsAttempted = 16, Turnovers = 13, PersonalFouls = 19
            })
    ];

    public static string Line(GameSummaryDocument document, string section, string key) =>
        document.Section(section)!.Lines.Single(l => l.Key == key).Text;

    public static IEnumerable<string> AllText(GameSummaryDocument document) =>
        document.Sections.SelectMany(s => new[] { s.Title }
            .Concat(s.Lines.Select(l => l.Text))
            .Concat(s.Table?.Rows.SelectMany(r => new[] { r.Label, r.Home, r.Away }) ?? []));
}

public class GameSummaryEvidenceTests
{
    [Fact]
    public void PartialQ4_UsesTheGameReviewCalculations()
    {
        var checkpoints = SummaryGames.PartialQ4();
        var e = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        Assert.Equal(checkpoints.Select(c => c.Id), e.Checkpoints.Select(c => c.Id));
        Assert.Equal([600, 1200, 1500, 1800, 2328], e.Checkpoints.Select(c => c.ElapsedGameSeconds));
        Assert.Equal([4, 5, -5, -1, 3], e.Checkpoints.Select(c => c.MyTeamMargin));
        Assert.Equal([1, -10, 4, 4], e.Steps.Select(s => s.MyTeamMarginChange!.Value));
        Assert.Equal(2400, e.RegulationSeconds);

        // Largest at a checkpoint, never "of the game".
        Assert.Equal((checkpoints[1].Id, 5), (e.LargestLead!.CheckpointId, e.LargestLead.MyTeamMargin));
        Assert.Equal((checkpoints[2].Id, -5), (e.LargestDeficit!.CheckpointId, e.LargestDeficit.MyTeamMargin));

        // The box score is the latest checkpoint's, as recorded.
        Assert.Equal(checkpoints[4].Id, e.BoxScore.CheckpointId);
        Assert.Null(e.BoxScore.Home.FieldGoalsMade);
        Assert.Equal(23, e.BoxScore.Away.FieldGoalsMade);
    }

    [Fact]
    public void PartialQ4_MarginChanges_AreTheTwoLargestRuns_InGameOrder()
    {
        var checkpoints = SummaryGames.PartialQ4();
        var e = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        // Runs: End of Q1 -> End of Q2 (+1), End of Q2 -> Q3 5:00 (-10), Q3 5:00 -> Q4 1:12 (+8).
        Assert.Equal(2, e.MarginChanges.Count);
        Assert.Equal((checkpoints[1].Id, checkpoints[2].Id, 5, -5),
            (e.MarginChanges[0].FromCheckpointId, e.MarginChanges[0].ToCheckpointId, e.MarginChanges[0].FromMyTeamMargin, e.MarginChanges[0].ToMyTeamMargin));
        Assert.Equal((checkpoints[2].Id, checkpoints[4].Id, -5, 3),
            (e.MarginChanges[1].FromCheckpointId, e.MarginChanges[1].ToCheckpointId, e.MarginChanges[1].FromMyTeamMargin, e.MarginChanges[1].ToMyTeamMargin));
    }

    [Fact]
    public void PartialQ4_PeriodTotals_IncludeThePartialFourthQuarter()
    {
        var checkpoints = SummaryGames.PartialQ4();
        var e = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        Assert.Equal([1, 2, 3, 4], e.PeriodTotals.Select(p => p.Period));
        Assert.Equal([(14, 18), (16, 17), (20, 14), (11, 15)], e.PeriodTotals.Select(p => (p.HomePoints!.Value, p.AwayPoints!.Value)));
        Assert.Null(e.PeriodTotals[0].StartCheckpointId);
        Assert.Equal([0, 0, 0, 72], e.PeriodTotals.Select(p => p.EndClockRemainingSeconds));
    }

    [Fact]
    public void FewerThanThreeCheckpoints_HaveNoMarginChanges()
    {
        var two = new[] { SummaryGames.Checkpoint(1, "6:00", 6, 9), SummaryGames.Checkpoint(3, "0:00", 48, 41) };
        Assert.Empty(GameSummaryEvidence.For(SummaryGames.Details, two).MarginChanges);
        Assert.Empty(GameSummaryEvidence.For(SummaryGames.Details, two.Take(1)).MarginChanges);
    }

    [Fact]
    public void MarginChanges_TiesGoToTheEarlierRun_AndAreListedInGameOrder()
    {
        // Margins (My team = Away): 0, +4, 0, +4, 0 - four runs of size 4.
        var checkpoints = new[]
        {
            SummaryGames.Checkpoint(1, "8:00", 2, 2),
            SummaryGames.Checkpoint(1, "6:00", 2, 6),
            SummaryGames.Checkpoint(1, "4:00", 6, 6),
            SummaryGames.Checkpoint(1, "2:00", 6, 10),
            SummaryGames.Checkpoint(1, "0:00", 10, 10)
        };
        var e = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        Assert.Equal([checkpoints[0].Id, checkpoints[1].Id], e.MarginChanges.Select(c => c.FromCheckpointId));
    }

    [Fact]
    public void MarginChanges_AnIntervalWithNoChange_NeitherEndsNorExtendsARun()
    {
        // Margins: 0, +3, +3, +6, +2 -> one run 0 -> +6 across the flat interval, then -4.
        var checkpoints = new[]
        {
            SummaryGames.Checkpoint(1, "8:00", 2, 2),
            SummaryGames.Checkpoint(1, "6:00", 2, 5),
            SummaryGames.Checkpoint(1, "4:00", 4, 7),
            SummaryGames.Checkpoint(1, "2:00", 4, 10),
            SummaryGames.Checkpoint(1, "0:00", 10, 12)
        };
        var e = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        Assert.Equal(2, e.MarginChanges.Count);
        Assert.Equal((0, 6), (e.MarginChanges[0].FromMyTeamMargin, e.MarginChanges[0].ToMyTeamMargin));
        Assert.Equal(checkpoints[3].Id, e.MarginChanges[0].ToCheckpointId);
        Assert.Equal((6, 2), (e.MarginChanges[1].FromMyTeamMargin, e.MarginChanges[1].ToMyTeamMargin));
    }

    [Fact]
    public void MarginChanges_AnIntervalWithADecreasedScore_EndsTheRun()
    {
        // Margins: 0, +4, (Home score goes down) +8, +12 - the withheld interval splits the runs.
        var checkpoints = new[]
        {
            SummaryGames.Checkpoint(1, "8:00", 2, 2),
            SummaryGames.Checkpoint(1, "6:00", 2, 6),
            SummaryGames.Checkpoint(1, "4:00", 1, 9),
            SummaryGames.Checkpoint(1, "2:00", 1, 13)
        };
        var e = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        Assert.Null(e.Steps[1].MyTeamMarginChange);
        Assert.Equal([(0, 4), (8, 12)], e.MarginChanges.Select(c => (c.FromMyTeamMargin, c.ToMyTeamMargin)));
    }

    [Fact]
    public void PeriodTotals_NeedTheStartOfThePeriod_ExceptTheFirst()
    {
        // Sparse: Q1 6:00, End of Q3. Q1 is from the start of the game; Q3 has no recorded start.
        var checkpoints = new[] { SummaryGames.Checkpoint(1, "6:00", 6, 9), SummaryGames.Checkpoint(3, "0:00", 48, 41) };
        var e = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        var q1 = Assert.Single(e.PeriodTotals);
        Assert.Equal((1, 360, 6, 9), (q1.Period, q1.EndClockRemainingSeconds, q1.HomePoints!.Value, q1.AwayPoints!.Value));
    }

    [Fact]
    public void PeriodTotals_AcceptTheStartOfThePeriodAtItsFullClock()
    {
        var checkpoints = new[] { SummaryGames.Checkpoint(3, "10:00", 40, 40), SummaryGames.Checkpoint(3, "0:00", 55, 50) };
        var e = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        var q3 = Assert.Single(e.PeriodTotals);
        Assert.Equal((3, checkpoints[0].Id, 15, 10), (q3.Period, q3.StartCheckpointId, q3.HomePoints!.Value, q3.AwayPoints!.Value));
    }

    [Fact]
    public void PeriodTotals_AreWithheld_WhenARecordedScoreGoesDown()
    {
        var checkpoints = new[] { SummaryGames.Checkpoint(2, "0:00", 40, 40), SummaryGames.Checkpoint(3, "0:00", 38, 50) };
        var e = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        var q3 = e.PeriodTotals.Single(p => p.Period == 3);
        Assert.Null(q3.HomePoints);
        Assert.Null(q3.AwayPoints);
        Assert.Equal([TeamSide.Home], q3.DecreasedScoreSides);
    }

    [Fact]
    public void ASummaryNeedsACheckpoint() =>
        Assert.Throws<ArgumentException>(() => GameSummaryEvidence.For(SummaryGames.Details, []));

    [Fact]
    public void Fingerprint_IgnoresVerification_ButChangesWithAnyCorrection()
    {
        var checkpoints = SummaryGames.PartialQ4();
        var before = GameSummaryEvidence.For(SummaryGames.Details, checkpoints).Fingerprint();

        // Verifying changes no data and no revision.
        var verified = checkpoints.Select(c => c.Verified(DateTime.UtcNow)).ToList();
        Assert.Equal(before, GameSummaryEvidence.For(SummaryGames.Details, verified).Fingerprint());

        // A correction that changes only a box-score count of an earlier checkpoint still
        // raises its revision, so the summary becomes stale.
        var corrected = checkpoints.ToList();
        corrected[1] = corrected[1].Corrected(corrected[1].Entry with
        {
            HomeStats = new CheckpointTeamStats { Turnovers = 6, PersonalFouls = 10 }
        }, DateTime.UtcNow);
        Assert.NotEqual(before, GameSummaryEvidence.For(SummaryGames.Details, corrected).Fingerprint());

        // A renamed team changes it too.
        Assert.NotEqual(before, GameSummaryEvidence.For(SummaryGames.Details with { HomeTeamName = "Bay Hawks" }, checkpoints).Fingerprint());
    }
}

public class GameSummaryWriterTests
{
    [Fact]
    public void PartialQ4_LeadsWithTheLatestRecordedScore_AndIsNeverFinal()
    {
        var doc = GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details, SummaryGames.PartialQ4()));

        Assert.Equal(
            ["coverage", "margin-changes", "development", "periods", "extremes", "box-score", "scope"],
            doc.Sections.Select(s => s.Key));
        Assert.Equal("Latest recorded score: Harbor Hawks 61, Riverside Lions 64 at Q4 1:12 (game time 38:48 of 40:00).",
            SummaryGames.Line(doc, "coverage", "latest"));
        Assert.Equal("Riverside Lions up 3 at that moment.", SummaryGames.Line(doc, "coverage", "latest-margin"));
        Assert.Equal("Nothing is recorded after Q4 1:12. A checkpoint does not establish that the game ended, so this is not a final score.",
            SummaryGames.Line(doc, "coverage", "not-final"));
        Assert.Equal("5 checkpoints, End of Q1 to Q4 1:12.", SummaryGames.Line(doc, "coverage", "checkpoints"));
        Assert.Equal("Longest stretch with no checkpoint: 10:00 of game time, the start of the game to End of Q1.",
            SummaryGames.Line(doc, "coverage", "longest-gap"));
    }

    [Fact]
    public void PartialQ4_HighlightsTheTwoMarginChanges()
    {
        var doc = GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details, SummaryGames.PartialQ4()));

        Assert.Equal(
            [
                "Riverside Lions went from 5 ahead at End of Q2 to 5 behind at Q3 5:00 (-10).",
                "Riverside Lions went from 5 behind at Q3 5:00 to 3 ahead at Q4 1:12 (+8)."
            ],
            doc.Section("margin-changes")!.Lines.Select(l => l.Text));
    }

    [Fact]
    public void PartialQ4_ListsEveryInterval_AndLabelsThePartialPeriod()
    {
        var doc = GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details, SummaryGames.PartialQ4()));

        Assert.Equal(
            [
                "By End of Q1 (10:00 played): Harbor Hawks 14, Riverside Lions 18. Riverside Lions up 4.",
                "End of Q1 → End of Q2 (10:00): Harbor Hawks 16, Riverside Lions 17. Riverside Lions up 4 → up 5 (+1).",
                "End of Q2 → Q3 5:00 (5:00): Harbor Hawks 13, Riverside Lions 3. Riverside Lions up 5 → down 5 (-10).",
                "Q3 5:00 → End of Q3 (5:00): Harbor Hawks 7, Riverside Lions 11. Riverside Lions down 5 → down 1 (+4).",
                "End of Q3 → Q4 1:12 (8:48): Harbor Hawks 11, Riverside Lions 15. Riverside Lions down 1 → up 3 (+4)."
            ],
            doc.Section("development")!.Lines.Select(l => l.Text));

        Assert.Equal(
            [
                "Q1: Harbor Hawks 14, Riverside Lions 18.",
                "Q2: Harbor Hawks 16, Riverside Lions 17.",
                "Q3: Harbor Hawks 20, Riverside Lions 14.",
                "Q4 through 1:12 remaining: Harbor Hawks 11, Riverside Lions 15."
            ],
            doc.Section("periods")!.Lines.Where(l => l.Key.StartsWith("period-")).Select(l => l.Text));

        Assert.Equal("Largest Riverside Lions lead at a checkpoint: 5 (End of Q2).", SummaryGames.Line(doc, "extremes", "largest-lead"));
        Assert.Equal("Largest Riverside Lions deficit at a checkpoint: 5 (Q3 5:00).", SummaryGames.Line(doc, "extremes", "largest-deficit"));
    }

    [Fact]
    public void PartialQ4_BoxScore_IsTheLatestCheckpoints_WithMissingCountsKeptMissing()
    {
        var doc = GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details, SummaryGames.PartialQ4()));
        var box = doc.Section("box-score")!;

        Assert.Equal("Box score as of Q4 1:12", box.Title);
        Assert.Equal(("Harbor Hawks", "Riverside Lions"), (box.Table!.HomeHeading, box.Table.AwayHeading));
        Assert.Equal(
            [
                ("Field goals", "not recorded", "23/55 (41.8%)"),
                ("Three-pointers", "not recorded", "7/21 (33.3%)"),
                ("Free throws", "not recorded", "11/16 (68.8%)"),
                ("Offensive rebounds", "not recorded", "not recorded"),
                ("Defensive rebounds", "not recorded", "not recorded"),
                ("Assists", "not recorded", "not recorded"),
                ("Turnovers", "10", "13"),
                ("Steals", "not recorded", "not recorded"),
                ("Blocks", "not recorded", "not recorded"),
                ("Personal fouls", "17", "19")
            ],
            box.Table.Rows.Select(r => (r.Label, r.Home, r.Away)));
    }

    [Fact]
    public void Sparse_OmitsMarginChanges_AndShowsTheGap()
    {
        var doc = GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details,
            [SummaryGames.Checkpoint(1, "6:00", 6, 9), SummaryGames.Checkpoint(3, "0:00", 48, 41)]));

        Assert.Null(doc.Section("margin-changes"));
        Assert.Equal("Longest stretch with no checkpoint: 26:00 of game time, Q1 6:00 to End of Q3.", SummaryGames.Line(doc, "coverage", "longest-gap"));
        Assert.Equal("Q1 6:00 → End of Q3 (26:00): Harbor Hawks 42, Riverside Lions 32. Riverside Lions up 3 → down 7 (-10).",
            SummaryGames.Line(doc, "development", "step-1"));
        Assert.Equal("Q1 through 6:00 remaining: Harbor Hawks 6, Riverside Lions 9.", SummaryGames.Line(doc, "periods", "period-1"));
        Assert.Equal("No box-score counts were recorded at End of Q3, the latest checkpoint.", SummaryGames.Line(doc, "box-score", "none"));
        Assert.Null(doc.Section("box-score")!.Table);
    }

    [Fact]
    public void OneCheckpoint_IsEnoughForASummary()
    {
        var doc = GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details, [SummaryGames.Checkpoint(2, "3:40", 22, 25)]));

        Assert.Equal(["coverage", "development", "box-score", "scope"], doc.Sections.Select(s => s.Key));
        Assert.Equal("1 checkpoint, at Q2 3:40. How the score developed before or after it is not recorded.",
            SummaryGames.Line(doc, "coverage", "checkpoints"));
        Assert.Equal("By Q2 3:40 (16:20 played): Harbor Hawks 22, Riverside Lions 25. Riverside Lions up 3.",
            Assert.Single(doc.Section("development")!.Lines).Text);
    }

    [Fact]
    public void MissingStats_AreNeverTreatedAsZero()
    {
        var checkpoints = new[]
        {
            // An earlier checkpoint has rebounds; the latest does not - they stay missing.
            SummaryGames.Checkpoint(2, "0:00", 30, 35,
                new CheckpointTeamStats { DefensiveRebounds = 12 }, new CheckpointTeamStats { DefensiveRebounds = 14 }),
            SummaryGames.Checkpoint(3, "0:00", 50, 49,
                new CheckpointTeamStats { FieldGoalsMade = 20, ThreePointsAttempted = 12, FreeThrowsMade = 0, FreeThrowsAttempted = 0 },
                new CheckpointTeamStats { FieldGoalsMade = 21, FieldGoalsAttempted = 19 })
        };
        var rows = GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details, checkpoints))
            .Section("box-score")!.Table!.Rows.ToDictionary(r => r.Key);

        Assert.Equal(("20 made (attempts not recorded)", "21/19 (more makes than attempts - needs review)"), (rows["field-goals"].Home, rows["field-goals"].Away));
        Assert.Equal(("12 attempted (makes not recorded)", "not recorded"), (rows["three-pointers"].Home, rows["three-pointers"].Away));
        Assert.Equal("0/0 (no attempts)", rows["free-throws"].Home);
        Assert.Equal(("not recorded", "not recorded"), (rows["defensive-rebounds"].Home, rows["defensive-rebounds"].Away));
    }

    [Fact]
    public void EndOfRegulation_IsStillNotAFinalScore_AndATieImpliesNoOvertime()
    {
        var doc = GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details,
            [SummaryGames.Checkpoint(2, "0:00", 30, 35), SummaryGames.Checkpoint(4, "0:00", 66, 66)]));

        Assert.Equal("Latest recorded score: Harbor Hawks 66, Riverside Lions 66 at End of Q4 (game time 40:00 of 40:00).",
            SummaryGames.Line(doc, "coverage", "latest"));
        Assert.Equal("The teams were tied at that moment.", SummaryGames.Line(doc, "coverage", "latest-margin"));
        Assert.Equal("Nothing is recorded after End of Q4. A checkpoint does not establish that the game ended, so this is not a final score.",
            SummaryGames.Line(doc, "coverage", "not-final"));
        Assert.DoesNotContain(SummaryGames.AllText(doc), t => t.Contains("overtime", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Overtime_UsesOvertimeLabels_AndGameTime()
    {
        var doc = GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details,
            [SummaryGames.Checkpoint(4, "0:00", 70, 70), SummaryGames.Checkpoint(5, "2:00", 74, 72)]));

        Assert.Equal("Latest recorded score: Harbor Hawks 74, Riverside Lions 72 at OT1 2:00 (game time 43:00: 40:00 of regulation and 3:00 of overtime).",
            SummaryGames.Line(doc, "coverage", "latest"));
        Assert.Equal("OT1 through 2:00 remaining: Harbor Hawks 4, Riverside Lions 2.", SummaryGames.Line(doc, "periods", "period-5"));
    }

    [Fact]
    public void ADecreasedScore_WithholdsThatInterval()
    {
        var doc = GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details,
            [SummaryGames.Checkpoint(3, "5:00", 45, 40), SummaryGames.Checkpoint(3, "0:00", 44, 46)]));

        Assert.Equal("Q3 5:00 → End of Q3 (5:00): the recorded score for Harbor Hawks is lower at End of Q3 than at Q3 5:00, " +
                     "so points for this interval are withheld until the entries are corrected. As recorded, Riverside Lions down 5 → up 2.",
            SummaryGames.Line(doc, "development", "step-1"));
    }

    [Theory]
    [MemberData(nameof(Records))]
    public void NeverClaimsAResultOrACause(List<GameCheckpoint> checkpoints)
    {
        var text = string.Join("\n", SummaryGames.AllText(GameSummaryWriter.Write(GameSummaryEvidence.For(SummaryGames.Details, checkpoints))));

        foreach (var word in new[] { "won", "win", "wins", "lost", "loss", "winner", "game over", "result", "because", "run", "comeback" })
            Assert.DoesNotMatch(new Regex($@"\b{word}\b", RegexOptions.IgnoreCase), text);
        // "final" appears only to say what this is not.
        Assert.All(Regex.Matches(text, "final", RegexOptions.IgnoreCase), m => Assert.Equal("not a final score", text.Substring(m.Index - 6, 17)));
    }

    public static TheoryData<List<GameCheckpoint>> Records() => new()
    {
        SummaryGames.PartialQ4(),
        new List<GameCheckpoint> { SummaryGames.Checkpoint(1, "6:00", 6, 9), SummaryGames.Checkpoint(3, "0:00", 48, 41) },
        new List<GameCheckpoint> { SummaryGames.Checkpoint(2, "0:00", 30, 35), SummaryGames.Checkpoint(4, "0:00", 70, 66) }
    };

    [Fact]
    public void Write_IsDeterministic()
    {
        var evidence = GameSummaryEvidence.For(SummaryGames.Details, SummaryGames.PartialQ4());
        Assert.True(GameSummaryWriter.Write(evidence).SameAs(GameSummaryWriter.Write(evidence)));
    }
}

public class GameSummaryChangesTests
{
    [Fact]
    public void ACorrection_IsDescribedWithItsRevisionAndScore()
    {
        var checkpoints = SummaryGames.PartialQ4();
        var before = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);
        checkpoints[2] = checkpoints[2].Corrected(checkpoints[2].Entry with { HomeScore = 41 }, DateTime.UtcNow);
        var now = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        var line = Assert.Single(GameSummaryChanges.Between(before, now));
        Assert.Equal("Q3 5:00 corrected (revision 1 → 2): Harbor Hawks 43 → 41.", line.Text);
    }

    [Fact]
    public void ABoxScoreOnlyCorrection_SaysTheScoreAndMomentAreUnchanged()
    {
        var checkpoints = SummaryGames.PartialQ4();
        var before = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);
        checkpoints[1] = checkpoints[1].Corrected(checkpoints[1].Entry with { HomeStats = new CheckpointTeamStats { Turnovers = 7 } }, DateTime.UtcNow);
        var now = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        Assert.Equal("End of Q2 corrected (revision 1 → 2): the score and moment are unchanged; its box score or other recorded details changed.",
            Assert.Single(GameSummaryChanges.Between(before, now)).Text);
    }

    [Fact]
    public void AddedAndRemovedCheckpoints_AndRenamedTeams_AreListed()
    {
        var checkpoints = SummaryGames.PartialQ4();
        var before = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);
        var changed = checkpoints.Where((_, i) => i != 3).Append(SummaryGames.Checkpoint(4, "0:00", 66, 68)).ToList();
        var now = GameSummaryEvidence.For(SummaryGames.Details with { HomeTeamName = "Bay Hawks" }, changed);

        Assert.Equal(
            [
                "Team details changed: Harbor Hawks vs Riverside Lions (my team Riverside Lions) → Bay Hawks vs Riverside Lions (my team Riverside Lions).",
                "End of Q3 is no longer recorded.",
                "End of Q4 added: Bay Hawks 66, Riverside Lions 68."
            ],
            GameSummaryChanges.Between(before, now).Select(l => l.Text));
    }

    [Fact]
    public void Verification_IsNeverAChange()
    {
        var checkpoints = SummaryGames.PartialQ4();
        var before = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);
        var now = GameSummaryEvidence.For(SummaryGames.Details, checkpoints.Select(c => c.Verified(DateTime.UtcNow)));
        Assert.Empty(GameSummaryChanges.Between(before, now));
    }
}

public class GameSummaryVerificationTests
{
    [Fact]
    public void Verified_RequiresTheRevisionTheSummaryUsed()
    {
        var checkpoints = SummaryGames.PartialQ4();
        var used = GameSummaryEvidence.For(SummaryGames.Details, checkpoints);

        // At save: End of Q1 and End of Q2 verified, the rest not.
        Assert.Equal(
            [GameSummaryVerificationState.Verified, GameSummaryVerificationState.Verified, GameSummaryVerificationState.NotVerified,
             GameSummaryVerificationState.NotVerified, GameSummaryVerificationState.NotVerified],
            GameSummaryVerification.Current(used, checkpoints).Select(v => v.State));

        // Verifying the latest checkpoint after the save: it is the revision used, so Verified.
        var now = checkpoints.ToList();
        now[4] = now[4].Verified(DateTime.UtcNow);
        Assert.Equal(GameSummaryVerificationState.Verified, GameSummaryVerification.Current(used, now)[4].State);

        // Correcting Q3 5:00 and verifying its new revision never makes the saved text (revision 1) verified.
        now[2] = now[2].Corrected(now[2].Entry with { HomeScore = 41 }, DateTime.UtcNow).Verified(DateTime.UtcNow);
        var q3 = GameSummaryVerification.Current(used, now)[2];
        Assert.Equal((GameSummaryVerificationState.ChangedSinceSummary, 1, 2), (q3.State, q3.Revision, q3.CurrentRevision));

        // A verified revision that was corrected afterwards: the summary's revision is still current
        // only if nothing changed, so an earlier verification of an older revision is not enough.
        var old = SummaryGames.Checkpoint(1, "5:00", 9, 10).Verified(DateTime.UtcNow);
        var corrected = old.Corrected(old.Entry with { HomeScore = 8 }, DateTime.UtcNow);
        var usedCorrected = GameSummaryEvidence.For(SummaryGames.Details, [corrected]);
        Assert.Equal(GameSummaryVerificationState.NotVerified, GameSummaryVerification.Current(usedCorrected, [corrected]).Single().State);

        // A checkpoint that is gone.
        Assert.Equal(GameSummaryVerificationState.NoLongerRecorded,
            GameSummaryVerification.Current(used, now.Where((_, i) => i != 0)).First().State);
    }
}
