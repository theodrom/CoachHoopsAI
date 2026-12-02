using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameObservations;
using CoachHoopsAI.Domain.GameReview;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.StretchReviews;

namespace CoachHoopsAI.Domain.Tests.StretchReviews;

public class StretchPairTests
{
    [Fact]
    public void Of_IsTheSamePair_InEitherOrder()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        var ab = StretchPair.Of(a, b);
        var ba = StretchPair.Of(b, a);

        Assert.Equal(ab, ba);
        Assert.True(ab.FirstCheckpointId.CompareTo(ab.SecondCheckpointId) < 0);
        Assert.True(ab.Contains(a) && ab.Contains(b));
        Assert.False(ab.Contains(Guid.NewGuid()));
    }

    [Fact]
    public void Of_RejectsTheSameCheckpointTwice_AndEmptyIds()
    {
        var a = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => StretchPair.Of(a, a));
        Assert.Throws<ArgumentException>(() => StretchPair.Of(a, Guid.Empty));
        Assert.Throws<ArgumentException>(() => StretchPair.Of(Guid.Empty, a));
    }
}

public class StretchAnswersTests
{
    [Fact]
    public void ValidAnswers_HaveNoProblems()
    {
        Assert.Empty(new StretchAnswers { Choices = ["turnovers", "slow-back"], SlowBackWhen = "after-shots", Other = "", NotSure = true }.Problems());
        Assert.Empty(new StretchAnswers { Skipped = true }.Problems());
        Assert.Empty(new StretchAnswers { NotSure = true }.Problems());
        Assert.Empty(new StretchAnswers { Other = new string('x', StretchQuestions.OtherMaxLength) }.Problems());
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("Turnovers")]
    public void UnknownChoice_IsAProblem(string choice) =>
        Assert.Contains("Unknown choice.", new StretchAnswers { Choices = [choice] }.Problems());

    [Fact]
    public void DuplicateChoice_IsAProblem() =>
        Assert.Contains("A choice is listed twice.", new StretchAnswers { Choices = ["turnovers", "turnovers"] }.Problems());

    [Fact]
    public void FollowUp_NeedsItsChoice_AndAKnownId()
    {
        Assert.Contains("The follow-up answer needs its choice.", new StretchAnswers { SlowBackWhen = "both" }.Problems());
        Assert.Contains("Unknown follow-up answer.", new StretchAnswers { Choices = ["slow-back"], SlowBackWhen = "sometimes" }.Problems());
    }

    [Fact]
    public void Other_IsLimitedTo300Characters() =>
        Assert.Single(new StretchAnswers { Other = new string('x', StretchQuestions.OtherMaxLength + 1) }.Problems());

    [Fact]
    public void Skipped_CarriesNoOtherAnswer()
    {
        const string problem = "A skipped question has no other answers.";
        Assert.Contains(problem, new StretchAnswers { Skipped = true, Choices = ["turnovers"] }.Problems());
        Assert.Contains(problem, new StretchAnswers { Skipped = true, Other = "" }.Problems());
        Assert.Contains(problem, new StretchAnswers { Skipped = true, NotSure = true }.Problems());
    }

    [Fact]
    public void Normalized_OrdersChoicesByQuestion_AndTrimsOther()
    {
        var normalized = new StretchAnswers { Choices = ["good-shots", "slow-back", "turnovers"], Other = "  press  " }.Normalized();

        Assert.Equal(["slow-back", "turnovers", "good-shots"], normalized.Choices);
        Assert.Equal("press", normalized.Other);
        Assert.True(normalized.SameAs(new StretchAnswers { Choices = ["slow-back", "turnovers", "good-shots"], Other = "press" }));
        Assert.False(normalized.SameAs(normalized with { NotSure = true }));
        Assert.False(normalized.SameAs(normalized with { Other = null }));
    }
}

public class StretchEvidenceTests
{
    private static readonly GameFormat Format = new() { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 };

    private static GameSessionDetails Details(TeamSide myTeam = TeamSide.Away, string home = "Falcons") => new()
    {
        HomeTeamName = home,
        AwayTeamName = "Hawks",
        MyTeam = myTeam,
        GameDate = new DateOnly(2026, 11, 20),
        GameFormat = Format
    };

    private static readonly Guid Game = Guid.NewGuid();

    private static GameCheckpoint Checkpoint(int period, int minutes, int home, int away, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        GameSessionId = Game,
        Source = CheckpointSource.Manual,
        CreatedUtc = new DateTime(2026, 11, 20, 18, 0, 0, DateTimeKind.Utc),
        Entry = new CheckpointEntry
        {
            Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.FromMinutes(minutes) },
            HomeScore = home,
            AwayScore = away
        }
    };

    private static GameObservation Observation(string author, string text, int minute, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        GameSessionId = Game,
        OperationId = Guid.NewGuid(),
        AuthorName = author,
        Text = text,
        CreatedUtc = new DateTime(2026, 11, 20, 20, minute, 0, DateTimeKind.Utc)
    };

    private static StretchEvidence Evidence(GameCheckpoint x, GameCheckpoint y, params GameObservation[] notes) =>
        StretchEvidence.Create(Details(), GameReviewCalculator.Compare(Details(), x, y), notes);

    [Fact]
    public void Create_TakesTheComparisonValues_AcceptanceCase()
    {
        // My team = Away; Q3 6:00 Home 50 / Away 40, Q3 4:00 Home 52 / Away 52.
        var q3At6 = Checkpoint(3, 6, 50, 40);
        var q3At4 = Checkpoint(3, 4, 52, 52);

        var e = Evidence(q3At4, q3At6);

        Assert.Equal(q3At6.Id, e.From.Id);
        Assert.Equal(q3At4.Id, e.To.Id);
        Assert.Equal(120, e.ElapsedGameSeconds);
        Assert.Equal(24 * 60, e.FromElapsedGameSeconds);
        Assert.Equal(2, e.HomePoints);
        Assert.Equal(12, e.AwayPoints);
        Assert.Equal(-10, e.FromMyTeamMargin);
        Assert.Equal(0, e.ToMyTeamMargin);
        Assert.Equal(10, e.MyTeamMarginChange);
        Assert.True(e.ScoresConsistent);
        Assert.Equal(TeamSide.Away, e.Game.MyTeam);
        Assert.Equal((3, 360, 50, 40), (e.From.CurrentPeriod, e.From.ClockRemainingSeconds, e.From.HomeScore, e.From.AwayScore));
        Assert.Equal(GameCheckpoint.FirstRevision, e.From.Revision);
        Assert.Equal(CheckpointVerificationStatus.NotVerified, e.From.VerificationStatus);
    }

    [Fact]
    public void Create_WithDecreasedScore_WithholdsPointsAndMarginChange()
    {
        var e = Evidence(Checkpoint(2, 5, 30, 30), Checkpoint(2, 3, 28, 33));

        Assert.False(e.ScoresConsistent);
        Assert.Equal([TeamSide.Home], e.DecreasedScoreSides);
        Assert.Null(e.HomePoints);
        Assert.Null(e.AwayPoints);
        Assert.Null(e.MyTeamMarginChange);
    }

    [Fact]
    public void Create_KeepsObservationsOldestFirst_WithAuthorsAsWritten()
    {
        var later = Observation("Jon (assistant)", "I saw it differently.", 30);
        var earlier = Observation("Maria (head coach)", "Their press rattled us.", 10);

        var e = Evidence(Checkpoint(1, 0, 18, 20), Checkpoint(3, 0, 55, 56), later, earlier);

        Assert.Equal(["Maria (head coach)", "Jon (assistant)"], e.Observations.Select(o => o.AuthorName));
        Assert.Equal(earlier.Id, e.Observations[0].Id);
        Assert.Equal("Their press rattled us.", e.Observations[0].Text);
    }

    // The one evidence builder the service's check and the save's write guard share.
    [Fact]
    public void ForPair_IsTheComparisonOfThePairPlusTheObservations_InEitherOrder()
    {
        var x = Checkpoint(1, 0, 18, 20);
        var y = Checkpoint(3, 0, 55, 56);
        var note = Observation("Maria", "Box out!", 5);

        var expected = Evidence(x, y, note).Fingerprint();
        Assert.Equal(expected, StretchEvidence.ForPair(Details(), x, y, [note]).Fingerprint());
        Assert.Equal(expected, StretchEvidence.ForPair(Details(), y, x, [note]).Fingerprint());
    }

    [Fact]
    public void Fingerprint_IsTheSame_ForTheSameData_InEitherSelectionOrder()
    {
        var x = Checkpoint(1, 0, 18, 20);
        var y = Checkpoint(3, 0, 55, 56);
        var note = Observation("Maria", "Box out!", 5);

        var first = Evidence(x, y, note).Fingerprint();
        var second = Evidence(y, x, note).Fingerprint();

        Assert.Equal(first, second);
        Assert.Equal(64, first.Length);
        Assert.Matches("^[0-9a-f]{64}$", first);
    }

    [Fact]
    public void Fingerprint_Changes_WhenAnythingTheReviewShowsChanges()
    {
        var x = Checkpoint(1, 0, 18, 20);
        var y = Checkpoint(3, 0, 55, 56);
        var note = Observation("Maria", "Box out!", 5);
        var baseline = Evidence(x, y, note).Fingerprint();

        // A correction raises the revision (even when only the box score changed).
        var corrected = y.Corrected(y.Entry with { AwayScore = 57 }, DateTime.UtcNow);
        Assert.NotEqual(baseline, Evidence(x, corrected, note).Fingerprint());
        Assert.NotEqual(baseline, Evidence(x, y.Corrected(y.Entry, DateTime.UtcNow), note).Fingerprint());

        // A verification changes the status.
        Assert.NotEqual(baseline, Evidence(x, y.Verified(DateTime.UtcNow), note).Fingerprint());

        // A new staff observation, or none.
        Assert.NotEqual(baseline, Evidence(x, y, note, Observation("Jon", "Box out!", 6)).Fingerprint());
        Assert.NotEqual(baseline, Evidence(x, y).Fingerprint());

        // Renamed team (the draft names the teams).
        var renamed = StretchEvidence.Create(Details(home: "Eagles"), GameReviewCalculator.Compare(Details(home: "Eagles"), x, y), [note]);
        Assert.NotEqual(baseline, renamed.Fingerprint());

        // The same values again: the same fingerprint.
        Assert.Equal(baseline, Evidence(x, y, note).Fingerprint());
    }

    [Fact]
    public void Fingerprint_DoesNotRunFieldsTogether()
    {
        // "ab" + "c" must not read the same as "a" + "bc".
        var x = Checkpoint(1, 0, 18, 20);
        var y = Checkpoint(3, 0, 55, 56);
        var id = Guid.NewGuid();
        var one = Evidence(x, y, Observation("ab", "c", 5, id));
        var two = Evidence(x, y, Observation("a", "bc", 5, id));

        Assert.NotEqual(one.Fingerprint(), two.Fingerprint());
    }

    [Fact]
    public void Draft_IsSameSave_ComparesNormalizedAnswersAndFingerprint()
    {
        var evidence = Evidence(Checkpoint(1, 0, 18, 20), Checkpoint(3, 0, 55, 56));
        var draft = new StretchReviewDraft
        {
            Id = Guid.NewGuid(),
            GameSessionId = Game,
            Pair = StretchPair.Of(evidence.From.Id, evidence.To.Id),
            Version = 1,
            Answers = new StretchAnswers { Choices = ["slow-back", "turnovers"], Other = "press" },
            Evidence = evidence,
            EvidenceFingerprint = evidence.Fingerprint(),
            CreatedUtc = DateTime.UtcNow,
            SavedUtc = DateTime.UtcNow,
            LastOperationId = Guid.NewGuid()
        };

        Assert.True(draft.IsSameSave(new StretchAnswers { Choices = ["turnovers", "slow-back"], Other = " press " }, draft.EvidenceFingerprint));
        Assert.False(draft.IsSameSave(new StretchAnswers { Choices = ["turnovers"], Other = "press" }, draft.EvidenceFingerprint));
        Assert.False(draft.IsSameSave(draft.Answers, new string('0', 64)));
    }
}
