using CoachHoopsAI.Domain.Compatibility;
using CoachHoopsAI.Domain.Entities;
using CoachHoopsAI.Domain.Metrics;
using CoachHoopsAI.Domain.Rules;
using ProblemTag = CoachHoopsAI.Domain.Enums.ProblemTag;

namespace CoachHoopsAI.Domain.Tests.Rules;

// Locks down today's StatRulesEngine behavior (13 threshold-based rules against a
// RulesProfile) so it can be safely evolved in a later milestone. TeamStats now
// stores only raw made/attempted counts (Milestone 1); every percentage-driven
// scenario below is built from an exact made/attempted ratio rather than a stored
// percentage, per the engine's LegacyPercentageBridge (FGM/FGA, 3PM/3PA) for the
// legacy rules, or CalculatedMetricsCalculator (M2A) for LowEffectiveFieldGoalPercentage.
public class StatRulesEngineTests
{
    private readonly StatRulesEngine _engine = new();
    private readonly RulesProfile _profile = new(); // default thresholds

    // FG 30/60 = 0.50, 3P 7/20 = 0.35 - matches the pre-Milestone-1 "healthy" baseline.
    private static TeamStats Healthy() => new()
    {
        Points = 80,
        FieldGoalsMade = 30,
        FieldGoalsAttempted = 60,
        ThreePointsMade = 7,
        ThreePointsAttempted = 20,
        FreeThrowsMade = 12,
        FreeThrowsAttempted = 16,
        OffensiveRebounds = 10,
        DefensiveRebounds = 30,
        Assists = 18,
        Turnovers = 12,
        Steals = 6,
        Blocks = 3,
        PersonalFouls = 15
    };

    // FG 27/60 = 0.45, 3P 6/20 = 0.30.
    private static TeamStats HealthyOpponent() => new()
    {
        Points = 78,
        FieldGoalsMade = 27,
        FieldGoalsAttempted = 60,
        ThreePointsMade = 6,
        ThreePointsAttempted = 20,
        FreeThrowsMade = 12,
        FreeThrowsAttempted = 15,
        OffensiveRebounds = 8,
        DefensiveRebounds = 28,
        Assists = 16,
        Turnovers = 14,
        Steals = 5,
        Blocks = 2,
        PersonalFouls = 16
    };

    [Fact]
    public void Evaluate_HealthyStatsForBothTeams_ReturnsNoTags()
    {
        var tags = _engine.Evaluate(Healthy(), HealthyOpponent(), _profile);

        Assert.Empty(tags);
    }

    [Theory]
    [InlineData(4, false)] // team.Turnovers - opponent.Turnovers == TurnoverDiffToFlag - 1
    [InlineData(5, true)]  // == TurnoverDiffToFlag (>=, boundary)
    [InlineData(6, true)]  // > TurnoverDiffToFlag
    public void Evaluate_TurnoverDiff_Boundary(int diff, bool expectTag)
    {
        // opponent.Turnovers held at 0 (rather than HealthyOpponent's default 14)
        // so team.Turnovers stays well below TurnoverHighCountToFlag (20) at every
        // diff tested here - isolates the differential boundary from the
        // absolute-count condition added below.
        var opponent = HealthyOpponent() with { Turnovers = 0 };
        var team = Healthy() with { Turnovers = diff };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.TurnoverProblem));
    }

    // Milestone 3: TurnoverProblem's differential trigger (TurnoverDiffToFlag,
    // tested above) was found directionally sound and is unchanged. It was found
    // under-inclusive, though, for the same reason as FoulsProblem: it can hide a
    // real turnover problem when both teams turn it over heavily, since only the
    // GAP between the two counts is read, never the absolute total.
    // TurnoverHighCountToFlag (a plain turnover count, not TurnoverRate) was added
    // as a second, independent condition to close that gap - a strict expansion,
    // not a replacement. Default profile (Amateur-tier): TurnoverDiffToFlag = 5,
    // TurnoverHighCountToFlag = 20.

    [Theory]
    [InlineData(19, false)] // team.Turnovers just below TurnoverHighCountToFlag (20)
    [InlineData(20, true)]  // at the threshold (boundary)
    [InlineData(21, true)]  // above the threshold
    public void Evaluate_TurnoverHighCount_Boundary(int teamTurnovers, bool expectTag)
    {
        // opponent.Turnovers held close to the team's count (17) throughout, so
        // the differential never reaches TurnoverDiffToFlag (5) at any point
        // tested - isolates the absolute-count boundary from the differential
        // condition.
        var opponent = HealthyOpponent() with { Turnovers = 17 };
        var team = Healthy() with { Turnovers = teamTurnovers };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.TurnoverProblem));
    }

    [Fact]
    public void Evaluate_HighTeamAndOpponentTurnoversWithSmallDifferential_TriggersTurnoverProblemViaAbsoluteCount()
    {
        // The exact kind of case the old, differential-only trigger missed: team
        // 22 turnovers, opponent 19 turnovers - diff = 3, below TurnoverDiffToFlag
        // (5), so the original rule would never have fired here despite a
        // genuinely high team turnover total. TurnoverHighCountToFlag (20) catches
        // it independently.
        var opponent = HealthyOpponent() with { Turnovers = 19 };
        var team = Healthy() with { Turnovers = 22 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.TurnoverProblem, tags);
    }

    [Fact]
    public void Evaluate_LargeTurnoverDifferentialWithLowAbsoluteTotal_RetainedFiveZeroBoundary_IsNotSampleProtection()
    {
        // Documents a deliberately RETAINED limitation, not a fix: the differential
        // branch can never fire below team.Turnovers == TurnoverDiffToFlag (5 at
        // Amateur level), since diff = team - opponent <= team whenever
        // opponent.Turnovers >= 0. That means a 5-0 turnover read still triggers
        // TurnoverProblem today, exactly as it did before this review - unchanged
        // by the TurnoverHighCountToFlag addition above.
        //
        // This boundary must NOT be read as a minimum-sample gate the way
        // AttemptsMin/PossessionsMin/OpportunitiesMin are elsewhere in this file.
        // Those gates exist because a PERCENTAGE from a tiny denominator is
        // mathematically distorted (1-for-1 reads as a "perfect" 100%, a number
        // with no real meaning at that sample size) - the gate corrects a
        // distortion. A plain COUNT has no equivalent distortion: 5 turnovers is
        // exactly 5 turnovers, whether logged two minutes into a live game or
        // across a full 40-minute final box score. What this trigger genuinely
        // cannot do is tell those two cases apart, because
        // StatRulesEngine.Evaluate has no GameFormat/GameTiming access at all - an
        // early 5-0 read and a final 5-0 read are indistinguishable to it. The
        // differential is retained here for backward compatibility and because it
        // still detects a real relative imbalance, not because this boundary was
        // judged safe from a live, early-game standpoint - that question
        // (early-live-game confidence) is an open, unresolved concern this review
        // explicitly does not close (see Docs/03-domain-and-rules.md and
        // CLAUDE.md).
        var opponent = HealthyOpponent() with { Turnovers = 0 };

        var belowBoundary = Healthy() with { Turnovers = 4 };
        Assert.DoesNotContain(ProblemTag.TurnoverProblem, _engine.Evaluate(belowBoundary, opponent, _profile));

        var atBoundary = Healthy() with { Turnovers = 5 }; // the retained 5-0 case
        Assert.Contains(ProblemTag.TurnoverProblem, _engine.Evaluate(atBoundary, opponent, _profile));
    }

    [Fact]
    public void Evaluate_TurnoverProblem_ZeroTurnoversBothSides_DoesNotTrigger()
    {
        // Zero turnovers for both teams - representative of the very start of a
        // live analysis. Neither condition can be satisfied from an empty sample.
        var team = Healthy() with { Turnovers = 0 };
        var opponent = HealthyOpponent() with { Turnovers = 0 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.TurnoverProblem, tags);
    }

    [Fact]
    public void Evaluate_TurnoverProblem_ReadsThresholdsFromProfile_NotHardcoded()
    {
        // Identical turnovers (team 18, opponent 17 - diff 1, well below any
        // tested TurnoverDiffToFlag) judged against two profiles that differ only
        // in TurnoverHighCountToFlag - proves the new absolute-count threshold is
        // profile-driven per level, not a hardcoded constant.
        var team = Healthy() with { Turnovers = 18 };
        var opponent = HealthyOpponent() with { Turnovers = 17 };

        var lenientProfile = new RulesProfile { TurnoverDiffToFlag = 5, TurnoverHighCountToFlag = 22 };
        var strictProfile = new RulesProfile { TurnoverDiffToFlag = 5, TurnoverHighCountToFlag = 18 };

        var lenientTags = _engine.Evaluate(team, opponent, lenientProfile);
        var strictTags = _engine.Evaluate(team, opponent, strictProfile);

        Assert.DoesNotContain(ProblemTag.TurnoverProblem, lenientTags);
        Assert.Contains(ProblemTag.TurnoverProblem, strictTags);
    }

    [Fact]
    public void Evaluate_TurnoverProblem_IndependentOfScoreMargin()
    {
        // Turnovers fire while comfortably winning, and stay silent while losing
        // heavily with ordinary turnovers - proves neither condition reads score
        // at all, in either direction.
        var winningTeam = Healthy() with { Points = 100, Turnovers = 22 };
        var losingOpponentButFewTurnovers = HealthyOpponent() with { Points = 60, Turnovers = 19 };
        Assert.Contains(ProblemTag.TurnoverProblem, _engine.Evaluate(winningTeam, losingOpponentButFewTurnovers, _profile));

        var losingTeam = Healthy() with { Points = 50 };
        var winningOpponent = HealthyOpponent() with { Points = 100 };
        Assert.DoesNotContain(ProblemTag.TurnoverProblem, _engine.Evaluate(losingTeam, winningOpponent, _profile));
    }

    [Fact]
    public void Evaluate_TurnoverProblem_CoOccursWithUnrelatedFinding_WithoutDuplication()
    {
        // TurnoverProblem fires (via the new absolute-count branch) alongside a
        // separately-triggered FoulsProblem.
        var opponent = HealthyOpponent() with { Turnovers = 19 };
        var team = Healthy() with { Turnovers = 22, PersonalFouls = 20, ThreePointsAttempted = 0, ThreePointsMade = 0 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.TurnoverProblem, tags);
        Assert.Contains(ProblemTag.FoulsProblem, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    [Fact]
    public void Evaluate_TurnoverProblem_DoesNotRequireTurnoverRate()
    {
        // Coach-facing product decision: this rule stays on plain turnover counts.
        // TurnoverRate (M2B) can be null (denominator zero) or even meaningfully
        // computable and still have no bearing on whether TurnoverProblem fires -
        // proven here with a team whose EstimatedPossessions is exactly 0 (so
        // TurnoverRate is null: EstimatedPossessions = FGA - OREB + TO + 0.44*FTA
        // = 5 - 25 + 20 + 0 = 0) while the count-based trigger still fires cleanly.
        var team = Healthy() with
        {
            FieldGoalsMade = 0,
            FieldGoalsAttempted = 5,
            ThreePointsAttempted = 0,
            ThreePointsMade = 0,
            OffensiveRebounds = 25,
            FreeThrowsAttempted = 0,
            Turnovers = 20
        };
        var opponent = HealthyOpponent() with { Turnovers = 17 };

        var metrics = GameCalculatedMetricsCalculator.Calculate(team, opponent).Team;
        Assert.Equal(0.0, metrics.EstimatedPossessions, precision: 10);
        Assert.Null(metrics.TurnoverRate);

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.TurnoverProblem, tags);
    }

    [Fact]
    public void ProblemTag_OffenseSectionOrdinal_TurnoverProblemUnchangedByRefinement()
    {
        // Locks TurnoverProblem's persistence-sensitive ordinal - refining a
        // trigger in place must never shift it or any neighboring tag's ordinal.
        Assert.Equal(1, (int)ProblemTag.TurnoverProblem);
        Assert.Equal(2, (int)ProblemTag.OffensiveEfficiencyProblem);
    }

    [Fact]
    public void Evaluate_BadThreePointShootingWithVolume_TriggersOurShootingInefficiency()
    {
        // 3P 4/16 = 0.25 (<= OurBadThreePct 0.30), attempts 16 >= OurBadThreeAttemptsMin (15).
        var team = Healthy() with { ThreePointsMade = 4, ThreePointsAttempted = 16 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.OurShootingInefficiency, tags);
    }

    // Milestone 3: OurShootingInefficiency's trigger was reviewed and found sound
    // despite its broad name - it reads three-point percentage only
    // (ThreePointsMade/ThreePointsAttempted), never overall FG%/eFG%, gated on a
    // real 3PA minimum sample. Preserved as-is (same tag, same ordinal, same
    // thresholds); only its calculation source (migrated off LegacyPercentageBridge
    // onto teamMetrics.ThreePointPercentage, M2A - an identical formula, no
    // behavior change, no RulesetVersion bump) and its coach-facing wording (Admin
    // label + LLM prompt value, now "Low Three Point Percentage"/"Low three-point
    // percentage" instead of the overclaiming "Our Shooting Inefficiency") changed.
    // Default profile (Amateur-tier): OurBadThreePct = 0.30, OurBadThreeAttemptsMin = 15.

    [Theory]
    [InlineData(7, false)] // 3P 7/20 = 0.35, above OurBadThreePct (0.30)
    [InlineData(6, true)]  // 3P 6/20 = 0.30, at threshold (<=, boundary)
    [InlineData(5, true)]  // 3P 5/20 = 0.25, below threshold
    public void Evaluate_OurShootingInefficiency_PercentageBoundary(int made, bool expectTag)
    {
        var team = Healthy() with { ThreePointsMade = made, ThreePointsAttempted = 20 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.OurShootingInefficiency));
    }

    [Theory]
    [InlineData(14, false)] // attempts just below OurBadThreeAttemptsMin (15)
    [InlineData(15, true)]  // at the minimum (boundary)
    [InlineData(20, true)]  // above the minimum
    public void Evaluate_OurShootingInefficiency_MinimumAttemptsBoundary(int attempts, bool expectTag)
    {
        // made held at 20% of attempts throughout (comfortably below the 0.30
        // percentage threshold), so only the sample size varies - proves the
        // minimum-attempts gate, not the percentage, is what suppresses the tag
        // below the cutoff.
        var made = (int)(attempts * 0.2);
        var team = Healthy() with { ThreePointsMade = made, ThreePointsAttempted = attempts };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.OurShootingInefficiency));
    }

    [Fact]
    public void Evaluate_OurShootingInefficiency_ZeroAttempts_DoesNotTrigger()
    {
        // ThreePointsAttempted == 0 drives ThreePointPercentage to 0.0 (M2A's
        // zero-denominator convention - never null for this field), which alone is
        // below the threshold; the minimum-attempts gate excludes it independently
        // either way, so a team that hasn't attempted a three yet can never read as
        // shooting them badly.
        var team = Healthy() with { ThreePointsMade = 0, ThreePointsAttempted = 0 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.OurShootingInefficiency, tags);
    }

    [Fact]
    public void Evaluate_OurShootingInefficiency_ReadsTeamStats_NotOpponentStats()
    {
        // The opponent's three-point shooting has no bearing on this finding: an
        // ice-cold opponent (0.20) does not trigger it while our team shoots well,
        // and a red-hot opponent (0.60) does not suppress it while our team shoots
        // badly.
        var goodTeam = Healthy() with { ThreePointsMade = 8, ThreePointsAttempted = 20 }; // 0.40
        var coldOpponent = HealthyOpponent() with { ThreePointsMade = 4, ThreePointsAttempted = 20 }; // 0.20
        Assert.DoesNotContain(ProblemTag.OurShootingInefficiency, _engine.Evaluate(goodTeam, coldOpponent, _profile));

        var badTeam = Healthy() with { ThreePointsMade = 5, ThreePointsAttempted = 20 }; // 0.25
        var hotOpponent = HealthyOpponent() with { ThreePointsMade = 12, ThreePointsAttempted = 20 }; // 0.60
        Assert.Contains(ProblemTag.OurShootingInefficiency, _engine.Evaluate(badTeam, hotOpponent, _profile));
    }

    [Fact]
    public void Evaluate_OurShootingInefficiency_ReadsThresholdsFromProfile_NotHardcoded()
    {
        // Identical shooting (3P 5/20 = 0.25) judged against two profiles that
        // differ only in OurBadThreePct - proves the threshold is profile-driven
        // per level, not a hardcoded constant.
        var team = Healthy() with { ThreePointsMade = 5, ThreePointsAttempted = 20 };
        var opponent = HealthyOpponent();

        var lenientProfile = new RulesProfile { OurBadThreePct = 0.20, OurBadThreeAttemptsMin = 10 };
        var strictProfile = new RulesProfile { OurBadThreePct = 0.30, OurBadThreeAttemptsMin = 10 };

        var lenientTags = _engine.Evaluate(team, opponent, lenientProfile);
        var strictTags = _engine.Evaluate(team, opponent, strictProfile);

        Assert.DoesNotContain(ProblemTag.OurShootingInefficiency, lenientTags);
        Assert.Contains(ProblemTag.OurShootingInefficiency, strictTags);
    }

    [Fact]
    public void Evaluate_OurShootingInefficiency_IndependentOfLowEffectiveFieldGoalPercentage_LowThreePointPctAlone()
    {
        // Bad three-point shooting (4/16 = 0.25) but strong two-point shooting
        // keeps overall eFG% well above the 0.47 threshold: eFG% = (32 + 0.5*4) /
        // 60 = 0.567. Proves OurShootingInefficiency can fire without
        // LowEffectiveFieldGoalPercentage - the two rules read genuinely different
        // metrics (3P% alone vs. eFG% across the whole shot profile).
        var team = Healthy() with { FieldGoalsMade = 32, FieldGoalsAttempted = 60, ThreePointsMade = 4, ThreePointsAttempted = 16 };
        var opponent = HealthyOpponent();

        var metrics = CalculatedMetricsCalculator.Calculate(team);
        Assert.Equal(0.25, metrics.ThreePointPercentage, precision: 10);
        Assert.True(metrics.EffectiveFieldGoalPercentage > _profile.OurLowEffectiveFieldGoalPct);

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.OurShootingInefficiency, tags);
        Assert.DoesNotContain(ProblemTag.LowEffectiveFieldGoalPercentage, tags);
    }

    [Fact]
    public void Evaluate_OurShootingInefficiency_IndependentOfLowEffectiveFieldGoalPercentage_LowEfgAloneWithInsufficientThreePointVolume()
    {
        // Poor overall shooting (eFG% = (20 + 0.5*1) / 50 = 0.41, <= the 0.47
        // threshold) but only 5 three-point attempts - well under
        // OurBadThreeAttemptsMin (15) - so OurShootingInefficiency's gate blocks it
        // regardless of the 3P% (1/5 = 0.20, which would otherwise qualify).
        // Proves LowEffectiveFieldGoalPercentage can fire without
        // OurShootingInefficiency.
        var team = Healthy() with { FieldGoalsMade = 20, FieldGoalsAttempted = 50, ThreePointsMade = 1, ThreePointsAttempted = 5 };
        var opponent = HealthyOpponent();

        var metrics = CalculatedMetricsCalculator.Calculate(team);
        Assert.Equal(0.41, metrics.EffectiveFieldGoalPercentage, precision: 10);

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.LowEffectiveFieldGoalPercentage, tags);
        Assert.DoesNotContain(ProblemTag.OurShootingInefficiency, tags);
    }

    [Fact]
    public void Evaluate_OurShootingInefficiency_IndependentOfTooManyThreePointAttempts_LowThreePointShareAlone()
    {
        // 3P 4/16 = 0.25 (<= OurBadThreePct 0.30, attempts 16 >= OurBadThreeAttemptsMin
        // 15) - but the three-point attempt rate (16/60 = 0.267) is well below
        // TooManyThreeAttemptRateMin (0.40), so TooManyThreePointAttempts' volume
        // gate never engages regardless of the accuracy. Proves the two rules are
        // independent: bad accuracy alone, without a high share of the shot diet,
        // trips only this one.
        var team = Healthy() with { FieldGoalsMade = 24, FieldGoalsAttempted = 60, ThreePointsMade = 4, ThreePointsAttempted = 16 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.OurShootingInefficiency, tags);
        Assert.DoesNotContain(ProblemTag.TooManyThreePointAttempts, tags);
    }

    [Fact]
    public void Evaluate_OurShootingInefficiency_IndependentOfTooManyThreePointAttempts_HighShareAloneTriggersOnlyThatRule()
    {
        // 3P 16/50 = 0.32 sits in the band between OurBadThreePct (0.30, exclusive)
        // and TooManyThreePctMax (0.33, inclusive) at Amateur level - too accurate
        // to count as "bad" for this rule, but still below TooManyThreePointAttempts'
        // looser accuracy bar. Combined with a high attempt rate (50/100 = 0.50 >=
        // TooManyThreeAttemptRateMin 0.40, attempts 100 >= 20), only
        // TooManyThreePointAttempts fires.
        var team = Healthy() with { FieldGoalsMade = 40, FieldGoalsAttempted = 100, ThreePointsMade = 16, ThreePointsAttempted = 50 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.TooManyThreePointAttempts, tags);
        Assert.DoesNotContain(ProblemTag.OurShootingInefficiency, tags);
    }

    [Fact]
    public void Evaluate_OurShootingInefficiency_CoOccursWithUnrelatedFinding_WithoutDuplication()
    {
        // OurShootingInefficiency fires alongside a separately-triggered
        // TurnoverProblem, with no duplicate tags in the result.
        var opponent = HealthyOpponent();
        var team = Healthy() with
        {
            ThreePointsMade = 4,
            ThreePointsAttempted = 16,
            Turnovers = opponent.Turnovers + 5
        };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.OurShootingInefficiency, tags);
        Assert.Contains(ProblemTag.TurnoverProblem, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    // Milestone 3: LowEffectiveFieldGoalPercentage reads TeamCalculatedMetrics'
    // EffectiveFieldGoalPercentage (M2A) directly, not LegacyPercentageBridge.
    // Default profile (Amateur-tier): OurLowEffectiveFieldGoalPct = 0.47,
    // OurLowEffectiveFieldGoalPctAttemptsMin = 20.

    [Theory]
    [InlineData(48, false)] // eFG% 48/100 = 0.48, just above the 0.47 threshold
    [InlineData(47, true)]  // eFG% 47/100 = 0.47, at threshold (<=, boundary)
    [InlineData(44, true)]  // eFG% 44/100 = 0.44, below threshold
    public void Evaluate_EffectiveFieldGoalPct_Boundary(int fieldGoalsMade, bool expectTag)
    {
        // 3PM = 0 keeps eFG% numerically equal to FG% here, isolating the threshold
        // boundary from the three-point weighting (covered separately below).
        var team = Healthy() with
        {
            FieldGoalsMade = fieldGoalsMade,
            FieldGoalsAttempted = 100,
            ThreePointsMade = 0,
            ThreePointsAttempted = 0
        };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.LowEffectiveFieldGoalPercentage));
    }

    [Theory]
    [InlineData(19, false)] // FieldGoalsAttempted just below OurLowEffectiveFieldGoalPctAttemptsMin (20)
    [InlineData(20, true)]  // at the minimum (boundary)
    [InlineData(25, true)]  // above the minimum
    public void Evaluate_EffectiveFieldGoalPct_InsufficientAttempts_DoesNotTrigger(int fieldGoalsAttempted, bool expectTag)
    {
        // eFG% stays clearly below the 0.47 threshold at every attempt count below
        // (~0.37-0.40) - only the sample size changes, proving the minimum-attempts
        // gate (not the percentage itself) is what suppresses the tag below the cutoff.
        var fieldGoalsMade = (int)(fieldGoalsAttempted * 0.4);
        var team = Healthy() with
        {
            FieldGoalsMade = fieldGoalsMade,
            FieldGoalsAttempted = fieldGoalsAttempted,
            ThreePointsMade = 0,
            ThreePointsAttempted = 0
        };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.LowEffectiveFieldGoalPercentage));
    }

    [Fact]
    public void Evaluate_EffectiveFieldGoalPct_CreditsThreePointers_SoRawFieldGoalPctAloneWouldMisjudgeIt()
    {
        // FG 40/100 = 0.40 (would itself be well below 0.47 if judged on raw FG%),
        // but half those makes are threes: eFG% = (40 + 0.5*20) / 100 = 0.50, above
        // the threshold. The rule must read eFG%, not raw FG%, to avoid flagging an
        // efficient three-point shooting team as inefficient.
        var team = Healthy() with
        {
            FieldGoalsMade = 40,
            FieldGoalsAttempted = 100,
            ThreePointsMade = 20,
            ThreePointsAttempted = 45
        };
        var opponent = HealthyOpponent();

        var metrics = CalculatedMetricsCalculator.Calculate(team);
        Assert.Equal(0.40, metrics.FieldGoalPercentage, precision: 10);
        Assert.Equal(0.50, metrics.EffectiveFieldGoalPercentage, precision: 10);

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.LowEffectiveFieldGoalPercentage, tags);
    }

    [Fact]
    public void Evaluate_EffectiveFieldGoalPct_ReadsThresholdsFromProfile_NotHardcoded()
    {
        // Identical team shooting (eFG% = 18/40 = 0.45) judged against two
        // different level-style profiles: lenient (EasyBasket_Default-like) vs.
        // strict (Pro_Default-like). Proves the rule is profile-driven per level,
        // not a hardcoded constant (unlike PerimeterDefenseProblem elsewhere in
        // this engine).
        var team = Healthy() with
        {
            FieldGoalsMade = 18,
            FieldGoalsAttempted = 40,
            ThreePointsMade = 0,
            ThreePointsAttempted = 0
        };
        var opponent = HealthyOpponent();

        var lenientProfile = new RulesProfile { OurLowEffectiveFieldGoalPct = 0.42, OurLowEffectiveFieldGoalPctAttemptsMin = 10 };
        var strictProfile = new RulesProfile { OurLowEffectiveFieldGoalPct = 0.48, OurLowEffectiveFieldGoalPctAttemptsMin = 25 };

        var lenientTags = _engine.Evaluate(team, opponent, lenientProfile);
        var strictTags = _engine.Evaluate(team, opponent, strictProfile);

        Assert.DoesNotContain(ProblemTag.LowEffectiveFieldGoalPercentage, lenientTags);
        Assert.Contains(ProblemTag.LowEffectiveFieldGoalPercentage, strictTags);
    }

    [Fact]
    public void Evaluate_EffectiveFieldGoalPct_CoOccursWithUnrelatedTags_WithoutDuplicationOrInterference()
    {
        // Low eFG% (well under 20 attempts minimum, so it fires) alongside a
        // separately-triggered TurnoverProblem; FoulsProblem stays absent since
        // nothing here drives a foul differential. Confirms the new rule composes
        // cleanly with pre-existing, unrelated findings.
        var opponent = HealthyOpponent();
        var team = Healthy() with
        {
            FieldGoalsMade = 16,
            FieldGoalsAttempted = 40,
            ThreePointsMade = 0,
            ThreePointsAttempted = 0,
            Turnovers = opponent.Turnovers + 5
        };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.LowEffectiveFieldGoalPercentage, tags);
        Assert.Contains(ProblemTag.TurnoverProblem, tags);
        Assert.DoesNotContain(ProblemTag.FoulsProblem, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    [Fact]
    public void Evaluate_TooManyLowPercentageThreeAttempts_TriggersTooManyThreePointAttempts()
    {
        // FGA unchanged at Healthy()'s 60: rate = 40/60 = 0.667 (>= TooManyThreeAttemptRateMin
        // 0.40), pct = 12/40 = 0.30 (<= TooManyThreePctMax 0.33), FGA 60 >= TooManyThreeAttemptRateAttemptsMin (20).
        var team = Healthy() with { ThreePointsMade = 12, ThreePointsAttempted = 40 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.TooManyThreePointAttempts, tags);
    }

    // Milestone 3: TooManyThreePointAttempts' volume gate is now a rate
    // (ThreePointAttemptRate = 3PA/FGA, M2A) instead of an absolute 3PA count - the
    // same raw count meant something different depending on total shot volume.
    // TooManyThreePctMax (the "shooting badly" gate) is unchanged and still
    // required, so a team taking a lot of threes AND making them is never flagged.
    // Default profile (Amateur-tier): TooManyThreeAttemptRateMin = 0.40,
    // TooManyThreeAttemptRateAttemptsMin = 20, TooManyThreePctMax = 0.33 (unchanged).

    [Theory]
    [InlineData(39, false)] // rate = 39/100 = 0.39, just below the 0.40 threshold
    [InlineData(40, true)]  // rate = 40/100 = 0.40, at threshold (>=, boundary)
    [InlineData(50, true)]  // rate = 50/100 = 0.50, above threshold
    public void Evaluate_ThreePointAttemptRate_Boundary(int threePointsAttempted, bool expectTag)
    {
        // 3PM tracks 30% of 3PA throughout, keeping pct = 0.30 (<= 0.33) constant so
        // only the rate varies across cases.
        var team = Healthy() with
        {
            FieldGoalsAttempted = 100,
            ThreePointsMade = (int)(threePointsAttempted * 0.3),
            ThreePointsAttempted = threePointsAttempted
        };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.TooManyThreePointAttempts));
    }

    [Theory]
    [InlineData(19, false)] // FieldGoalsAttempted just below TooManyThreeAttemptRateAttemptsMin (20)
    [InlineData(20, true)]  // at the minimum (boundary)
    [InlineData(25, true)]  // above the minimum
    public void Evaluate_ThreePointAttemptRate_InsufficientAttempts_DoesNotTrigger(int fieldGoalsAttempted, bool expectTag)
    {
        // 3PA is always 60% of FGA (rate = 0.60, comfortably above the 0.40
        // threshold) and 3PM is always 30% of 3PA (pct = 0.30, comfortably below
        // 0.33) at every case - only the sample size changes, proving the
        // minimum-attempts gate (not the rate or the percentage) is what suppresses
        // the tag below the cutoff. A few early shots in a live game can't trigger
        // this purely from a trivial sample.
        var threePointsAttempted = (int)(fieldGoalsAttempted * 0.6);
        var team = Healthy() with
        {
            FieldGoalsAttempted = fieldGoalsAttempted,
            ThreePointsMade = (int)(threePointsAttempted * 0.3),
            ThreePointsAttempted = threePointsAttempted
        };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.TooManyThreePointAttempts));
    }

    [Fact]
    public void Evaluate_ThreePointAttemptRate_IdenticalAttemptsDifferentTotalShotVolume_ProducesDifferentResult()
    {
        // Identical 3PA (30) and identical 3PM (9, pct = 0.30 <= 0.33 both times) -
        // only total FieldGoalsAttempted differs. This is exactly what the absolute-
        // count-based old trigger could not distinguish: 30 threes out of 60 total
        // shots (half the offense) is a very different signal from 30 out of 100
        // (less than a third), even though the raw 3PA count is the same.
        var smallShotDietTeam = Healthy() with { FieldGoalsAttempted = 60, ThreePointsMade = 9, ThreePointsAttempted = 30 };
        var largeShotDietTeam = Healthy() with { FieldGoalsAttempted = 100, ThreePointsMade = 9, ThreePointsAttempted = 30 };
        var opponent = HealthyOpponent();

        var smallDietMetrics = CalculatedMetricsCalculator.Calculate(smallShotDietTeam);
        var largeDietMetrics = CalculatedMetricsCalculator.Calculate(largeShotDietTeam);
        Assert.Equal(0.50, smallDietMetrics.ThreePointAttemptRate, precision: 10);
        Assert.Equal(0.30, largeDietMetrics.ThreePointAttemptRate, precision: 10);

        var smallDietTags = _engine.Evaluate(smallShotDietTeam, opponent, _profile);
        var largeDietTags = _engine.Evaluate(largeShotDietTeam, opponent, _profile);

        Assert.Contains(ProblemTag.TooManyThreePointAttempts, smallDietTags);
        Assert.DoesNotContain(ProblemTag.TooManyThreePointAttempts, largeDietTags);
    }

    [Fact]
    public void Evaluate_ThreePointAttemptRate_HighVolumeButGoodShooting_DoesNotTrigger()
    {
        // High rate (30/60 = 0.50, above the 0.40 threshold) but good shooting
        // (15/30 = 0.50, well above the 0.33 "bad shooting" cutoff) - proves the
        // label is never applied purely for volume. A team shooting well from three
        // is not an unsupported "too many" judgment, because the shooting-badly
        // gate still has to hold too.
        var team = Healthy() with { FieldGoalsAttempted = 60, ThreePointsMade = 15, ThreePointsAttempted = 30 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.TooManyThreePointAttempts, tags);
    }

    [Fact]
    public void Evaluate_ThreePointAttemptRate_ReadsThresholdsFromProfile_NotHardcoded()
    {
        // Identical team shooting (rate = 20/50 = 0.40, pct = 6/20 = 0.30) judged
        // against two profiles that differ only in TooManyThreeAttemptRateMin -
        // proves the volume threshold is profile-driven per level, not a hardcoded
        // constant.
        var team = Healthy() with { FieldGoalsAttempted = 50, ThreePointsMade = 6, ThreePointsAttempted = 20 };
        var opponent = HealthyOpponent();

        var lenientProfile = new RulesProfile { TooManyThreeAttemptRateMin = 0.45, TooManyThreeAttemptRateAttemptsMin = 10 };
        var strictProfile = new RulesProfile { TooManyThreeAttemptRateMin = 0.35, TooManyThreeAttemptRateAttemptsMin = 10 };

        var lenientTags = _engine.Evaluate(team, opponent, lenientProfile);
        var strictTags = _engine.Evaluate(team, opponent, strictProfile);

        Assert.DoesNotContain(ProblemTag.TooManyThreePointAttempts, lenientTags);
        Assert.Contains(ProblemTag.TooManyThreePointAttempts, strictTags);
    }

    // Milestone 3: OffensiveEfficiencyProblem's old trigger (raw FG% <= threshold,
    // gated on losing by a score margin) is replaced - being behind was never
    // necessary for an offense to be inefficient, and raw FG% ignores turnovers and
    // free throws entirely. It now reads OffensiveRating (points per 100 estimated
    // possessions, M2B) directly. Unlike LackOfPaintPressure, this reuses the same
    // ProblemTag rather than retiring it: the old trigger was a narrow, score-gated
    // proxy for the same underlying concept OffensiveRating measures directly, not
    // something conceptually unrelated. Default profile (Amateur-tier):
    // OurLowOffensiveRating = 95.0, OurLowOffensiveRatingPossessionsMin = 20.0.

    [Theory]
    [InlineData(96, false)] // OffensiveRating = 100*96/100 = 96, just above the 95 threshold
    [InlineData(95, true)]  // = 95, at threshold (<=, boundary)
    [InlineData(90, true)]  // = 90, below threshold
    public void Evaluate_OffensiveRating_Boundary(int points, bool expectTag)
    {
        // FGA=100, OREB=TO=FTA=0 -> EstimatedPossessions = 100 - 0 + 0 + 0.44*0 = 100
        // exactly, so OffensiveRating = 100 * Points / 100 = Points - a clean 1:1
        // mapping that isolates the threshold boundary.
        var team = Healthy() with
        {
            Points = points,
            FieldGoalsAttempted = 100,
            OffensiveRebounds = 0,
            Turnovers = 0,
            FreeThrowsMade = 0,
            FreeThrowsAttempted = 0
        };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.OffensiveEfficiencyProblem));
    }

    [Theory]
    [InlineData(19, false)] // EstimatedPossessions just below OurLowOffensiveRatingPossessionsMin (20)
    [InlineData(20, true)]  // at the minimum (boundary)
    [InlineData(25, true)]  // above the minimum
    public void Evaluate_OffensiveRating_InsufficientPossessions_DoesNotTrigger(int fieldGoalsAttempted, bool expectTag)
    {
        // Points fixed low (15) throughout, so OffensiveRating stays well below the
        // 95 threshold at every possession count below - only the sample size
        // changes, proving the minimum-possessions gate (not the rating itself) is
        // what suppresses the tag below the cutoff.
        var team = Healthy() with
        {
            Points = 15,
            FieldGoalsMade = (int)(fieldGoalsAttempted * 0.3),
            FieldGoalsAttempted = fieldGoalsAttempted,
            ThreePointsMade = 0,
            ThreePointsAttempted = 0,
            OffensiveRebounds = 0,
            Turnovers = 0,
            FreeThrowsMade = 0,
            FreeThrowsAttempted = 0
        };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.OffensiveEfficiencyProblem));
    }

    [Fact]
    public void Evaluate_OffensiveRating_ZeroEstimatedPossessions_RatingUnavailable_DoesNotTrigger()
    {
        // All-zero TeamStats (structurally valid, no invented negative stats) drives
        // EstimatedPossessions to exactly 0, so OffensiveRating is null
        // (GameCalculatedMetricsCalculator's zero-denominator convention). The gate
        // must not emit the finding when the rating itself is unavailable.
        var team = new TeamStats();
        var opponent = HealthyOpponent();

        var metrics = GameCalculatedMetricsCalculator.Calculate(team, opponent).Team;
        Assert.Null(metrics.OffensiveRating);

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.OffensiveEfficiencyProblem, tags);
    }

    [Fact]
    public void Evaluate_OffensiveRating_NegativeEstimatedPossessions_DoesNotTrigger()
    {
        // OffensiveRebounds (50) exceeds FieldGoalsAttempted + Turnovers + 0.44*FTA
        // (10), producing a negative EstimatedPossessions (-40). Whether this raw
        // input should be rejected upstream is a separate, out-of-scope validation
        // question (see CLAUDE.md's open questions) - but regardless of that policy,
        // this rule must never emit a finding from a non-positive possession
        // estimate. OffensiveRating is non-null here (RateOrNull only returns null
        // when the denominator is exactly zero), proving the possessions-min gate -
        // not a null check alone - is what protects this case.
        var team = new TeamStats { Points = 20, FieldGoalsAttempted = 10, OffensiveRebounds = 50 };
        var opponent = HealthyOpponent();

        var metrics = GameCalculatedMetricsCalculator.Calculate(team, opponent).Team;
        Assert.Equal(-40.0, metrics.EstimatedPossessions, precision: 10);
        Assert.NotNull(metrics.OffensiveRating);

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.OffensiveEfficiencyProblem, tags);
    }

    [Fact]
    public void Evaluate_OffensiveRating_LowWhileWinning_StillTriggers()
    {
        // The old trigger required losing by a margin; this proves that requirement
        // is gone - a team can have a low offensive rating, and get flagged for it,
        // even while leading on the scoreboard.
        var team = Healthy() with
        {
            Points = 50,
            FieldGoalsAttempted = 100,
            OffensiveRebounds = 0,
            Turnovers = 0,
            FreeThrowsMade = 0,
            FreeThrowsAttempted = 0
        }; // EstimatedPossessions = 100, OffensiveRating = 50 (well below the 95 threshold)
        var opponent = HealthyOpponent() with { Points = 40 };

        Assert.True(team.Points > opponent.Points); // sanity: team is ahead, not behind

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.OffensiveEfficiencyProblem, tags);
    }

    [Fact]
    public void Evaluate_OffensiveRating_CoOccursWithLowEffectiveFieldGoalPercentage_WithoutDuplicationOrInterference()
    {
        // Low eFG% and a low offensive rating can occur together - neither implies
        // the other, and both can legitimately fire on the same team/game without
        // one suppressing or duplicating the other.
        var team = Healthy() with
        {
            Points = 50,
            FieldGoalsMade = 16, // eFG% = 16/100 = 0.16, well below 0.47
            FieldGoalsAttempted = 100,
            ThreePointsMade = 0,
            ThreePointsAttempted = 0,
            OffensiveRebounds = 0,
            Turnovers = 0,
            FreeThrowsMade = 0,
            FreeThrowsAttempted = 0
        };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.LowEffectiveFieldGoalPercentage, tags);
        Assert.Contains(ProblemTag.OffensiveEfficiencyProblem, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    [Fact]
    public void Evaluate_OffensiveRating_LowDespiteGoodEffectiveFieldGoalPercentage_ProvesDistinctFromShootingFinding()
    {
        // Good shooting (eFG% = 25/50 = 0.50, above the 0.47 threshold) but a huge
        // turnover count inflates estimated possessions far beyond made shots,
        // driving points-per-possession down - proof that a low OffensiveRating
        // neither requires nor is implied by poor shooting efficiency; they are
        // distinct findings, not restatements of each other.
        var team = Healthy() with
        {
            Points = 50, // all 25 field goals were 2-pointers
            FieldGoalsMade = 25,
            FieldGoalsAttempted = 50,
            ThreePointsMade = 0,
            ThreePointsAttempted = 0,
            OffensiveRebounds = 0,
            Turnovers = 50,
            FreeThrowsMade = 0,
            FreeThrowsAttempted = 0
        };
        var opponent = HealthyOpponent();

        var metrics = GameCalculatedMetricsCalculator.Calculate(team, opponent).Team;
        Assert.Equal(0.50, metrics.EffectiveFieldGoalPercentage, precision: 10);
        Assert.Equal(100.0, metrics.EstimatedPossessions, precision: 10);
        Assert.Equal(50.0, metrics.OffensiveRating!.Value, precision: 10);

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.LowEffectiveFieldGoalPercentage, tags);
        Assert.Contains(ProblemTag.OffensiveEfficiencyProblem, tags);
    }

    // Milestone 3: LackOfPaintPressure's old trigger (personal fouls far below the
    // opponent's, while not leading on score) is retired - it had no defensible
    // connection to paint/rim pressure, and TeamStats has no shot-location data to
    // support a real "paint scoring" finding. LowFreeThrowRate (FTA/FGA, M2A)
    // replaces it as a purely literal finding - few free-throw attempts relative to
    // field-goal attempts - and does not claim or imply interior/rim aggression:
    // free throws arise from several situations besides paint drives, and real
    // paint attacks often draw no whistle at all. Default profile (Amateur-tier):
    // OurLowFreeThrowRate = 0.18, OurLowFreeThrowRateAttemptsMin = 20.

    [Fact]
    public void Evaluate_FoulsAndScoreAlone_NoLongerTriggerLackOfPaintPressure()
    {
        // The exact scenario that used to trigger the retired rule: team fouls far
        // below the opponent's (<= opponent - 5) while not leading on score. Neither
        // signal is read by StatRulesEngine anymore for this finding.
        var team = Healthy() with { Points = 70, PersonalFouls = 10 };
        var opponent = HealthyOpponent() with { Points = 78, PersonalFouls = 16 }; // team.Fouls <= opp.Fouls - 5

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.LackOfPaintPressure, tags);
    }

    [Theory]
    [InlineData(19, false)] // FT rate 19/100 = 0.19, just above the 0.18 threshold
    [InlineData(18, true)]  // FT rate 18/100 = 0.18, at threshold (<=, boundary)
    [InlineData(15, true)]  // FT rate 15/100 = 0.15, below threshold
    public void Evaluate_FreeThrowRate_Boundary(int freeThrowsAttempted, bool expectTag)
    {
        var team = Healthy() with { FieldGoalsAttempted = 100, FreeThrowsAttempted = freeThrowsAttempted };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.LowFreeThrowRate));
    }

    [Theory]
    [InlineData(19, false)] // FieldGoalsAttempted just below OurLowFreeThrowRateAttemptsMin (20)
    [InlineData(20, true)]  // at the minimum (boundary)
    [InlineData(25, true)]  // above the minimum
    public void Evaluate_FreeThrowRate_InsufficientAttempts_DoesNotTrigger(int fieldGoalsAttempted, bool expectTag)
    {
        // FreeThrowsMade/Attempted stay at 1/2 throughout, so the rate falls well
        // below 0.18 at every field-goal-attempt count below - only the sample size
        // changes, proving the minimum-attempts gate (not the rate itself) is what
        // suppresses the tag below the cutoff.
        var team = Healthy() with { FieldGoalsAttempted = fieldGoalsAttempted, FreeThrowsMade = 1, FreeThrowsAttempted = 2 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.LowFreeThrowRate));
    }

    [Fact]
    public void Evaluate_FreeThrowRate_ZeroFieldGoalAttempts_DoesNotTrigger()
    {
        // CalculatedMetricsCalculator returns FreeThrowRate == 0.0 when
        // FieldGoalsAttempted == 0 (M2A's zero-denominator convention), which would
        // otherwise misread as "maximally low" for a team that simply hasn't shot
        // yet (e.g. very early in a live game). The attempts gate must block this.
        var team = Healthy() with { FieldGoalsAttempted = 0, FreeThrowsMade = 0, FreeThrowsAttempted = 0 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.LowFreeThrowRate, tags);
    }

    // Milestone 3: InteriorDefenseProblem's old trigger (opponent's raw, unweighted
    // FG% >= OpponentHighFieldGoalPct, with NO minimum-attempts gate at all) is
    // retired - it read overall shooting efficiency across every shot type
    // combined, not any paint- or rim-specific data, and TeamStats has no
    // shot-location data to support an "interior defense" finding specifically.
    // HighOpponentEffectiveFieldGoalPercentage replaces it, reading
    // gameMetrics.Opponent.EffectiveFieldGoalPercentage (M2A via M2B) - the same
    // eFG% formula used for LowEffectiveFieldGoalPercentage above - gated on a real
    // FieldGoalsAttempted minimum. The five per-level threshold values are newly
    // chosen defaults for eFG%'s scale, deliberately higher than the retired
    // trigger's raw-FG%-based numbers (see RulesProfile.cs and
    // Docs/03-domain-and-rules.md for the full per-level rationale). Default
    // profile (Amateur-tier): OpponentHighEffectiveFieldGoalPct = 0.56,
    // OpponentHighEffectiveFieldGoalPctAttemptsMin = 20.

    [Fact]
    public void Evaluate_OpponentFieldGoalPct_NoLongerTriggersInteriorDefenseProblem()
    {
        // The exact scenario that used to trigger the retired rule: FG 55/100 =
        // 0.55, well above the old OpponentHighFieldGoalPct (0.52), with no attempts
        // gate to suppress it.
        var team = Healthy();
        var opponent = HealthyOpponent() with { FieldGoalsMade = 55, FieldGoalsAttempted = 100 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.InteriorDefenseProblem, tags);
    }

    [Fact]
    public void Evaluate_HighOpponentShooting_NeverTriggersRetiredInteriorDefenseProblem()
    {
        // An extreme opponent shooting night (FG 95/100 = 0.95) on a large sample -
        // exactly the kind of input the old rule was most likely to flag. Confirms
        // the retired tag never emits under any input now, however dramatic.
        var team = Healthy();
        var opponent = HealthyOpponent() with { FieldGoalsMade = 95, FieldGoalsAttempted = 100 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.InteriorDefenseProblem, tags);
    }

    [Theory]
    [InlineData(55, false)] // eFG% 55/100 = 0.55, just below the 0.56 threshold
    [InlineData(56, true)]  // eFG% 56/100 = 0.56, at threshold (>=, boundary)
    [InlineData(59, true)]  // eFG% 59/100 = 0.59, above threshold
    public void Evaluate_OpponentEffectiveFieldGoalPct_Boundary(int made, bool expectTag)
    {
        // 3PM = 0 keeps eFG% numerically equal to FG% here, isolating the threshold
        // boundary from the three-point weighting (covered separately below).
        var team = Healthy();
        var opponent = HealthyOpponent() with
        {
            FieldGoalsMade = made,
            FieldGoalsAttempted = 100,
            ThreePointsMade = 0,
            ThreePointsAttempted = 0
        };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.HighOpponentEffectiveFieldGoalPercentage));
    }

    [Theory]
    [InlineData(19, false)] // FieldGoalsAttempted just below OpponentHighEffectiveFieldGoalPctAttemptsMin (20)
    [InlineData(20, true)]  // at the minimum (boundary)
    [InlineData(25, true)]  // above the minimum
    public void Evaluate_OpponentEffectiveFieldGoalPct_InsufficientAttempts_DoesNotTrigger(int fieldGoalsAttempted, bool expectTag)
    {
        // eFG% stays comfortably above the 0.56 threshold (~0.58-0.60) at every
        // attempt count below - only the sample size changes, proving the
        // minimum-attempts gate (not the percentage itself) is what suppresses the
        // tag below the cutoff. The old, retired rule had no such gate at all.
        var fieldGoalsMade = (int)(fieldGoalsAttempted * 0.6);
        var team = Healthy();
        var opponent = HealthyOpponent() with
        {
            FieldGoalsMade = fieldGoalsMade,
            FieldGoalsAttempted = fieldGoalsAttempted,
            ThreePointsMade = 0,
            ThreePointsAttempted = 0
        };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.HighOpponentEffectiveFieldGoalPercentage));
    }

    [Fact]
    public void Evaluate_OpponentEffectiveFieldGoalPct_ZeroAttempts_DoesNotTrigger()
    {
        // FieldGoalsAttempted == 0 drives EffectiveFieldGoalPercentage to 0.0 (M2A's
        // zero-denominator convention - never null for this field), which alone is
        // below the threshold; the minimum-attempts gate excludes it independently
        // either way, so an opponent that hasn't shot yet can never read as
        // efficient.
        var team = Healthy();
        var opponent = HealthyOpponent() with { FieldGoalsMade = 0, FieldGoalsAttempted = 0, ThreePointsMade = 0, ThreePointsAttempted = 0 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.HighOpponentEffectiveFieldGoalPercentage, tags);
    }

    [Fact]
    public void Evaluate_OpponentEffectiveFieldGoalPct_ThreePointValue_IntentionallyChangesClassificationVsRawFieldGoalPct()
    {
        // FG 45/100 = 0.45 - below BOTH the new OpponentHighEffectiveFieldGoalPct
        // threshold (0.56) AND the old, retired InteriorDefenseProblem threshold
        // (OpponentHighFieldGoalPct, 0.52 at this level) - so a raw-FG%-based
        // judgment, whether old or new, would NOT flag this shooting performance.
        // But two-thirds of those makes are threes: eFG% = (45 + 0.5*30) / 100 =
        // 0.60, above the new threshold. This is the deliberate, intended effect of
        // choosing eFG% (which credits made three-pointers at 1.5x a made
        // two-pointer) over raw FG% for this rule: a team that scored the same 45
        // points' worth of field goals but drew unusually large value from three
        // (rather than spreading those makes across twos) is judged more
        // efficient, and can now cross the threshold, precisely because eFG%
        // accounts for that extra value and raw FG% cannot. It is not an
        // incidental side effect of the migration - it is the reason eFG% was
        // chosen as the metric in the first place (see
        // LowEffectiveFieldGoalPercentage's own three-point-crediting test above
        // for the mirror case on our own side).
        var team = Healthy();
        var opponent = HealthyOpponent() with
        {
            FieldGoalsMade = 45,
            FieldGoalsAttempted = 100,
            ThreePointsMade = 30,
            ThreePointsAttempted = 60
        };

        var metrics = GameCalculatedMetricsCalculator.Calculate(team, opponent).Opponent;
        Assert.Equal(0.45, metrics.FieldGoalPercentage, precision: 10);
        Assert.Equal(0.60, metrics.EffectiveFieldGoalPercentage, precision: 10);
        Assert.True(metrics.FieldGoalPercentage < _profile.OpponentHighEffectiveFieldGoalPct);
        Assert.True(metrics.EffectiveFieldGoalPercentage >= _profile.OpponentHighEffectiveFieldGoalPct);

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.HighOpponentEffectiveFieldGoalPercentage, tags);
    }

    [Fact]
    public void Evaluate_OpponentEffectiveFieldGoalPct_ReadsOpponentStats_NotOurStats()
    {
        // Our own shooting has no bearing on this finding: a red-hot team (eFG%
        // 0.75) does not trigger it while the opponent shoots poorly, and a cold
        // team (eFG% 0.20) does not suppress it while the opponent shoots well.
        var hotTeam = Healthy() with { FieldGoalsMade = 45, FieldGoalsAttempted = 60, ThreePointsMade = 0, ThreePointsAttempted = 0 }; // 0.75
        var coldOpponent = HealthyOpponent() with { FieldGoalsMade = 20, FieldGoalsAttempted = 100, ThreePointsMade = 0, ThreePointsAttempted = 0 }; // 0.20
        var tagsWithHotTeamColdOpponent = _engine.Evaluate(hotTeam, coldOpponent, _profile);
        Assert.DoesNotContain(ProblemTag.HighOpponentEffectiveFieldGoalPercentage, tagsWithHotTeamColdOpponent);

        var coldTeam = Healthy() with { FieldGoalsMade = 12, FieldGoalsAttempted = 60, ThreePointsMade = 0, ThreePointsAttempted = 0 }; // 0.20
        var hotOpponent = HealthyOpponent() with { FieldGoalsMade = 60, FieldGoalsAttempted = 100, ThreePointsMade = 0, ThreePointsAttempted = 0 }; // 0.60
        var tagsWithColdTeamHotOpponent = _engine.Evaluate(coldTeam, hotOpponent, _profile);
        Assert.Contains(ProblemTag.HighOpponentEffectiveFieldGoalPercentage, tagsWithColdTeamHotOpponent);
    }

    [Fact]
    public void Evaluate_OpponentEffectiveFieldGoalPct_ReadsThresholdsFromProfile_NotHardcoded()
    {
        // Identical opponent shooting (eFG% = 18/40 = 0.45) judged against two
        // profiles that differ only in OpponentHighEffectiveFieldGoalPct - proves
        // the threshold is profile-driven per level, not a hardcoded constant
        // (unlike the retired InteriorDefenseProblem's old trigger).
        var team = Healthy();
        var opponent = HealthyOpponent() with
        {
            FieldGoalsMade = 18,
            FieldGoalsAttempted = 40,
            ThreePointsMade = 0,
            ThreePointsAttempted = 0
        };

        var lenientProfile = new RulesProfile { OpponentHighEffectiveFieldGoalPct = 0.48, OpponentHighEffectiveFieldGoalPctAttemptsMin = 10 };
        var strictProfile = new RulesProfile { OpponentHighEffectiveFieldGoalPct = 0.42, OpponentHighEffectiveFieldGoalPctAttemptsMin = 10 };

        var lenientTags = _engine.Evaluate(team, opponent, lenientProfile);
        var strictTags = _engine.Evaluate(team, opponent, strictProfile);

        Assert.DoesNotContain(ProblemTag.HighOpponentEffectiveFieldGoalPercentage, lenientTags);
        Assert.Contains(ProblemTag.HighOpponentEffectiveFieldGoalPercentage, strictTags);
    }

    [Fact]
    public void Evaluate_OpponentEffectiveFieldGoalPct_DistinctFromOpponentHotFromThree_NoDuplicates()
    {
        // Opponent shoots efficiently overall (eFG% 0.60) but is NOT hot from three
        // specifically (3P% 0.30, below OpponentHotThreePct 0.38) - proves a team can
        // trip HighOpponentEffectiveFieldGoalPercentage without OpponentHotFromThree,
        // because the two rules read different evidence (whole shot profile vs.
        // three-point shooting specifically).
        var team = Healthy();
        var opponent = HealthyOpponent() with
        {
            FieldGoalsMade = 60,
            FieldGoalsAttempted = 100,
            ThreePointsMade = 6,
            ThreePointsAttempted = 20 // 3P% 0.30 - below the 0.38 threshold
        };
        // eFG% = (60 + 0.5*6) / 100 = 0.63, above the 0.56 threshold.

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.HighOpponentEffectiveFieldGoalPercentage, tags);
        Assert.DoesNotContain(ProblemTag.OpponentHotFromThree, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    [Fact]
    public void Evaluate_OpponentEffectiveFieldGoalPct_CoOccursWithOpponentHotFromThree_WithoutDuplication()
    {
        // Opponent shoots efficiently overall AND is hot from three specifically -
        // both independent findings fire together without duplication.
        var team = Healthy();
        var opponent = HealthyOpponent() with
        {
            FieldGoalsMade = 60,
            FieldGoalsAttempted = 100,
            ThreePointsMade = 20,
            ThreePointsAttempted = 40 // 3P% 0.50, above the 0.38 threshold, 40 >= 20 attempts min
        };
        // eFG% = (60 + 0.5*20) / 100 = 0.70, above the 0.56 threshold.

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.HighOpponentEffectiveFieldGoalPercentage, tags);
        Assert.Contains(ProblemTag.OpponentHotFromThree, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    [Fact]
    public void Evaluate_OpponentHotFromThreeWithVolume_TriggersOpponentHotFromThree()
    {
        // 3P 8/20 = 0.40 (>= OpponentHotThreePct 0.38), attempts 20 >= OpponentHotThreeAttemptsMin (20).
        var team = Healthy();
        var opponent = HealthyOpponent() with { ThreePointsMade = 8, ThreePointsAttempted = 20 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.OpponentHotFromThree, tags);
    }

    // Milestone 3: OpponentHotFromThree's trigger was already sound (a measured
    // opponent shooting result gated on a minimum-attempts sample, no causal or
    // tactical claim) - the only change was migrating the percentage side off
    // LegacyPercentageBridge onto the M2A ThreePointPercentage already computed
    // for the opponent by GameCalculatedMetricsCalculator (M2B). Same trigger,
    // same thresholds, same tag, no RulesetVersion bump.

    [Theory]
    [InlineData(37, false)] // 3P 37/100 = 0.37, just below OpponentHotThreePct (0.38)
    [InlineData(38, true)]  // 3P 38/100 = 0.38, at threshold (>=, boundary)
    [InlineData(40, true)]  // 3P 40/100 = 0.40, above threshold
    public void Evaluate_OpponentHotFromThree_PercentageBoundary(int made, bool expectTag)
    {
        var team = Healthy();
        var opponent = HealthyOpponent() with { ThreePointsMade = made, ThreePointsAttempted = 100 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.OpponentHotFromThree));
    }

    [Theory]
    [InlineData(19, false)] // attempts just below OpponentHotThreeAttemptsMin (20)
    [InlineData(20, true)]  // at the minimum (boundary)
    [InlineData(25, true)]  // above the minimum
    public void Evaluate_OpponentHotFromThree_MinimumAttemptsBoundary(int attempts, bool expectTag)
    {
        // made held at 40% of attempts throughout (comfortably above the 0.38
        // percentage threshold), so only the sample size varies - proves the
        // minimum-attempts gate, not the percentage, is what suppresses the tag
        // below the cutoff.
        var made = (int)(attempts * 0.4);
        var team = Healthy();
        var opponent = HealthyOpponent() with { ThreePointsMade = made, ThreePointsAttempted = attempts };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.OpponentHotFromThree));
    }

    [Fact]
    public void Evaluate_OpponentHotFromThree_ZeroAttempts_DoesNotTrigger()
    {
        // ThreePointsAttempted == 0 drives ThreePointPercentage to 0.0 (M2A's
        // zero-denominator convention - never null for this field), which alone
        // is below the threshold; the minimum-attempts gate excludes it
        // independently either way, so a team that hasn't attempted a three yet
        // can never read as "hot" from behind the arc.
        var team = Healthy();
        var opponent = HealthyOpponent() with { ThreePointsMade = 0, ThreePointsAttempted = 0 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.OpponentHotFromThree, tags);
    }

    [Fact]
    public void Evaluate_OpponentHotFromThree_ReadsOpponentStats_NotOurStats()
    {
        // Our own three-point shooting has no bearing on this finding: a red-hot
        // team (75%) does not trigger it while the opponent is cold, and a cold
        // team (0%) does not suppress it while the opponent is hot.
        var hotTeam = Healthy() with { ThreePointsMade = 15, ThreePointsAttempted = 20 }; // 0.75
        var coldOpponent = HealthyOpponent() with { ThreePointsMade = 6, ThreePointsAttempted = 20 }; // 0.30
        var tagsWithHotTeamColdOpponent = _engine.Evaluate(hotTeam, coldOpponent, _profile);
        Assert.DoesNotContain(ProblemTag.OpponentHotFromThree, tagsWithHotTeamColdOpponent);

        var coldTeam = Healthy() with { ThreePointsMade = 0, ThreePointsAttempted = 20 }; // 0.0
        var hotOpponent = HealthyOpponent() with { ThreePointsMade = 8, ThreePointsAttempted = 20 }; // 0.40
        var tagsWithColdTeamHotOpponent = _engine.Evaluate(coldTeam, hotOpponent, _profile);
        Assert.Contains(ProblemTag.OpponentHotFromThree, tagsWithColdTeamHotOpponent);
    }

    [Fact]
    public void Evaluate_OpponentHotFromThree_ReadsThresholdsFromProfile_NotHardcoded()
    {
        // Identical opponent shooting (3P 8/20 = 0.40) judged against two profiles
        // that differ only in OpponentHotThreePct - proves the threshold is
        // profile-driven per level, not a hardcoded constant (contrast
        // PerimeterDefenseProblem, which genuinely is hardcoded).
        var team = Healthy();
        var opponent = HealthyOpponent() with { ThreePointsMade = 8, ThreePointsAttempted = 20 };

        var lenientProfile = new RulesProfile { OpponentHotThreePct = 0.45, OpponentHotThreeAttemptsMin = 10 };
        var strictProfile = new RulesProfile { OpponentHotThreePct = 0.35, OpponentHotThreeAttemptsMin = 10 };

        var lenientTags = _engine.Evaluate(team, opponent, lenientProfile);
        var strictTags = _engine.Evaluate(team, opponent, strictProfile);

        Assert.DoesNotContain(ProblemTag.OpponentHotFromThree, lenientTags);
        Assert.Contains(ProblemTag.OpponentHotFromThree, strictTags);
    }

    [Fact]
    public void Evaluate_OpponentHotFromThree_CoOccursWithUnrelatedTags_WithoutDuplicationOrInterference()
    {
        // Opponent hot from three alongside a separately-triggered TurnoverProblem
        // on our side; FoulsProblem stays absent since nothing here drives a foul
        // differential. Confirms the migrated rule still composes cleanly with
        // other findings.
        var opponent = HealthyOpponent() with { ThreePointsMade = 8, ThreePointsAttempted = 20 }; // 0.40
        var team = Healthy() with { Turnovers = opponent.Turnovers + 5 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.OpponentHotFromThree, tags);
        Assert.Contains(ProblemTag.TurnoverProblem, tags);
        Assert.DoesNotContain(ProblemTag.FoulsProblem, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    [Theory]
    [InlineData(0, 0)]   // zero attempts - the 0.0 convention on both sides
    [InlineData(6, 20)]  // HealthyOpponent's own baseline
    [InlineData(38, 100)]
    public void Evaluate_OpponentThreePointPercentage_M2CalculatorMatchesLegacyBridge(int made, int attempted)
    {
        // Direct proof that the Milestone 3 migration (LegacyPercentageBridge ->
        // GameCalculatedMetricsCalculator's M2A-derived Opponent.ThreePointPercentage)
        // is behavior-preserving: both formulas must agree for every case, including
        // the zero-attempts edge case, or the migration above would not be
        // mechanically equivalent.
        var team = Healthy();
        var opponent = HealthyOpponent() with { ThreePointsMade = made, ThreePointsAttempted = attempted };

        var legacyPct = LegacyPercentageBridge.ThreePointPercentage(opponent);
        var m2Pct = GameCalculatedMetricsCalculator.Calculate(team, opponent).Opponent.ThreePointPercentage;

        Assert.Equal(legacyPct, m2Pct, precision: 10);
    }

    // Milestone 3: PerimeterDefenseProblem's old trigger (hardcoded opponent 3P% >=
    // 0.36, gated on opponent 3PA >= team 3PA + 5, bypassing RulesProfile entirely)
    // read exactly the same evidence as OpponentHotFromThree - opponent three-point
    // shooting percentage and volume - but wrapped it in an unsupported "perimeter
    // defense" tactical diagnosis. Retired with no replacement tag rather than
    // reused: OpponentHotFromThree above is already the literal, profile-tunable
    // observation of this same evidence, and reusing the ordinal would have just
    // restated it under a causally-loaded name.

    [Fact]
    public void Evaluate_OpponentAboveHardcodedThreePointRate_NoLongerTriggersPerimeterDefenseProblem()
    {
        // The exact scenario that used to trigger the retired rule.
        var team = Healthy() with { ThreePointsMade = 3, ThreePointsAttempted = 10 };
        // 3P 37/100 = 0.37.
        var opponent = HealthyOpponent() with { ThreePointsMade = 37, ThreePointsAttempted = 100 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.PerimeterDefenseProblem, tags);
    }

    [Fact]
    public void Evaluate_OpponentHotFromThree_StillTriggersUnderItsOwnGates_WithPerimeterDefenseProblemAbsent()
    {
        // Proves the retirement of PerimeterDefenseProblem did not disturb
        // OpponentHotFromThree's own, separately-configured gates: 3P 8/20 = 0.40
        // (>= OpponentHotThreePct 0.38), attempts 20 >= OpponentHotThreeAttemptsMin
        // (20).
        var team = Healthy();
        var opponent = HealthyOpponent() with { ThreePointsMade = 8, ThreePointsAttempted = 20 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.OpponentHotFromThree, tags);
        Assert.DoesNotContain(ProblemTag.PerimeterDefenseProblem, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    [Fact]
    public void Evaluate_HighOpponentThreePointPct_BelowMinimumAttempts_EmitsNeitherThreePointFinding()
    {
        // 3P 4/5 = 0.80 - well above any threshold - but only 5 attempts, below
        // OpponentHotThreeAttemptsMin (20). Neither the active, literal observation
        // (OpponentHotFromThree) nor the retired causal diagnosis
        // (PerimeterDefenseProblem, which no longer triggers under any input) should
        // read a five-attempt sample as a meaningful finding.
        var team = Healthy();
        var opponent = HealthyOpponent() with { ThreePointsMade = 4, ThreePointsAttempted = 5 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.OpponentHotFromThree, tags);
        Assert.DoesNotContain(ProblemTag.PerimeterDefenseProblem, tags);
    }

    [Fact]
    public void Evaluate_LargeScoreMargin_AloneDoesNotTriggerPerimeterDefenseFinding()
    {
        // A large score margin, with opponent three-point shooting held at
        // HealthyOpponent's own unremarkable baseline (3P 6/20 = 0.30, well below
        // any threshold). Neither three-point finding depends on score at all - this
        // guards against either rule ever being made to read score margin as a
        // stand-in for defensive quality.
        var team = Healthy() with { Points = 50 };
        var opponent = HealthyOpponent() with { Points = 100 }; // +50 margin

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.PerimeterDefenseProblem, tags);
        Assert.DoesNotContain(ProblemTag.OpponentHotFromThree, tags);
    }

    [Fact]
    public void ProblemTag_DefenseSectionOrdinals_RemainStableAfterRetirement()
    {
        // Locks the persistence-sensitive ordinals around PerimeterDefenseProblem
        // (retired ruleset 1.7), InteriorDefenseProblem (retired ruleset 1.8), and
        // TransitionDefenseProblem (retired ruleset 1.9), and PaceControlProblem
        // (retired ruleset 1.12) - AnalysisRecord.ProblemTagsJson stores these as
        // raw ints, so retiring a tag must never shift its own ordinal or its
        // neighbors'. Includes the two earlier retirements (ruleset 1.3/1.6) for
        // the same reason, plus the newly appended replacement tags' ordinals.
        // 11-14 lock PaceControlProblem and its immediate neighbors.
        Assert.Equal(5, (int)ProblemTag.LackOfPaintPressure);
        Assert.Equal(6, (int)ProblemTag.DefensiveReboundProblem);
        Assert.Equal(7, (int)ProblemTag.OpponentHotFromThree);
        Assert.Equal(8, (int)ProblemTag.PerimeterDefenseProblem);
        Assert.Equal(9, (int)ProblemTag.InteriorDefenseProblem);
        Assert.Equal(10, (int)ProblemTag.TransitionDefenseProblem);
        Assert.Equal(11, (int)ProblemTag.FoulsProblem);
        Assert.Equal(12, (int)ProblemTag.PaceControlProblem);
        Assert.Equal(13, (int)ProblemTag.LowEffectiveFieldGoalPercentage);
        Assert.Equal(14, (int)ProblemTag.LowFreeThrowRate);
        Assert.Equal(15, (int)ProblemTag.LowDefensiveReboundPercentage);
        Assert.Equal(16, (int)ProblemTag.HighOpponentEffectiveFieldGoalPercentage);
    }

    // Milestone 3: TransitionDefenseProblem's old trigger (opponent.Points -
    // team.Points >= LossByPointsToFlagTransition && team.Turnovers >=
    // TurnoversMinToFlagTransition, both fields removed) read only score margin
    // and an absolute team-turnover count. TeamStats has no fast-break points,
    // points-off-turnovers, live/dead-ball turnover distinction, possession
    // sequencing, or shot-timing data connecting a turnover to the opponent
    // scoring off it, let alone in transition specifically. The only measurable
    // fact it used - elevated team turnovers - is already covered by
    // TurnoverProblem, so it is retired outright with no replacement tag.

    [Fact]
    public void Evaluate_LosingByEnoughWithHighTurnovers_NoLongerTriggersTransitionDefenseProblem()
    {
        // The exact scenario that used to trigger the retired rule.
        var team = Healthy() with { Points = 65, Turnovers = 16 };
        var opponent = HealthyOpponent() with { Points = 80 }; // +15 margin

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.TransitionDefenseProblem, tags);
    }

    [Fact]
    public void Evaluate_HighTeamTurnoversAlone_DoesNotTriggerRetiredTransitionDefenseProblem()
    {
        // Team turnovers far exceed the old, retired TurnoversMinToFlagTransition
        // (15), but the team is not losing by any margin (Healthy's 80 points vs.
        // HealthyOpponent's 78 - we are actually ahead). Confirms turnovers alone,
        // however high, never emit the retired tag under any input now.
        var team = Healthy() with { Turnovers = 30 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.TransitionDefenseProblem, tags);
    }

    [Fact]
    public void Evaluate_LargeNegativeScoreMarginAlone_DoesNotTriggerRetiredTransitionDefenseProblem()
    {
        // A 40-point deficit - far beyond the old, retired
        // LossByPointsToFlagTransition (10) - with turnovers held at Healthy's
        // ordinary baseline (12, well below the old 15 minimum). Confirms score
        // margin alone, however large, never emits the retired tag.
        var team = Healthy() with { Points = 50 };
        var opponent = HealthyOpponent() with { Points = 90 }; // +40 margin

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.TransitionDefenseProblem, tags);
    }

    [Fact]
    public void Evaluate_HighTurnoversAndLargeNegativeMarginCombined_StillDoesNotTriggerRetiredTransitionDefenseProblem()
    {
        // Both of the old trigger's conditions satisfied simultaneously, and more
        // extremely than the original scenario above - the strongest possible
        // regression check that the retired rule never fires again, regardless of
        // how strongly its old inputs point toward it.
        var team = Healthy() with { Points = 50, Turnovers = 30 };
        var opponent = HealthyOpponent() with { Points = 90 }; // +40 margin

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.TransitionDefenseProblem, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    [Fact]
    public void Evaluate_TurnoverProblem_StillTriggersUnderItsOwnRule_WithTransitionDefenseProblemRetiredAndAbsent()
    {
        // team.Turnovers - opponent.Turnovers = 20 - 14 = 6 (>= TurnoverDiffToFlag,
        // 5) - TurnoverProblem's own, unaffected differential rule. Score margin
        // stays at Healthy/HealthyOpponent's ordinary baseline (we are actually
        // ahead, 80 to 78), isolating the turnover signal from any score condition.
        // Confirms TurnoverProblem is untouched by this retirement and that no
        // duplicate or resurrected tag appears alongside it.
        var team = Healthy() with { Turnovers = 20 };
        var opponent = HealthyOpponent();

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.TurnoverProblem, tags);
        Assert.DoesNotContain(ProblemTag.TransitionDefenseProblem, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    [Theory]
    [InlineData(4, false)] // team.PersonalFouls - opponent.PersonalFouls == FoulsDiffToFlag - 1
    [InlineData(5, true)]  // == FoulsDiffToFlag (boundary)
    [InlineData(6, true)]
    public void Evaluate_FoulsDiff_Boundary(int diff, bool expectTag)
    {
        // opponent.PersonalFouls held at 0 (rather than HealthyOpponent's default
        // 16) so team.PersonalFouls stays well below FoulsHighCountToFlag (18) at
        // every diff tested here - isolates the differential boundary from the
        // absolute-count condition added below.
        var opponent = HealthyOpponent() with { PersonalFouls = 0 };
        var team = Healthy() with { PersonalFouls = diff };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.FoulsProblem));
    }

    // Milestone 3: FoulsProblem's differential trigger (FoulsDiffToFlag, tested
    // above) was found directionally sound and is unchanged. It was found
    // under-inclusive, though: it can hide a real foul problem when both teams
    // foul heavily, since only the GAP between the two counts is read, never the
    // absolute total. FoulsHighCountToFlag (a plain foul count, not FoulRate) was
    // added as a second, independent condition to close that gap - a strict
    // expansion, not a replacement. Default profile (Amateur-tier):
    // FoulsDiffToFlag = 5, FoulsHighCountToFlag = 18.

    [Theory]
    [InlineData(17, false)] // team.PersonalFouls just below FoulsHighCountToFlag (18)
    [InlineData(18, true)]  // at the threshold (boundary)
    [InlineData(19, true)]  // above the threshold
    public void Evaluate_FoulsHighCount_Boundary(int teamPersonalFouls, bool expectTag)
    {
        // opponent.PersonalFouls held close to the team's count (15) throughout, so
        // the differential never reaches FoulsDiffToFlag (5) at any point tested -
        // isolates the absolute-count boundary from the differential condition.
        var opponent = HealthyOpponent() with { PersonalFouls = 15 };
        var team = Healthy() with { PersonalFouls = teamPersonalFouls };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.FoulsProblem));
    }

    [Fact]
    public void Evaluate_HighTeamFoulsWithOpponentAlsoHigh_TriggersFoulsProblemViaAbsoluteCount()
    {
        // The exact kind of case the old, differential-only trigger missed: team
        // 20 fouls, opponent 17 fouls - diff = 3, below FoulsDiffToFlag (5), so the
        // original rule would never have fired here despite a genuinely high team
        // foul total. FoulsHighCountToFlag (18) catches it independently.
        var opponent = HealthyOpponent() with { PersonalFouls = 17 };
        var team = Healthy() with { PersonalFouls = 20 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.FoulsProblem, tags);
    }

    [Fact]
    public void Evaluate_LargeFoulDifferentialWithLowAbsoluteTotal_RetainedFiveZeroBoundary_IsNotSampleProtection()
    {
        // Documents a deliberately RETAINED limitation, not a fix: the differential
        // branch can never fire below team.PersonalFouls == FoulsDiffToFlag (5 at
        // Amateur level), since diff = team - opponent <= team whenever
        // opponent.PersonalFouls >= 0. That means a 5-0 foul read still triggers
        // FoulsProblem today, exactly as it did before this review - unchanged by
        // the FoulsHighCountToFlag addition above.
        //
        // This boundary must NOT be read as a minimum-sample gate the way
        // AttemptsMin/PossessionsMin/OpportunitiesMin are elsewhere in this file.
        // Those gates exist because a PERCENTAGE from a tiny denominator is
        // mathematically distorted (1-for-1 reads as a "perfect" 100%, a number
        // with no real meaning at that sample size) - the gate corrects a
        // distortion. A plain COUNT has no equivalent distortion: 5 fouls is
        // exactly 5 fouls, whether logged two minutes into a live game or across a
        // full 40-minute final box score. What this trigger genuinely cannot do is
        // tell those two cases apart, because StatRulesEngine.Evaluate has no
        // GameFormat/GameTiming access at all - an early 5-0 read and a final 5-0
        // read are indistinguishable to it. The differential is retained here for
        // backward compatibility and because it still detects a real relative
        // imbalance, not because this boundary was judged safe from a live,
        // early-game standpoint - that question (early-live-game confidence) is an
        // open, unresolved concern this review explicitly does not close (see
        // Docs/03-domain-and-rules.md and CLAUDE.md).
        var opponent = HealthyOpponent() with { PersonalFouls = 0 };

        var belowBoundary = Healthy() with { PersonalFouls = 4 };
        Assert.DoesNotContain(ProblemTag.FoulsProblem, _engine.Evaluate(belowBoundary, opponent, _profile));

        var atBoundary = Healthy() with { PersonalFouls = 5 }; // the retained 5-0 case
        Assert.Contains(ProblemTag.FoulsProblem, _engine.Evaluate(atBoundary, opponent, _profile));
    }

    [Fact]
    public void Evaluate_FoulsProblem_ZeroFoulsBothSides_DoesNotTrigger()
    {
        // Zero fouls for both teams - representative of the very start of a live
        // analysis. Neither condition can be satisfied from an empty sample.
        var team = Healthy() with { PersonalFouls = 0 };
        var opponent = HealthyOpponent() with { PersonalFouls = 0 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.FoulsProblem, tags);
    }

    [Fact]
    public void Evaluate_FoulsProblem_ReadsThresholdsFromProfile_NotHardcoded()
    {
        // Identical fouls (team 16, opponent 15 - diff 1, well below any tested
        // FoulsDiffToFlag) judged against two profiles that differ only in
        // FoulsHighCountToFlag - proves the new absolute-count threshold is
        // profile-driven per level, not a hardcoded constant.
        var team = Healthy() with { PersonalFouls = 16 };
        var opponent = HealthyOpponent() with { PersonalFouls = 15 };

        var lenientProfile = new RulesProfile { FoulsDiffToFlag = 5, FoulsHighCountToFlag = 20 };
        var strictProfile = new RulesProfile { FoulsDiffToFlag = 5, FoulsHighCountToFlag = 16 };

        var lenientTags = _engine.Evaluate(team, opponent, lenientProfile);
        var strictTags = _engine.Evaluate(team, opponent, strictProfile);

        Assert.DoesNotContain(ProblemTag.FoulsProblem, lenientTags);
        Assert.Contains(ProblemTag.FoulsProblem, strictTags);
    }

    [Fact]
    public void Evaluate_FoulsProblem_IndependentOfScoreMargin()
    {
        // Fouls fire while comfortably winning, and stay silent while losing
        // heavily with ordinary fouls - proves neither condition reads score at
        // all, in either direction.
        var winningTeam = Healthy() with { Points = 100, PersonalFouls = 20 };
        var losingOpponentButFewFouls = HealthyOpponent() with { Points = 60, PersonalFouls = 17 };
        Assert.Contains(ProblemTag.FoulsProblem, _engine.Evaluate(winningTeam, losingOpponentButFewFouls, _profile));

        var losingTeam = Healthy() with { Points = 50 };
        var winningOpponent = HealthyOpponent() with { Points = 100 };
        Assert.DoesNotContain(ProblemTag.FoulsProblem, _engine.Evaluate(losingTeam, winningOpponent, _profile));
    }

    [Fact]
    public void Evaluate_FoulsProblem_CoOccursWithUnrelatedFinding_WithoutDuplication()
    {
        // FoulsProblem fires (via the new absolute-count branch) alongside a
        // separately-triggered TurnoverProblem.
        var opponent = HealthyOpponent() with { PersonalFouls = 17 };
        var team = Healthy() with { PersonalFouls = 20, Turnovers = opponent.Turnovers + 5 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.FoulsProblem, tags);
        Assert.Contains(ProblemTag.TurnoverProblem, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    // Milestone 3: DefensiveReboundProblem's old trigger (opponent.OffensiveRebounds
    // minus team.OffensiveRebounds >= threshold) is retired - it compared two
    // OFFENSIVE rebound counts and never read team.DefensiveRebounds at all, so it
    // had no defensible connection to our defensive rebounding.
    // LowDefensiveReboundPercentage (DefensiveReboundPercentage = TeamDREB /
    // (TeamDREB + OpponentOREB), M2B) replaces it. Default profile (Amateur-tier):
    // OurLowDefensiveReboundPct = 0.65, OurLowDefensiveReboundPctOpportunitiesMin = 20.

    [Fact]
    public void Evaluate_OpponentOutreboundsUsOnOffensiveGlass_NoLongerTriggersDefensiveReboundProblem()
    {
        // The exact scenario that used to trigger the retired rule: opponent's
        // OffensiveRebounds exceeds our own OffensiveRebounds by >= 5. Neither of
        // those two OFFENSIVE-rebound counts is read by StatRulesEngine anymore for
        // this finding.
        var team = Healthy() with { OffensiveRebounds = 6 };
        var opponent = HealthyOpponent() with { OffensiveRebounds = 12 }; // diff = 6 >= 5

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.DefensiveReboundProblem, tags);
    }

    [Theory]
    [InlineData(66, false)] // pct = 66/100 = 0.66, just above the 0.65 threshold
    [InlineData(65, true)]  // pct = 65/100 = 0.65, at threshold (<=, boundary)
    [InlineData(60, true)]  // pct = 60/100 = 0.60, below threshold
    public void Evaluate_DefensiveReboundPercentage_Boundary(int teamDefensiveRebounds, bool expectTag)
    {
        // TeamDREB + OpponentOREB fixed at 100 throughout, so only the split
        // (and therefore the percentage) varies.
        var team = Healthy() with { DefensiveRebounds = teamDefensiveRebounds };
        var opponent = HealthyOpponent() with { OffensiveRebounds = 100 - teamDefensiveRebounds };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.LowDefensiveReboundPercentage));
    }

    [Theory]
    [InlineData(19, false)] // Opportunities (TeamDREB + OpponentOREB) just below OurLowDefensiveReboundPctOpportunitiesMin (20)
    [InlineData(20, true)]  // at the minimum (boundary)
    [InlineData(25, true)]  // above the minimum
    public void Evaluate_DefensiveReboundPercentage_InsufficientOpportunities_DoesNotTrigger(int totalOpportunities, bool expectTag)
    {
        // The split stays at roughly 30% our DREB / 70% opponent OREB throughout
        // (pct ~0.30, comfortably below the 0.65 threshold) - only the total sample
        // size changes, proving the minimum-opportunities gate (not the percentage
        // itself) is what suppresses the tag below the cutoff. A handful of
        // rebounds early in a live game can't trigger this from a trivial sample.
        var teamDefensiveRebounds = (int)(totalOpportunities * 0.3);
        var team = Healthy() with { DefensiveRebounds = teamDefensiveRebounds };
        var opponent = HealthyOpponent() with { OffensiveRebounds = totalOpportunities - teamDefensiveRebounds };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Equal(expectTag, tags.Contains(ProblemTag.LowDefensiveReboundPercentage));
    }

    [Fact]
    public void Evaluate_DefensiveReboundPercentage_ZeroOpportunities_PercentageUnavailable_DoesNotTrigger()
    {
        // TeamDREB = OpponentOREB = 0 drives DefensiveReboundPercentage's
        // denominator to exactly zero, so the percentage is null (M2B's
        // zero-denominator convention). The gate must not emit the finding when
        // the percentage itself is unavailable.
        var team = Healthy() with { DefensiveRebounds = 0 };
        var opponent = HealthyOpponent() with { OffensiveRebounds = 0 };

        var metrics = GameCalculatedMetricsCalculator.Calculate(team, opponent).Team;
        Assert.Null(metrics.DefensiveReboundPercentage);

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.LowDefensiveReboundPercentage, tags);
    }

    [Fact]
    public void Evaluate_DefensiveReboundPercentage_SameTeamCount_DifferentOpponentCount_ProducesDifferentResult()
    {
        // Identical team.DefensiveRebounds (20) - only the opponent's
        // OffensiveRebounds differs, changing the size of the opportunity pool
        // (and therefore the percentage) without changing our own raw count at all.
        var lowOpponentOreb = Healthy() with { DefensiveRebounds = 20 };
        var lowOpponentOrebOpponent = HealthyOpponent() with { OffensiveRebounds = 10 }; // pct = 20/30 = 0.667

        var highOpponentOreb = Healthy() with { DefensiveRebounds = 20 };
        var highOpponentOrebOpponent = HealthyOpponent() with { OffensiveRebounds = 30 }; // pct = 20/50 = 0.40

        var lowOpponentOrebTags = _engine.Evaluate(lowOpponentOreb, lowOpponentOrebOpponent, _profile);
        var highOpponentOrebTags = _engine.Evaluate(highOpponentOreb, highOpponentOrebOpponent, _profile);

        Assert.DoesNotContain(ProblemTag.LowDefensiveReboundPercentage, lowOpponentOrebTags);
        Assert.Contains(ProblemTag.LowDefensiveReboundPercentage, highOpponentOrebTags);
    }

    [Fact]
    public void Evaluate_DefensiveReboundPercentage_ReadsThresholdsFromProfile_NotHardcoded()
    {
        // Identical rebounding (pct = 26/40 = 0.65) judged against two profiles
        // that differ only in OurLowDefensiveReboundPct - proves the threshold is
        // profile-driven per level, not a hardcoded constant.
        var team = Healthy() with { DefensiveRebounds = 26 };
        var opponent = HealthyOpponent() with { OffensiveRebounds = 14 };

        var lenientProfile = new RulesProfile { OurLowDefensiveReboundPct = 0.60, OurLowDefensiveReboundPctOpportunitiesMin = 10 };
        var strictProfile = new RulesProfile { OurLowDefensiveReboundPct = 0.68, OurLowDefensiveReboundPctOpportunitiesMin = 10 };

        var lenientTags = _engine.Evaluate(team, opponent, lenientProfile);
        var strictTags = _engine.Evaluate(team, opponent, strictProfile);

        Assert.DoesNotContain(ProblemTag.LowDefensiveReboundPercentage, lenientTags);
        Assert.Contains(ProblemTag.LowDefensiveReboundPercentage, strictTags);
    }

    [Fact]
    public void Evaluate_DefensiveReboundPercentage_CoOccursWithUnrelatedTags_WithoutDuplicationOrInterference()
    {
        // Low defensive-rebound percentage alongside a separately-triggered
        // TurnoverProblem; FoulsProblem stays absent since nothing here drives a
        // foul differential. Confirms the new rule composes cleanly with
        // pre-existing, unrelated findings.
        var opponent = HealthyOpponent() with { OffensiveRebounds = 20 };
        var team = Healthy() with
        {
            DefensiveRebounds = 10, // pct = 10/30 = 0.333, well below 0.65
            Turnovers = opponent.Turnovers + 5
        };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.LowDefensiveReboundPercentage, tags);
        Assert.Contains(ProblemTag.TurnoverProblem, tags);
        Assert.DoesNotContain(ProblemTag.FoulsProblem, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }

    // Milestone 3: PaceControlProblem's old trigger
    // (Math.Abs(team.Points - opponent.Points) >= 15, hardcoded) read only the
    // score margin - no possessions, tempo, or timing data - and, being absolute,
    // also fired for a team leading by 15+. Retired as of ruleset 1.12 with no
    // replacement tag; the margin is still reported as GameDiagnostics.PointsDiff.
    // These cases replace the old score-margin boundary test: every margin that
    // used to emit the tag, in either direction, must now emit nothing for it.

    [Theory]
    [InlineData(15)]   // 15-point lead - exactly the old threshold, our team ahead
    [InlineData(-15)]  // 15-point deficit - exactly the old threshold, our team behind
    [InlineData(40)]   // far beyond the old threshold, ahead
    [InlineData(-40)]  // far beyond the old threshold, behind
    public void Evaluate_LargeScoreMargin_NoLongerTriggersRetiredPaceControlProblem(int margin)
    {
        var opponent = HealthyOpponent();
        var team = Healthy() with { Points = opponent.Points + margin };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.DoesNotContain(ProblemTag.PaceControlProblem, tags);
    }

    [Fact]
    public void Evaluate_FifteenPointLeadOnOtherwiseHealthyStats_ReturnsNoTags()
    {
        // The retired rule used to flag a comfortable lead as a "problem." With
        // every other stat at its healthy baseline, a 15-point lead must now
        // produce no findings at all - not just no PaceControlProblem.
        var opponent = HealthyOpponent();
        var team = Healthy() with { Points = opponent.Points + 15 };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Empty(tags);
    }

    [Fact]
    public void Evaluate_MultipleProblemsAtOnce_ReturnsAllTriggeredTagsWithoutDuplicates()
    {
        // Team commits far more turnovers AND has a low share of defensive-rebound
        // opportunities; opponent also shoots well from the field overall. Three
        // independent rules should fire.
        var team = Healthy() with { Points = 60, Turnovers = 22, OffensiveRebounds = 4, DefensiveRebounds = 20 };
        // eFG% = (55 + 0.5*6) / 100 = 0.58 (>= 0.56). DefensiveReboundPercentage =
        // 20/(20+12) = 0.625 (<= 0.65).
        var opponent = HealthyOpponent() with
        {
            Points = 70,
            FieldGoalsMade = 55,
            FieldGoalsAttempted = 100,
            OffensiveRebounds = 12
        };

        var tags = _engine.Evaluate(team, opponent, _profile);

        Assert.Contains(ProblemTag.TurnoverProblem, tags);
        Assert.Contains(ProblemTag.HighOpponentEffectiveFieldGoalPercentage, tags);
        Assert.Contains(ProblemTag.LowDefensiveReboundPercentage, tags);
        Assert.Equal(tags.Distinct().Count(), tags.Count);
    }
}
