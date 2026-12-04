# CLAUDE.md

Repository-specific instructions for AI-assisted development on CoachHoopsAI.

## Current baseline

- Milestone 0 (repository stabilization + automated test foundation) is
  complete. Tag: `milestone-0`.
- Milestone 1 (game format/timing model + raw-count `TeamStats`, plus a
  follow-up persistence fix) is complete. Tags: `milestone-1`,
  `milestone-1-persistence-fix`.
- Milestone 2 (calculated numerical basketball metrics - M2A team metrics,
  M2B possession/cross-team metrics, M2C live estimated pace) is complete on
  `main`. Not yet tagged.
- Verified 2026-11-20 (after the `PaceControlProblem` retirement, ruleset
  `1.12`): `dotnet build CoachHoopsAI.sln` succeeds with no errors;
  `dotnet test CoachHoopsAI.sln` passes 271 tests, 0 failed
  (172 + 16 + 15 + 68 across the four test projects below). Treat this as a
  dated snapshot, not a permanent expected count - re-run rather than
  trusting this number as it ages.
- M4A game sessions, M4B game checkpoints, and M4C game review are complete.
  The solution has 549 passing test cases with the opt-in SQL Server tests
  enabled (`COACHHOOPSAI_TEST_SQLSERVER`). Without that variable the runner
  reports 537 passed + 7 skipped. This is the **same test set**: the 7 skipped
  entries are 7 test methods (2 facts and 5 two-row theories, 12 cases when
  run), because xUnit reports a skipped theory once instead of per data row.
  537 + 12 = 549; the 544 total of a skipped run is not a missing-test signal.
  See `Docs/09-testing.md`.
- Staff review (first slice after M4C, ADR-0008) is implemented and hardened
  (stale-correction conflicts, observation retries), committed in `894ece8`.
  The coach-facing Game review layout (summary card with the latest
  recorded score - never a "final" score - timeline with explicit unobserved gaps, comparison
  beside it or behind a phone selection bar, observations section) was added on
  top, committed with the guided stretch review in `38a6f03`; its unreleased
  `gameEnded` flag was removed before that commit (see "Milestone 4C" below).
  Snapshot then: 638 passing test cases with `COACHHOOPSAI_TEST_SQLSERVER`
  set; without it, 615 passed + 13 skipped (the 13
  skipped methods expand to 23 SQL Server cases; 615 + 23 = 638).
- Guided stretch review save/resume (ADR-0010) is implemented, including the
  evidence-checked save boundary, and committed in `38a6f03`. Snapshot: 739 passing
  test cases with `COACHHOOPSAI_TEST_SQLSERVER` set (Domain 255, Application 117,
  Api 253, Infrastructure 15, Persistence 99); without it, 689 passed + 19 skipped
  (19 skipped methods = 4 facts + 13 two-row theories + 2 ten-row theories = 50 SQL
  Server cases; 689 + 50 = 739).
- Five test projects, no mocking framework, hand-written fakes only:
  - `CoachHoopsAI.Domain.Tests` - `StatRulesEngine` rules/boundaries,
    `GameFormat`/`GameTiming`, the M2 calculated-metrics calculators
    (`CalculatedMetricsCalculator`, `GameCalculatedMetricsCalculator`),
    checkpoint rules (M4B), `GameReviewCalculator` (M4C), and the stretch
    review pair/answers/evidence/fingerprint.
  - `CoachHoopsAI.Application.Tests` - `GameAnalysisService`/`AnalysisHistoryService` orchestration and persisted-record building, plus the session, checkpoint, review, observation, and stretch review services, via hand-written fakes.
  - `CoachHoopsAI.Api.Tests` - request/response mapping (`AnalyzeGameMappings`, session, checkpoint, review, and stretch review mappings), FluentValidation validators, and (M4B/M4C onwards) controller outcome-to-status mapping with fake services.
  - `CoachHoopsAI.Infrastructure.Tests` - the internal-identifier leak filter and `ModelName` on `OpenAiSuggestionClientHttp`, against a faked HTTP transport - **no real OpenAI calls**.
  - `CoachHoopsAI.Persistence.Tests` - `GameSessionRepository`,
    `GameCheckpointRepository`, and their EF mapping against **in-memory
    SQLite** (`EnsureCreated`), plus opt-in `SqlServer/` tests. Those run the
    real migrations on a throwaway database, covering the first-checkpoint vs
    format-edit race (with RCSI off and on), concurrent saves of one moment, and
    the M4B migration on existing data. They are skipped unless
    `COACHHOOPSAI_TEST_SQLSERVER` is set.
  - See `Docs/09-testing.md` and each project's own README for detail; do not duplicate that detail here.

## Before making changes

1. Read the root [README.md](README.md) first.
2. Read [Docs/README.md](Docs/README.md) for the documentation index.
3. Read the documentation under `Docs/` relevant to the subsystem being changed.
4. Read the README of the project being changed (`CoachHoopsAI.<Project>/README.md`).

## Source of truth

Treat the current code, together with the documentation under `Docs/` and the
project READMEs, as the source of truth for implemented behavior. Historical
milestone documents (`Docs/v1-app-basics.md`, `Docs/v2-ai-integration(current).md`,
`Docs/v3-admin-ui.md`) describe what shipped at a point in time - do not treat
them as descriptions of current architecture, and do not rewrite them to look
like they always described today's system.

## Milestone 1 — implemented architecture

- `TeamStats` (`CoachHoopsAI.Domain.Entities`) is the canonical raw-count
  model - 14 fields, no percentages: `Points`, `FieldGoalsMade`,
  `FieldGoalsAttempted`, `ThreePointsMade`, `ThreePointsAttempted`,
  `FreeThrowsMade`, `FreeThrowsAttempted`, `OffensiveRebounds`,
  `DefensiveRebounds`, `Assists`, `Turnovers`, `Steals`, `Blocks`,
  `PersonalFouls`.
- `GameFormat` (`CoachHoopsAI.Domain.GameContext`) describes a game's
  structure: `RegulationPeriods`, `RegulationPeriodMinutes`,
  `OvertimePeriodMinutes`, plus a `Name` that is descriptive-only and must
  never drive logic.
- `GameTiming` describes where a game currently stands: `CurrentPeriod`,
  `ClockRemaining`. Overtime is **sequential and derived, never a separate
  flag**: periods `1..RegulationPeriods` are regulation, `RegulationPeriods+1,
  +2, ...` are OT1, OT2, .... `IsOvertime`/`OvertimeNumber` are pure functions
  of `CurrentPeriod` vs `RegulationPeriods`, so they can never contradict it.
- `ElapsedGameTime(format)` = completed periods at full length + the elapsed
  portion of the current period (using regulation or OT period length
  depending on where `CurrentPeriod` falls). `RegulationProgress(format)` =
  elapsed regulation time / regulation duration, clamped to `[0,1]`, and
  hardcoded to `1.0` once overtime starts - there is no invented "overtime
  progress" concept.
- `GameFormat` is independent of competition `Level` (`EasyBasket`/`Youth`/
  `Amateur`/`Pro`) - **never infer one from the other**. See
  `Docs/ADR-0004-game-format-timing-and-raw-stats.md`.
- API: `AnalyzeGameRequest` requires `GameFormat`/`GameTiming` on every
  request (`GameFormatDtoValidator`, `GameTimingDtoValidator`, plus a
  request-level cross-field rule rejecting a clock value that exceeds the
  applicable period length). Admin's New Analysis form captures the same
  fields with sensible defaults (4x10, period 1, 10:00 remaining). See
  `Docs/02-api-contracts.md` and `Docs/06-validation.md`.

## Milestone 2 — implemented architecture

A new, separate calculated-metrics layer under `CoachHoopsAI.Domain.Metrics` -
facts derived from raw stats, never rounded internally, never folded into
`TeamStats`, legacy `GameDiagnostics`, or the rules engine.

- **M2A** - `CalculatedMetricsCalculator.Calculate(TeamStats)` produces
  `TeamCalculatedMetrics` from one side's raw counts alone: FG%/3P%/FT%,
  total rebounds, eFG%, assist-to-turnover ratio (`null` when turnovers are
  zero, never forced to `0`), 3PA rate, FT rate.
- **M2B** - `GameCalculatedMetricsCalculator.Calculate(TeamStats team,
  TeamStats opponent)` reuses M2A for each side, then adds possession- and
  opponent-dependent fields to `TeamCalculatedMetrics`: `EstimatedPossessions`
  (`FGA - OREB + TO + 0.44*FTA`), offensive rating, turnover rate, OREB%/
  DREB%, steal rate, foul rate - all `null` when the relevant denominator is
  zero. Team and Opponent are calculated symmetrically (swapping the two
  arguments swaps the two outputs).
- **M2C** - an overload, `Calculate(TeamStats team, TeamStats opponent,
  GameFormat format, GameTiming timing)`, adds two game-level fields to
  `GameCalculatedMetrics`: `GameEstimatedPossessions` (mean of the two
  sides' `EstimatedPossessions`) and nullable `EstimatedPace`
  (`GameEstimatedPossessions * RegulationDuration / ElapsedGameTime(format)`,
  `null` when elapsed time is zero). Pace normalizes against
  `GameFormat.RegulationDuration` even during overtime (`ElapsedGameTime`
  already includes elapsed OT) - there is no separate "overtime pace". The
  original two-argument overload is unchanged and simply cannot produce
  `EstimatedPace` (no dummy timing is substituted to force a value).
- Full formulas and null-semantics tables: `Docs/03-domain-and-rules.md`.
- Six M3 rules (`LowEffectiveFieldGoalPercentage`, `LowFreeThrowRate`,
  `OffensiveEfficiencyProblem`, `TooManyThreePointAttempts`,
  `LowDefensiveReboundPercentage`, `HighOpponentEffectiveFieldGoalPercentage`;
  see below) now read M2A/M2B's `EffectiveFieldGoalPercentage`/
  `FreeThrowRate`/`OffensiveRating`/`ThreePointAttemptRate`/
  `ThreePointPercentage`/`DefensiveReboundPercentage` directly. Everything
  else in M2A/B/C is still not wired into diagnostics, the LLM prompt, Admin,
  persistence, or API responses - the rest of that integration is later M3
  work.

## Compatibility boundary - do not disturb without a milestone decision

- The rules engine (`StatRulesEngine`) and diagnostics
  (`GameDiagnosticsCalculator`) still run on **legacy percentage-based
  logic**, computed on the fly from raw `TeamStats` counts via
  `LegacyPercentageBridge` (`CoachHoopsAI.Domain.Compatibility`) - two ratio
  functions (field-goal %, three-point %), nothing more.
- `LegacyPercentageBridge` is intentional, temporary Milestone 1 scaffolding.
  **Do not expand it into the new calculated-metrics architecture, and do not
  remove or redesign it** until the later rules/findings milestone (M3)
  replaces what the rules engine consumes.
- The M2 calculated-metrics layer (`TeamCalculatedMetrics`/
  `GameCalculatedMetrics`) exists alongside `LegacyPercentageBridge`, not in
  place of it - this is still true, even though every rule that used to call
  it has now either migrated or been retired. Six M3 rules
  (`LowEffectiveFieldGoalPercentage`, `LowFreeThrowRate`,
  `OffensiveEfficiencyProblem`, `TooManyThreePointAttempts`,
  `LowDefensiveReboundPercentage`, `HighOpponentEffectiveFieldGoalPercentage`)
  read `GameCalculatedMetricsCalculator` directly by design, as new/refined
  M3 slices. `OpponentHotFromThree` and `OurShootingInefficiency` (both M1
  rules, triggers unchanged) each had just their own percentage side migrated
  the same way - same trigger, same thresholds, same meaning, so these are
  data-source migrations, not additional M3 slices, and not a signal to
  migrate the rest of `StatRulesEngine` yet. `PerimeterDefenseProblem` and
  `InteriorDefenseProblem`, the bridge's other former M1 consumers (of
  `ThreePointPercentage` and `FieldGoalPercentage` respectively), are both
  retired (see below) rather than migrated - `StatRulesEngine` no longer
  evaluates either at all, on the bridge or otherwise. As a result,
  `LegacyPercentageBridge.ThreePointPercentage` now has **no live caller
  anywhere in `StatRulesEngine`**, and `LegacyPercentageBridge.FieldGoalPercentage`
  is called once but only assigned to an unused local (`teamFieldGoalPct`) -
  a pre-existing dead assignment, left as-is and out of scope for these
  reviews. `LegacyPercentageBridge` itself is not deleted, since it remains
  intentional M1 scaffolding per the rule above until a milestone decision
  says otherwise, not something to remove opportunistically mid-review.
- `GameFormat`/`GameTiming` are **captured as inputs only**: required on
  every API request and carried on `GameAnalysisInput`, but **not saved in
  analysis records**. `AnalysisHistoryService`'s `InputJson` snapshot covers
  level, rules profile, metadata, notes, and both `TeamStats` only, and no
  entity column or migration stores format/timing, so historical analyses
  cannot be re-evaluated for timing-aware metrics such as `EstimatedPace`.
  They are also **intentionally not yet consumed** by the rules engine,
  diagnostics, or the LLM prompt.

## Milestone roadmap

- **M2** - calculated numerical basketball metrics (facts derived from raw
  stats). Complete: M2A, M2B, M2C.
- **M3 (in progress; tag review complete)** - interpretation/findings/rules
  grounded in M2's calculated metrics. Judgments and thresholds belong here,
  not M2. The review of every pre-existing `ProblemTag` is **complete** as of
  ruleset `1.12`. Slices landed: `LowEffectiveFieldGoalPercentage`, `LowFreeThrowRate` (replaces
  `LackOfPaintPressure`'s trigger), `OffensiveEfficiencyProblem` (refined
  in place - same tag, `OffensiveRating`-based, no score-margin gate),
  `TooManyThreePointAttempts` (refined in place - same tag, rate-based
  volume gate instead of an absolute count), `LowDefensiveReboundPercentage`
  (replaces `DefensiveReboundProblem`'s trigger), `PerimeterDefenseProblem`
  retired with no replacement tag (same evidence as `OpponentHotFromThree`,
  just a weaker, non-profile-driven trigger),
  `HighOpponentEffectiveFieldGoalPercentage` (replaces `InteriorDefenseProblem`'s
  trigger - unlike `PerimeterDefenseProblem`, this signal was not already
  covered elsewhere, so it was replaced rather than retired outright),
  `TransitionDefenseProblem` retired with no replacement tag (its only
  measurable content - elevated team turnovers - was already covered by
  `TurnoverProblem`), `FoulsProblem` refined in place (same tag - the
  differential trigger was sound but under-inclusive, so an absolute
  foul-count condition was added alongside it; deliberately not migrated to
  `FoulRate`), `OurShootingInefficiency` found sound as-is (same tag, no
  trigger change) with only its calculation source migrated and its
  overclaiming "shooting" wording corrected to "Low Three Point Percentage,"
  `TurnoverProblem` refined in place (same tag - same defect and fix shape as
  `FoulsProblem`: sound differential, under-inclusive alone, an absolute
  turnover-count condition added alongside it; deliberately not migrated to
  `TurnoverRate`, a coach-facing product decision), `PaceControlProblem`
  retired with no replacement tag (its trigger was score margin only, never
  pace; `EstimatedPace` deliberately not wired in).
- **M4** - sessions/snapshots.
  - **M4A (complete)** - game sessions. See "Milestone 4A" below.
  - **M4B (complete)** - game checkpoints: capture, period-end confirmation,
    corrections, and the format lock. See "Milestone 4B" below.
  - **M4C (complete)** - read-only game review: score timeline and two-checkpoint
    comparison. See "Milestone 4C" below.
  - **Staff review (first slice)** - per-revision checkpoint verification and
    append-only observations on Game review. See "Staff review" below.
  - **Post-game summary (first slice)** - server-written summary of the recorded
    game, one per game. See "Post-game summary" below.
- **M5** - LLM/Admin integration built on the above.

## Next steps (M3)

Twelve slices complete, completing the M3 tag review, all in
`Docs/03-domain-and-rules.md`'s "Findings (Milestone 3)" section for full
rationale:

- `LowEffectiveFieldGoalPercentage` (`StatRulesEngine`) flags a low team
  effective field-goal % (M2A), gated on a minimum field-goal-attempts sample
  size so a small/zero sample can't read as "inefficient."
- `LowFreeThrowRate` replaces `LackOfPaintPressure`'s trigger. `PointsInPaint`
  does not exist anywhere in this codebase - `TeamStats` has no shot-location
  data, for either a final or a live analysis - so no rule infers paint
  scoring from points alone. `LackOfPaintPressure`'s old trigger (personal
  fouls far below the opponent's, while not leading on score) had no
  defensible connection to interior/rim pressure; `StatRulesEngine` no longer
  triggers it, but the enum member and its Admin display mapping are kept for
  already-persisted records. `LowFreeThrowRate` (M2A `FreeThrowRate`,
  FTA/FGA, with the same kind of minimum-attempts gate) is a purely literal
  finding - few free-throw attempts relative to field-goal attempts - and
  makes no claim about interior aggression or paint pressure: free throws
  arise from several situations besides paint drives, and real paint attacks
  often draw no whistle at all, so the rate cannot stand in for paint
  activity. It was appended as a new tag rather than reusing the old ordinal,
  so the same `ProblemTag` value never means two different things across a
  database's history.
- `OffensiveEfficiencyProblem`'s trigger was refined in place - same tag, no
  new enum member. It previously required BOTH losing by a score margin AND a
  low raw FG%; it now reads `OffensiveRating` (points per 100
  `EstimatedPossessions`, M2B) directly, with no score-margin gate. Unlike
  `LackOfPaintPressure`, the tag was reused rather than retired: the old
  trigger was a narrow, score-gated proxy for the same underlying concept
  `OffensiveRating` now measures directly, not something conceptually
  unrelated. It does not emit when `OffensiveRating` is unavailable (`null`,
  only when `EstimatedPossessions == 0` exactly) or when `EstimatedPossessions`
  is non-positive (a negative estimate - see the open validation question
  below - would otherwise produce a non-null but meaningless rating); one
  possessions-based minimum-sample gate covers both. `RulesProfile`'s two
  dead fields from the old trigger
  (`LossByPointsToFlagOffensiveEfficiency`/`OurLowFieldGoalPctForOffensiveEfficiency`)
  were removed rather than left unused.
- `TooManyThreePointAttempts`'s volume gate was refined in place - same tag,
  no new enum member. It previously required an **absolute** 3PA count
  (`ThreePointsAttempted >= TooManyThreeAttemptsMin`); the same raw count
  meant something different depending on total shot volume (30 of 60 shots
  is half the offense, 30 of 100 is well under a third). It now reads
  `ThreePointAttemptRate` (`3PA/FGA`, M2A) directly, gated on a
  `FieldGoalsAttempted` minimum sample; the accuracy gate (`TooManyThreePctMax`)
  is unchanged. **Important correction:** a high rate plus a below-threshold
  `ThreePointPercentage` does not prove the shot mix scores worse than the
  alternative - e.g. 30% from three is 0.9 points/attempt, which can still
  beat that team's actual two-point efficiency, and this rule has no
  two-point value to compare against. It is a coaching-judgment threshold,
  not a verdict. The coach-facing label was changed accordingly to
  "High Three Point Share With Low Three Point Percentage" (an observation).
  The same substitution was later extended to the **LLM prompt**
  (`OpenAiSuggestionClientHttp.LlmDescription`): the bare enum name
  `TooManyThreePointAttempts` reads as a resolved verdict to a model that
  only has the raw identifier to go on, so the prompt sends the neutral
  phrase for this one tag instead - every other `ProblemTag`'s prompt value
  is still its bare enum name. **The internal-identifier leak filter
  (`ExposesInternalIdentifier`) was deliberately NOT changed to match** - it
  still rejects the raw `TooManyThreePointAttempts` string if the model
  produces it, and does not treat the neutral phrase as a leak, since that
  phrase is the sanctioned coaching-language wording for this finding, not
  an internal identifier; checking the transmitted description instead of
  the raw name was tried and reverted, because it would have both missed a
  genuine identifier leak and wrongly discarded valid suggestions for using
  the approved wording. `ProblemTag.TooManyThreePointAttempts` keeps its
  original name as the stable code/ordinal for the API response
  (`AnalyzeGameMappings`) and persisted history
  (`AnalysisRecord.ProblemTagsJson`) - **only its documented meaning was
  corrected, not its literal spelling in those two places**; see
  `Docs/02-api-contracts.md` for the API-consumer-facing note. Distinct from
  `OurShootingInefficiency` (accuracy alone, no volume-share requirement) -
  see `Docs/03-domain-and-rules.md` for the full comparison.
- `LowDefensiveReboundPercentage` replaces `DefensiveReboundProblem`'s
  trigger - same test as `LackOfPaintPressure`'s retirement, opposite
  conclusion from `OffensiveEfficiencyProblem`'s/`TooManyThreePointAttempts`'s
  refinements. The old trigger
  (`opponent.OffensiveRebounds - team.OffensiveRebounds >= OpponentOffensiveReboundDiffToFlag`,
  field removed) compared two OFFENSIVE rebound counts and never read
  `team.DefensiveRebounds` at all - a team with a genuine defensive-rebounding
  problem could dodge the flag simply by also offensive-rebounding well.
  Unlike the two reused refinements (which read data at least thematically
  on-topic), this had no defensible connection to what the tag claims, so it
  was retired rather than reused - same pattern as `LackOfPaintPressure`. The
  new tag reads `DefensiveReboundPercentage` (`TeamDREB / (TeamDREB +
  OpponentOREB)`, M2B) directly: our share of available defensive-rebound
  opportunities. A minimum-opportunities gate applies, though this
  denominator (a sum of two non-negative counts) can only be non-positive
  when both terms are exactly zero, unlike `EstimatedPossessions`'
  subtraction. The finding describes a measured share only - it does not
  claim a positioning, boxing-out, or effort cause. Its bare enum name
  doesn't overclaim (unlike `TooManyThreePointAttempts`), so no Admin-label
  or LLM-prompt substitution was needed for it.
- `PerimeterDefenseProblem` is **retired with no replacement tag**. Its
  trigger (`opponentThreePointPct >= 0.36 && opponent.ThreePointsAttempted >=
  team.ThreePointsAttempted + 5`, hardcoded, bypassing `RulesProfile`
  entirely) read the exact same evidence as `OpponentHotFromThree` -
  opponent three-point percentage and volume - just more loosely: a
  non-tunable threshold and a volume gate satisfiable by as few as 5 opponent
  attempts, far short of a meaningful sample. Its name asserted a tactical
  cause ("perimeter defense") that `TeamStats` cannot establish from a
  shooting percentage alone - the same failure mode as the retired
  `LackOfPaintPressure`/`DefensiveReboundProblem` triggers. Unlike those two,
  it was **not** replaced: `OpponentHotFromThree` already is the correct,
  literal, profile-tunable observation of this same evidence, so reusing the
  ordinal or appending a new tag would only have duplicated it under a
  causally-loaded name. `StatRulesEngine` no longer evaluates
  `PerimeterDefenseProblem` under any input; the enum member and Admin
  mapping are kept for already-persisted records. The audit found no real
  coverage gap from this retirement - the narrow percentage band the old
  rule could reach that `OpponentHotFromThree` cannot was only reachable
  through the old rule's undersized sample gate, so `OpponentHotFromThree`
  was deliberately left unchanged rather than broadened to compensate.
- `HighOpponentEffectiveFieldGoalPercentage` **replaces** `InteriorDefenseProblem`'s
  trigger (`opponentFieldGoalPct >= OpponentHighFieldGoalPct`, raw/unweighted
  FG% across every shot type combined, with **no minimum-attempts gate at
  all** - the weakest sample protection of any rule in `StatRulesEngine`).
  `TeamStats` has no shot-location data to support an "interior defense"
  finding specifically, so the causal name fails the same way as the other
  retirements above. Unlike `PerimeterDefenseProblem`, though, the underlying
  signal - the opponent's overall shooting efficiency - was **not** already
  covered elsewhere (`OpponentHotFromThree` only reads three-point shooting),
  so it was replaced rather than retired outright, mirroring
  `LowDefensiveReboundPercentage`'s and `LowFreeThrowRate`'s pattern instead.
  The new tag (appended at ordinal `16`) reads the opponent's
  `EffectiveFieldGoalPercentage` (M2A via M2B - the same eFG% formula as
  `LowEffectiveFieldGoalPercentage`, crediting three-pointers at 1.5x),
  gated on a real `FieldGoalsAttempted` minimum. `RulesProfile.OpponentHighFieldGoalPct`
  was removed; the new `OpponentHighEffectiveFieldGoalPct` field's five
  per-level values (EasyBasket 0.56, Youth 0.55, Amateur 0.56, Pro 0.59,
  Amateur_Development 0.55) are **newly chosen defaults for eFG%'s scale, not
  a reuse of the old field's numbers**: eFG% runs systematically higher than
  raw FG% for any team with real three-point volume, so keeping the old
  raw-FG%-calibrated numbers unchanged would have made this trigger fire more
  easily than the retired rule did for equivalent-quality shooting. Each new
  value is a deliberate bump above the old field's corresponding value, sized
  by how much three-point volume is realistic at that level - smallest at
  EasyBasket (young players rarely shoot threes), largest at Pro (the
  highest-volume, highest-value three-point shooting) - see
  `Docs/03-domain-and-rules.md` for the full table and rationale.
  `OpponentHighEffectiveFieldGoalPctAttemptsMin` is unchanged from its
  original design and still mirrors `OurLowEffectiveFieldGoalPctAttemptsMin`'s
  per-level attempts minimums.
- `TransitionDefenseProblem` is **retired with no replacement tag**. Its
  trigger (`opponent.Points - team.Points >= LossByPointsToFlagTransition &&
  team.Turnovers >= TurnoversMinToFlagTransition`, both fields removed) read
  only score margin and an absolute team-turnover count. `TeamStats` has no
  fast-break points, points-off-turnovers, live/dead-ball turnover
  distinction, possession-sequencing, or shot-timing data to connect a
  turnover to the opponent scoring off it, let alone in transition
  specifically - a turnover creates an opportunity, not proof of a converted
  possession, and score margin has many causes unrelated to transition
  defense. The only measurable fact the trigger used - elevated team
  turnovers - is already covered by `TurnoverProblem`'s own,
  already-reviewed, differential-based rule (`team.Turnovers -
  opponent.Turnovers >= TurnoverDiffToFlag`), which is unchanged by this
  retirement. Same pattern as `PerimeterDefenseProblem`: the measurable
  content is redundant with an existing finding, so nothing replaces it -
  no renamed turnover- or score-margin-based tag was added.
- `FoulsProblem`'s differential trigger (`team.PersonalFouls -
  opponent.PersonalFouls >= FoulsDiffToFlag`) was reviewed and found
  **directionally sound** - unlike every other rule reviewed in this
  document, a foul count directly supports a foul finding with no inferential
  leap, and it already read no causal or score information. It was found
  **under-inclusive**, though: reading only the gap between two counts means
  a genuinely foul-heavy game on both sides (e.g. 20 fouls to 17, diff 3)
  never fired, however high the absolute total climbed, as long as the
  opponent kept pace. A second, independent condition -
  `FoulsHighCountToFlag`, a plain absolute foul count - was OR'd into the
  same tag to close that gap; this is a strict expansion (everything that
  fired before still fires) refined **in place, same tag, no new enum
  member**, matching the reused-trigger pattern of
  `OffensiveEfficiencyProblem`/`TooManyThreePointAttempts` rather than a
  retirement. `TeamCalculatedMetrics.FoulRate` (M2B, fouls per opponent
  estimated possession) was deliberately **not** adopted: the demonstrated
  gap is fully solved within the count domain, `FoulRate`'s unit is far less
  natural for a coach than a plain foul count, and it would import the same
  non-positive-`EstimatedPossessions` edge case `OffensiveEfficiencyProblem`
  already guards against, for no offsetting benefit. **The differential is
  retained as-is, unchanged, for backward compatibility and because it still
  detects a real relative imbalance - it is NOT normalized by elapsed game
  time or possessions.** Comparing both teams' foul counts at the same
  moment is not the same as accounting for how much of the game that moment
  represents: a five-foul gap after five minutes is not equivalent to a
  five-foul gap after forty, and `StatRulesEngine.Evaluate` has no
  `GameFormat`/`GameTiming` access to tell the two apart (an engine-wide
  limitation, not specific to this rule). The differential still permits an
  early **5-0** result to trigger `FoulsProblem` at Amateur level, exactly as
  before this refinement - this was not changed. Early-live-game confidence
  for this and every other count/rate-based rule remains an open, unresolved
  general concern, not something this refinement closes.
  `FoulsHighCountToFlag`'s five per-level values are explicit project
  defaults chosen for this review, not a universal coaching standard.
- `PaceControlProblem` is **retired with no replacement tag** (ruleset
  `1.12`). Its trigger (`Math.Abs(team.Points - opponent.Points) >= 15`,
  hardcoded, bypassing `RulesProfile`) read only the score margin - no
  possessions, tempo, or timing - so it never measured pace or either team's
  control of it, and being absolute it also fired for a team **leading** by
  15+. The margin is still reported unchanged as `GameDiagnostics.PointsDiff`
  (persisted and sent to the LLM), so nothing was lost. The enum member
  (ordinal `12`), its name (API string), and its Admin label are kept for
  historical records; new analyses never emit it or send it to the LLM.
  **`EstimatedPace` remains a descriptive metric and was deliberately not
  wired in as a replacement**: `StatRulesEngine.Evaluate` has no
  `GameFormat`/`GameTiming` (its two-argument metrics call always yields
  `EstimatedPace == null`), and a future "fast"/"slow" finding needs both a
  **meaningful comparison baseline** and **sufficient data**. On baseline:
  pace is one shared game-level value, so team-vs-opponent comparison is
  meaningless; its unit is possessions per team scaled to *this format's*
  regulation length (per 40 for 4x10, per 48 for 4x12), so one number means
  different tempos across formats; `GameFormat` is independent of `Level`;
  and there is no calibrated per-level norm, saved team history (M4), or
  coach-stated target tempo. On data: pace is extrapolated with no minimum
  sample, so early live values swing wildly (2 possessions per side after 30
  seconds of a 4x10 game reads as 160). Even with both in place, a tempo
  finding must describe measured tempo against that baseline only - never
  claim either team "controlled" the pace.
- `AnalysisHistoryService.RulesetVersion` was bumped ten times across these
  twelve slices (`1.2` -> `1.3` for `LowFreeThrowRate`, `1.3` -> `1.4` for
  `OffensiveEfficiencyProblem`, `1.4` -> `1.5` for `TooManyThreePointAttempts`,
  `1.5` -> `1.6` for `LowDefensiveReboundPercentage`, `1.6` -> `1.7` for
  `PerimeterDefenseProblem`'s retirement, `1.7` -> `1.8` for
  `InteriorDefenseProblem`'s retirement/replacement, `1.8` -> `1.9` for
  `TransitionDefenseProblem`'s retirement, `1.9` -> `1.10` for
  `FoulsProblem`'s refinement, `1.10` -> `1.11` for `TurnoverProblem`'s
  refinement, `1.11` -> `1.12` for `PaceControlProblem`'s retirement) to mark
  each change.

`OpponentHotFromThree` was reviewed against the same criteria and found
already sound: a measured opponent shooting result gated on a minimum
three-point-attempts sample, reading only opponent data, with no score,
foul, or other causal input, and a coach-facing label/LLM value that were
already plain observations. Only its percentage side was migrated off
`LegacyPercentageBridge` onto the M2A `ThreePointPercentage` already exposed
per-side by `GameCalculatedMetricsCalculator` - an identical formula
(including the same zero-attempts-means-`0.0` convention), so no trigger,
threshold, tag, or `RulesetVersion` change was needed for it.

`OurShootingInefficiency` was reviewed the same way and reached the same
"sound as-is" conclusion, but with one real defect: despite its broad name,
the trigger reads three-point percentage only (`ThreePointsMade`/
`ThreePointsAttempted`), gated on a `3PA` minimum, never overall FG%/eFG% -
"Our Shooting Inefficiency" overclaimed general shooting struggles the data
never measured. Unlike `TooManyThreePointAttempts` (a threshold-judgment
correction) or the retirements above (a data-connection failure), this was a
pure naming defect on an already-correct trigger. Fixed with the same
two-layer wording substitution already established for
`TooManyThreePointAttempts`: the Admin label (`ProblemTagDto`) changed from
"Our Shooting Inefficiency" to "Low Three Point Percentage", and the LLM
prompt value (`OpenAiSuggestionClientHttp.LlmDescription`) now returns "Low
three-point percentage" instead of falling through to the raw enum name.
`ExposesInternalIdentifier` (the leak filter) was **not** changed - it still
checks `tag.ToString()` for `OurShootingInefficiency`, so the raw enum name
is rejected if a model produces it, while the neutral phrase is never
mistaken for a leak - the same separation of "what the prompt sends" from
"what the filter rejects" already in place for `TooManyThreePointAttempts`.
`ProblemTag.OurShootingInefficiency` (ordinal `3`) is unchanged - no new enum
member, since renaming a sound finding does not change what the existing
ordinal means across history. Its percentage side was also migrated off
`LegacyPercentageBridge` onto the M2A `ThreePointPercentage` (an identical
formula), the same data-source migration pattern as `OpponentHotFromThree`.
No trigger, threshold, tag, or `RulesetVersion` change was needed.

`TurnoverProblem` was reviewed with the same defect this review already
found and fixed for `FoulsProblem`: the differential trigger
(`team.Turnovers - opponent.Turnovers >= TurnoverDiffToFlag`) was
directionally sound (a turnover count directly supports a turnover finding,
no causal or score input read) but under-inclusive, since it can hide a
turnover-heavy game on both sides (e.g. 22 turnovers to 19, diff 3, never
fired). Fixed identically: a second, independent absolute-count condition,
`TurnoverHighCountToFlag`, was OR'd in - a strict expansion, everything that
fired before still fires. Its five per-level values (EasyBasket 16, Youth
18, Amateur 20, Pro 22, Amateur_Development 19) are explicit project
defaults for this review, not a universal standard, scaled the same way
`FoulsHighCountToFlag`'s were. `TeamCalculatedMetrics.TurnoverRate` (M2B,
turnovers per own estimated possession) was deliberately **not** adopted -
this was an explicit product decision, not an oversight: the coach-facing
finding stays in understandable turnover counts, `TurnoverRate` remains
available for diagnostics/comparisons/later analysis without being wired
into this rule, and the demonstrated gap is fully solved within the count
domain. The differential's retained low-absolute-total boundary (an early
5-0 turnover result still fires at Amateur level, unchanged by this
refinement) is **not** sample protection and **not** normalized by elapsed
time or possessions - `StatRulesEngine.Evaluate` has no `GameFormat`/
`GameTiming` access at all, so early-live-game confidence remains an open,
unresolved concern for this and every other count/rate-based rule, exactly
as documented for `FoulsProblem`. Admin label ("Turnover Problem") and the
LLM prompt's bare enum name were reviewed and left unchanged: unlike
`OurShootingInefficiency`'s old label, "turnover problem" does not misname
either branch of the expanded trigger, so no wording substitution was
needed. `RulesetVersion` was bumped (`1.10` -> `1.11`) because the
`TurnoverHighCountToFlag` expansion is an observable behavior change.

**`ProblemTag` additions must always be appended, never inserted.**
`AnalysisRecord.ProblemTagsJson` persists tags as a raw integer array
(`System.Text.Json`'s default enum encoding, read back by
`ProblemTagDto.MapTag(int)` in `CoachHoopsAI.Admin`) - inserting a new member
earlier in the enum reassigns the ordinals, and therefore the meaning, of
every tag after it in already-persisted analysis records. (The API's own
`AnalyzeGameResponse.ProblemTags` uses `.ToString()` instead and is
unaffected by ordinal position - only the persisted history path is ordinal-
sensitive.)

Further M3 work should keep introducing findings grounded in M2's calculated
metrics (`TeamCalculatedMetrics`/`GameCalculatedMetrics`), not on the legacy
`LegacyPercentageBridge` percentages most of `StatRulesEngine` still uses.

**The M3 review of the existing `ProblemTag` set is complete** (ruleset
`1.12`): every tag that existed before M3 was checked against what the
current box-score model can actually establish, and each was refined in
place, found sound, replaced, or retired - see the summary table in
`Docs/03-domain-and-rules.md` ("M3 tag review - complete"). New findings
should be held to the same standard: describe a measured result, never an
asserted cause. **`EstimatedPace` (M2C) measures tempo and stays a
descriptive metric** - no finding reads it today, and a "fast"/"slow"
judgment must not be added until a meaningful comparison baseline and
sufficient live-sample data exist (see the `PaceControlProblem` entry
above).

Two input edge cases surfaced during the M2 review are open questions, not
confirmed defects or completed fixes - worth a decision before M3 relies on
these values:

- Box-score input that passes today's API validation can still produce a
  negative `EstimatedPossessions` (no validation rule relates
  `OffensiveRebounds` to `FieldGoalsAttempted`/`Turnovers`/`FreeThrowsAttempted`).
  The underlying validation policy is still unresolved - but
  `OffensiveEfficiencyProblem` (see above) now explicitly guards against a
  non-positive `EstimatedPossessions` before trusting `OffensiveRating`, as
  one rule-level mitigation, not a fix to the input itself.
- `GameTiming.ElapsedGameTime` has no defensive clamp for a clock value that
  exceeds its period length; the API blocks this via a cross-field validator,
  but a Domain/Application caller that builds `GameTiming` directly is not
  protected the same way.

Live-sample confidence (how much a metric like `EstimatedPace` should be
trusted early in a game, before enough of it has been played) is also still
an open, unaddressed concern - not resolved by M2A/M2B/M2C. `FoulsProblem`'s
review (above) surfaced a concrete instance of the same general concern in
`StatRulesEngine`: its differential trigger still permits an early 5-0 foul
result to fire at Amateur level, because the rule has no access to
`GameFormat`/`GameTiming` and cannot tell an early, thin sample from a
full-game one. That trigger was deliberately left as-is rather than expanded
into timing-aware logic - fixing it properly would mean threading
`GameFormat`/`GameTiming` through `StatRulesEngine.Evaluate` for every rule,
not a single-slice change.

## Milestone 4A - implemented architecture

Full detail is in `Docs/ADR-0005-game-sessions.md`, `Docs/02-api-contracts.md`
("Game sessions"), and `Docs/06-validation.md`.

- Domain: `CoachHoopsAI.Domain.GameSessions` - `GameSession` (`Id`,
  `CreatedUtc`, `UpdatedUtc`, `Details`), `GameSessionDetails`, `TeamSide`
  (`Home`/`Away`), `NeutralSiteStatus` (`Unknown`/`Yes`/`No`).
- **My team is an explicit stored side**, never a name and never display
  order. `MyTeamName`/`OpponentTeamName` are derived on read. Do not
  reintroduce "team vs opponent" name fields as the source of truth for
  sessions.
- `NeutralSite` `Unknown` is distinct from `No`, and an omitted value means
  `Unknown`. A neutral-site game still has a designated Home and Away team.
- Session enums are persisted **by name** (`HasConversion<string>()`), unlike
  `ProblemTag`'s ordinal JSON in analysis history.
- Sessions reuse `GameFormat` and `GameFormatDtoValidator` and have **no
  `Level`**. `GameDate` is a `DateOnly`; Admin prefills it with the browser's
  local date via a collocated JS module.
- Persistence: a mutable `GameSessions` table (migration
  `20261120171329_AddGameSessions`). `Analyses` stays append-only and is **not
  linked** to sessions yet.
- API: `POST`/`GET`/`GET {id}`/`PUT {id}` on `/api/game-sessions`. `PUT` is a
  full, last-write-wins replacement of the details. Since M4B, a change to the
  format's time structure returns `409` once the game has a checkpoint.
- Admin: `/admin/games`, `/admin/games/new`, `/admin/games/{id}` (plus links to
  the M4B Checkpoints and M4C Game review pages).

## Milestone 4B - implemented architecture

Full detail is in `Docs/ADR-0006-game-checkpoints.md`, `Docs/02-api-contracts.md`
("Game checkpoints"), and `Docs/06-validation.md`.

- Domain: `CoachHoopsAI.Domain.GameCheckpoints`:
  - `GameCheckpoint` (`Id`, `GameSessionId`, `Source`, `CreatedUtc`,
    `CorrectedUtc`, `Entry`)
  - `CheckpointEntry` (`Timing` as a `GameTiming`, `HomeScore`/`AwayScore`,
    `HomeStats`/`AwayStats`)
  - `CheckpointTeamStats` (the `TeamStats` counts, **nullable** - `null` means
    unknown, never zero)
  - `CheckpointSource` (`Manual`/`PeriodEnd`, by name)
  - `CheckpointRules` (`ValidateTiming` against a `GameFormat`, `InGameOrder`)
- Scores and stats are stored per **Home/Away side, never "my team"**. MyTeam is
  only the coach's perspective. Period, clock, and both scores are enough; the
  **score is authoritative** (box-score `Points` and `2*FGM+3PM+FTM`, when known,
  must equal it).
- **One checkpoint per game, period, and clock** (a unique index). An equal
  repeat save returns the existing checkpoint (`200`). Different data at an
  occupied moment is `409` with `existingCheckpoint`. Corrections are explicit
  (`PUT`) and keep `Id`/`Source`/`CreatedUtc`.
- Game order is period, then clock descending. End of Q2 and start of Q3 are
  distinct moments.
- Period-end capture is a per-game setting (`PeriodEndCaptureEnabled`, default
  on, coach-controlled, never inferred from a level). `PeriodEnd` saves are 0:00
  only and are rejected (`409`) when it is off; manual capture always works.
- **Format lock.** `GameSessions.FormatLocked` is set by the first checkpoint,
  in its transaction, and never cleared. After that, `RegulationPeriods`,
  `RegulationPeriodMinutes`, and `OvertimePeriodMinutes` cannot change; `Name`
  and other details can.
  - Race safety: checkpoint writes claim the session row with
    `UPDATE ... SET FormatLocked = 1 WHERE <format = validated format>`. No
    match means re-validate, so a checkpoint never commits under a different
    format.
  - Session updates carry `FormatLocked` as an EF concurrency token, and a
    conflict means re-read and re-check.
  - Verified on SQL Server with RCSI off and on. Do not replace this with an
    in-process lock, and do not drop the token or the claim's format predicate:
    the negative-control runs showed the SQL Server tests fail without either.
- Persistence: migration `20261120191818_AddGameCheckpoints`. Its
  `PeriodEndCaptureEnabled` column default was hand-edited to `true` so that
  existing games get the default.
- API: `GET`/`POST` `/api/game-sessions/{sessionId}/checkpoints`, and
  `GET`/`PUT` `.../checkpoints/{checkpointId}`.
- Admin: `/admin/games/{id}/checkpoints` (Save checkpoint, Confirm end of
  period, correction, list in game order). The game form has the period-end
  opt-out and disables the locked format fields.
- Confirmed implementation decisions (reviewed and kept after M4B):
  - unknown box-score counts stay unknown (`null`), never zero
  - the made-shots score check runs only when all three of FGM, 3PM, and FTM
    are present
  - a period-end checkpoint stays at 0:00 when corrected; only its period can
    change
- **Accepted limitation: the permanent format lock.** There is no checkpoint
  delete and the lock is never cleared. Concrete consequence: a coach who saves
  checkpoints under the wrong format has to **create a replacement game**, then
  re-enter its details and checkpoints. The old game cannot be re-formatted.
- Other known gaps, left for later milestones:
  - whole-second clock only
  - no rising-score check when saving checkpoints (the M4C review flags
    decreases instead)
  - last-write-wins corrections (superseded by Staff review: a correction now
    names its revision, and a stale one is a `409`)
  - checkpoints are not linked to analyses

## Milestone 4C - implemented architecture

Full detail is in `Docs/ADR-0007-game-review.md`, `Docs/02-api-contracts.md`
("Game review"), and `Docs/03-domain-and-rules.md`.

- **Calculations live in the Domain** (`CoachHoopsAI.Domain.GameReview`,
  `GameReviewCalculator`), as pure functions of the game's stored
  `GameFormat`/`MyTeam` and its checkpoints. They are served read-only by
  `GET /api/game-sessions/{id}/review` and `.../review/comparison?first=&second=`.
  Admin (HTTP-only, no project references) formats results and **must not
  recompute them**, so every frontend shows the same numbers. No persistence, no
  migration, no analysis generation.
- Elapsed game time reuses `GameTiming.ElapsedGameTime` under the stored (locked)
  format. Overtime and non-quarter formats follow; end of a period and start of the
  next stay distinct rows, 0:00 apart.
- The timeline holds saved checkpoints in game order. Gaps between them are
  unobserved play (shown as "since previous"), never interpolated.
- A comparison takes any two distinct checkpoints of one game and is always in
  game order. My team's margin is My team's score minus the opponent's.
- **Decreasing scores**: if either cumulative score is lower at the later
  checkpoint, both recorded scores are shown and the coach is asked to review the
  entries. Interval points and the margin change are null/withheld - never a
  negative "points scored".
- **Interval box score**: a count only when both endpoints recorded it for the
  **same side** (`Known`). Otherwise it is `Unknown` (never zero) or `Decreased`
  (flagged). FG%/3P%/FT% come only from valid interval makes and attempts:
  attempts > 0 and makes <= attempts, or the status is `NoAttempts`/`Unknown`/
  `Inconsistent`. Full precision; display rounds.
- Acceptance case (My team = Away; Q3 6:00 Home 50 / Away 40, Q3 4:00 Home 52 /
  Away 52; selected in either order): 2:00 elapsed, Away 12, Home 2, from down 10
  to tied (+10). It is covered in the Domain, Application, API, and browser checks.
- Admin: `/admin/games/{id}/review`, linked from the games list, the game page,
  and the Checkpoints page. The two selected checkpoints are kept in the URL
  (`?a=&b=`), so reload and Back-after-correction show the saved data.
- **Game completion is not established - do not infer it.** `GameFormat` has no
  tie/overtime rule (`OvertimePeriodMinutes` > 0 is only a length) and
  `GameSession` has no status. A 0:00 checkpoint establishes "End of Q4"/"End of
  OT1" only. The review shows the latest recorded score, never "Final", "won by",
  or "Game over", and does not assume a tie means overtime. An unreleased
  `gameEnded`/`EndsGame` was removed for this reason; a real "final" needs stored
  state (e.g. a coach-confirmed result), not a checkpoint heuristic.
- Coach-facing layout (Admin, `GameReview.razor` + `.razor.css`): summary card
  (matchup, latest score, Data check summary), "How the game developed" (timeline
  with explicit unobserved gaps from the API's `sincePreviousSeconds`, comparison
  in a sticky side panel on desktop, a bottom selection bar on a phone), then
  "What the coaches saw" (observations). Presentation only - no new numbers.
- The opt-in SQL Server test harness (`SqlServerTestDatabase`) uses a 60s connect
  timeout and `PoolBlockingPeriod.NeverBlock`. A ~15s login stall on the dev server
  had cascaded into all 12 cases failing at once. Do not revert to the defaults.

## Staff review (first slice after M4C) - implemented architecture

Full detail is in `Docs/ADR-0008-staff-review.md` and `Docs/02-api-contracts.md`
("Staff review").

- **Verification is per checkpoint revision, and its status is derived, never
  stored.** `GameCheckpoint.Revision` starts at 1, and every correction that
  changes the entry increments it (`Corrected(...)`). A verification stores the
  revision it checked (`VerifiedRevision`/`VerifiedUtc`), and the status is
  `NotVerified`, `Verified`, or `ChangedSinceVerified`. A correction never
  clears anything, so do not add "reset verification on correction" logic. The
  revision comparison already does it, and race-free.
- Verify sends the revision the client displayed
  (`PUT .../checkpoints/{id}/verification`); a stale revision is `409` with
  `currentCheckpoint`. The repository write is one conditional
  `UPDATE ... WHERE Revision = @checked`. **Do not drop that predicate**: the SQL
  Server negative control showed the RCSI-on race test fails without it, because
  the service's pre-check reads the old committed revision.
- **A correction names the revision the coach opened** (`PUT
  .../checkpoints/{id}` requires `revision`). If it is no longer current, nothing
  is written: `409` with `currentCheckpoint` (`CheckpointSaveStatus.RevisionConflict`).
  A lost write race (`RevisionChanged`, from the repository check + `Revision`
  concurrency token) is re-read and reported the same way. **Never replay a stale
  correction.** Only exception, also writing nothing: if the current data already
  equals the entry, it is `Unchanged` (safe retry). Admin keeps the coach's input and
  three-way merges opened / recorded now / draft per field (`CheckpointMerge`):
  untouched -> recorded, only theirs -> theirs, same change -> kept, different
  changes -> explicit choice required. The moment is one field. The merged draft
  is loaded into the form on the recorded revision and saved only via Save
  correction (normal validation); a further change before that is a fresh
  conflict against the draft.
- **Observations are retry-safe via a client-generated `operationId`**, unique per
  game in the DB. Same id + same content -> `200` with the original; same id +
  different content -> `409` with `existingObservation`; a new id is a new
  observation even with identical text. Admin reuses the id only to retry a
  submission whose outcome was unknown.
- **Staff verification is distinct from period-end confirmation.** "Confirm end
  of Q*n*" is a capture action (`Source = PeriodEnd`); it never verifies. The UI
  uses "Verify"/"Verified" for staff checking.
- Observations (`GameObservations` table) are **append-only** (no edit/delete) and
  their `AuthorName` is **self-declared**: the API returns `authorVerified: false`
  and Admin shows "name not verified". Verifications record **no person**. Do not
  present a typed name as a verified identity; authenticated attribution waits on
  a staff-identity decision (open).
- Migration `20261202190816_AddStaffReview`: `Revision` default hand-edited to `1`
  (existing checkpoints = revision 1, not verified), nullable verification
  columns, `GameObservations` (with `OperationId` and its unique index).
- Staff Review is a **local prototype**. Verification covers checkpoint data
  only (moment, scores, box score). Sign-in and team roles are a separate
  implementation; keep the "name not verified" label until then.
- Admin: Game review shows the summary, per-row Data check badge + Verify +
  Correct (opens `/admin/games/{id}/checkpoints?edit=&returnUrl=`, only this
  game's review accepted as `returnUrl`), an unverified-endpoint note on
  comparisons, and the observations section. Admin never computes statuses.
- Not in this slice: AI summaries, questionnaires, priority approval, practice
  planning, pre-game follow-up; no bulk "verify all" (deliberate).

## Guided stretch review (first guided post-game review) - implemented

Full detail is in `Docs/ADR-0009-guided-stretch-review.md` (questions, draft wording)
and `Docs/ADR-0010-stretch-review-save-resume.md` (save and resume). Committed in
`38a6f03`.

- **Review this stretch** on a Game review comparison opens a guided review of that
  pair (`Components/Pages/Admin/StretchReview.razor`). One predefined question, "What
  stood out in this stretch?", with checkboxes, an optional follow-up for "We were
  slow getting back", Other, "I'm not sure", and Skip. Choice ids are stable and
  validated in the Domain (`StretchQuestions`/`StretchAnswers`, `Domain.StretchReviews`);
  Admin's `Models/StretchReview.cs` holds the labels and wording.
- The draft is **deterministic** (`StretchDraftBuilder`), built only from the API's
  `StretchEvidence` and the answers. It describes recorded change only - never a cause,
  a judgment, or the game ending. Observations are shown as **"not linked to this
  stretch"** with their writer and "name not verified", unmerged. The draft says the
  comparison cannot by itself establish a cause; it never claims only two scores exist
  or that the stretch was unobserved.
- **Saving is explicit (ADR-0010).** Opening, answering, and previewing write nothing;
  only **Save draft** writes. **One shared draft per game and pair** (`StretchPair`
  normalizes the order; unique index), listed on Game review under **Saved stretch
  reviews** (Up to date / Data changed since saved / Checkpoint deleted). The page
  shows *Not saved* / *Unsaved changes* / *Saved draft* (`#stretch-save-state`). Drafts
  have **no author and no approval status**; keep it that way until staff sign-in.
- **The evidence is derived on the server, never taken from the client**: team names,
  format, both checkpoints' id/revision/verification status/moment/score, the
  comparison values, and all observations, with a canonical SHA-256 `Fingerprint()`.
  The draft text is not stored; it is rebuilt from saved answers + saved evidence.
  Interval box-score counts are not in the evidence (a box-score correction still
  changes it via the revision).
- **A save checks both the version and the evidence** (`PUT .../stretch-reviews/pair`):
  same `operationId` as the stored version -> retry (`200`, or `409 OperationIdReused`
  for different content); version != `expectedVersion` -> `409 DraftConflict`; missing
  checkpoint -> `409 CheckpointMissing`; fingerprint != `reviewedEvidenceFingerprint`
  -> `409 EvidenceChanged`. The update is one conditional
  `UPDATE ... WHERE Version = @expected`. **Do not drop that predicate**: the SQL Server
  negative control fails without it (RCSI off and on). Do not let a retry overwrite a
  newer save, and do not accept evidence from the client.
- **The write re-checks the evidence while holding its rows**: one transaction claims
  the game's session row, then both checkpoint rows (no-op conditional `UPDATE`s),
  re-derives the evidence (`StretchEvidence.ForPair`), and writes only if the
  fingerprint is unchanged. Every evidence writer takes one of those locks
  (checkpoint writes and observation adds claim the session row; game updates update
  it; verify/delete lock the checkpoint row), so a change commits either before the
  write (refused) or after it (reopened draft shows `Changed`). **Do not drop the
  re-check or either claim, and keep the session-then-checkpoint order**: the
  boundary tests (`StretchReviewEvidenceBoundarySqlServerTests`) fail without each,
  and claiming checkpoints first deadlocks with a correction.
- **Refreshing is explicit and replaces nothing**: on reopen, a changed evidence is
  listed (what changed) with the saved version kept readable; Preview reads the
  current data with the answers kept, and only a later save replaces the saved draft.
  A deleted checkpoint leaves the draft readable but not refreshable (no FK from drafts
  to checkpoints).
- **A preview never outlives its data**: Preview re-reads the pair first; a change
  while a preview is shown withdraws it (answers kept); another selected pair closes
  the review. An open review is in the URL (`&stretch=true`); unsaved answers are not.
- Migration `20261202210211_AddStretchReviewDrafts` (new `StretchReviewDrafts` table
  only). No Admin test project exists; the Admin flow is covered by browser checks.

## Post-game summary (first slice) - implemented, uncommitted

Full detail is in `Docs/ADR-0011-post-game-summary.md` and `Docs/02-api-contracts.md`
("Game summary").

- **Written on the server with fixed rules** (`Domain.GameSummaries`:
  `GameSummaryEvidence.For` over `GameReviewCalculator.Timeline`/`Compare`, then
  `GameSummaryWriter`, `Generator = "rules-1"`). It describes recorded scores, margins
  and counts only: never a cause, a winner, a "run", or a final score - an End of Q4
  checkpoint is still "the latest recorded score". The text is **stored as written**.
  No OpenAI yet; a later phrased version may only phrase these facts, with this text
  as the fallback.
- **One saved summary per game** (`GameSummaries`, unique on `GameSessionId`,
  migration `20261204142552_AddGameSummaries`), versioned; created from **one**
  checkpoint or more. `PUT .../summary` with `operationId` + `expectedVersion`:
  `AlreadySaved` (retry), `SummaryConflict`, `NoCheckpoints`, `Unchanged` (fingerprint
  equal - **nothing written, version and change note intact**), else `Created`/`Updated`.
- Box score = the **latest checkpoint's** counts, missing kept "not recorded" (never
  borrowed from an earlier checkpoint). Margin changes: the two largest one-direction
  runs, in game order, none with fewer than 3 checkpoints - a ranking, not a threshold.
  Partial periods are labelled "Q4 through 1:12 remaining".
- **Staleness is revision-exact**: the fingerprint covers game details, every
  checkpoint's id/revision/moment/score and the latest box score, so **any correction
  makes the summary stale**. A stale summary stays readable; a refresh stores a change
  note (with `TextChanged`) that stays until the next successful refresh.
- **Verification is never in the text or the fingerprint.**
  - **The stored snapshot** (`verificationAtSave`) is captured while the summary is
    prepared: it comes from the service's read, before the write transaction, and is
    kept for reference only. The in-transaction re-check keeps its revisions current
    but does not check verification, so a verification that commits in between is not
    in the snapshot.
  - **What coaches see** is current and revision-matched: it is read on every request
    and checked against the **revision the summary used**
    (`GameSummaryVerification.Current`). Verifying a newer revision never makes the
    older saved text look verified.
- **Save boundary**: the write claims **only the game's session row**, re-reads and
  re-derives the evidence in the transaction, and writes only if the fingerprint is
  unchanged (`UPDATE ... WHERE Version = @expected` for a refresh); on `EvidenceChanged`
  the service starts again (max 3, then `EvidenceKeptChanging`). Checkpoint rows are
  not claimed - verification is the only supported writer without the session row,
  and it is not evidence. **Do not drop the claim, the re-check, or the version
  predicate**: the SQL Server negative controls fail without each. Any new writer of
  checkpoint or game data must take the session row first.
- Observed with `READ_COMMITTED_SNAPSHOT` off:
  - Verification waits for an in-flight summary save, because its service reads the
    session row first.
  - A save can wait for **another game's** open correction. The waiting statement is
    the checkpoint list read (`GameCheckpointRepository.ListAsync`). It waits only
    when the optimizer scans `PK_GameCheckpoints` on a near-empty table: 2 games scan,
    while 50 or 300 games seek
    `IX_GameCheckpoints_GameSessionId_Period_ClockRemainingSeconds` and do not wait.
  - If the save already holds its session row, the waiting read is the in-transaction
    re-read, so that game's writers queue behind the save.
  - Both complete; no deadlock was seen in the stress test. No deadlock retry exists.
  - **No fix was made**: the query is shared and pre-existing, and the wait is seen
    only at test scale. See ADR-0011, "Waits and deadlocks".
- Admin: compact `GameSummaryCard` on Game review (latest score and time first, then
  margin changes, data check now, View full summary / Refresh) and
  `/admin/games/{id}/summary`.

## Competition feeds (first slice) - implemented, committed in `75a13db`

Full detail is in `Docs/ADR-0012-competition-feed-mappings.md` and
`Docs/02-api-contracts.md` ("Competition feeds").

- **Owner back office** at `/owner/competition-feeds` (nav: **Feeds (owner)**). Owners
  list, add, edit, enable and disable competition feed mappings.
- **A mapping stores identifiers only**: competition name, country, optional season,
  provider id, and the provider's external competition id. It never holds a URL, host or
  credential.
  - The external id allows letters, digits and `. _ : -` only, so it can never act as a
    URL or path.
  - Unique on (`ProviderId`, `ExternalCompetitionId`, `Season`). "No season" is stored as
    `""`.
  - Edits and switches are version-conditional (`UPDATE ... WHERE Version = @expected`)
    and are never replayed. Migration `20261204181537_AddCompetitionFeedMappings`.
- **Providers are server configuration** (`CompetitionFeeds:Providers`, keyed by id:
  `DisplayName`, optional https `BaseUrl`, validated at startup).
  - The API returns only id, name and connection status, never the endpoint or a
    credential.
  - New providers and mappings need no release.
- **`Enabled` (the mapping's switch) is never the provider's connection status.** The
  status is derived on every read and never stored: `NoIntegration` (configured, no
  integration code), `CredentialsMissing`, `Ready` (see the fixture preview below), or
  `NotConfigured`. Keep them as separate fields and columns.
- **Owner access is interim and server-side.**
  - `/api/owner/...` requires the `Owner` policy: `Authorization: OwnerKey <key>`,
    matched by SHA-256 against `OwnerAccess:Owners` in configuration. No owners
    configured means `401`.
  - Admin holds the key per Blazor circuit in server memory (`OwnerSession`), never in a
    cookie or browser storage.
  - No other endpoint uses the policy; existing coach endpoints stay open
    (unauthenticated).
  - The key never reaches a response. Owner routes have their own exception handler that
    returns a plain `500`, because the Development exception page echoes request headers.
    Admin error messages never include response bodies. Do not remove either.
    `Api.Tests/Host/OwnerRouteErrorResponseTests` (the built API as a child process in
    Development) fails without the handler.
  - Mappings record no author. Replace this with staff sign-in when staff identity is
    decided (still open).
- Automatic checkpoint imports and post-game summary changes are out of scope.

## BALLDONTLIE fixture preview - implemented, uncommitted

Full detail is in `Docs/ADR-0013-balldontlie-fixture-preview.md` and
`Docs/02-api-contracts.md` ("Fixture preview").

- **Read-only, owner-only, nothing stored.** `GET .../competition-feeds/{id}/fixtures?date=`
  and `.../fixtures/{fixtureId}`, shown under **Preview fixtures** on the owner page. Not
  linked to games. **Checkpoints, observations and summaries stay manual**; do not add an
  import from this preview without a milestone decision.
- **Configuration.** A provider entry gains `Integration` (`BallDontLie`) and `ApiKey`
  (user secrets or environment only:
  `CompetitionFeeds:Providers:balldontlie:ApiKey`). `appsettings.json` ships `balldontlie`
  without a key. `BaseUrl` is `https`, or `http` on loopback only (for a local stand-in).
  Status: `CredentialsMissing` / `Ready` come from the configuration, not a live call.
- **The key stays on the server**: sent as the raw `Authorization` header only to the
  configured host; no redirects; the typed client's HTTP logging removed; failures log the
  exception type only; refusals never pass on provider content. Only `nba` (`v1/`) is
  supported; game ids must be numeric before anything is sent.
- **Unknown stays null**: scores before play, the clock unless in progress in `m:ss`
  form, the period before play.
- **Polling**: Admin polls every 20 s while a fixture is followed, and stops at a settled
  state (`Final`, `Postponed`, `Canceled`, `Abandoned`), on stop, close, sign-out,
  disposal, or a fatal refusal. **`429`**: `FeedRateLimitGate` (singleton, per provider,
  in memory) pauses the provider for `Retry-After`, or 60 s, capped at 5 min, and sends
  nothing meanwhile; the API answers `429 ProviderRateLimited` with `Retry-After`, and
  Admin waits at least that long.
- **Not run against the real BALLDONTLIE API** (no key on the build machine). Unit tests
  plus a browser check against a loopback stand-in only.

## Decisions that must survive a fresh conversation

- M2's calculated metrics (complete: M2A/M2B/M2C) are not wired into rules,
  diagnostics, the LLM prompt, Admin, persistence, or API responses - wiring
  them in is M3+ work, not a leftover M2 task.
- Do not introduce basketball judgments or thresholds while implementing
  numerical metrics (M2 is facts; M3 is judgment). This applies to any future
  calculated-metric work, not just the completed M2A/B/C.
- Do not round internally - compute at full precision; presentation/display
  owns formatting and rounding.
- Preserve backward compatibility unless a milestone explicitly changes it.
  (The Milestone 1 raw-stat contract break was a one-time, explicitly-approved
  exception for a local-development app with no external consumers - it is
  not a standing policy to skip compatibility.)
- Prefer sensible default formulas over a formula-configuration system for
  new calculated metrics (this guided M2A/B/C). `RulesProfile`'s threshold
  configurability is a separate, already-existing pattern meant for M3's
  judgments - not a reason to add configurability to metric formulas
  themselves.

## Architecture rules

- Preserve the Clean Architecture layer boundaries (API -> Application ->
  Domain; Infrastructure and Persistence implement Application interfaces).
  See `Docs/01-architecture.md`.

## Workflow

- Run the relevant test project(s) after code changes (`dotnet test
  CoachHoopsAI.<Project>.Tests`, or `dotnet test CoachHoopsAI.sln` for
  everything) - see `Docs/09-testing.md`.
- When a change materially affects behavior or a contract (API request/response
  shape, validation rules, domain model), update the relevant documentation in
  the same change.
