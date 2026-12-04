# CoachHoopsAI.Domain

## Purpose

This project contains the core basketball domain logic.

It defines the concepts, language, and deterministic rules used to analyze games and detect problem areas.

---

## Responsibilities

- Define domain entities and value objects
- Define enums representing basketball concepts
- Implement deterministic basketball rules
- Encapsulate rule thresholds via RulesProfile

---

## Key Components

- TeamStats (raw box-score counts, not percentages - see `Docs/03-domain-and-rules.md`)
- GameFormat, GameTiming (a game's structure and current position; see `Docs/03-domain-and-rules.md`)
- Suggestion

### Game sessions (M4A)

- `GameSession` - a tracked game: a stable `Id`, timestamps, and `Details`
- `GameSessionDetails` - Home/Away team names, `MyTeam` (a `TeamSide`, stored explicitly and never inferred from a name), `GameDate`, `GameFormat`, optional competition/season/venue/city, `NeutralSite`, and officials. `MyTeamName`/`OpponentTeamName` are derived from the side.
- `TeamSide` (`Home`/`Away`) and `NeutralSiteStatus` (`Unknown`/`Yes`/`No` - `Unknown` is distinct from `No`)
- *(M4B)* `GameSessionDetails.PeriodEndCaptureEnabled` (default `true`), `GameSession.FormatLocked`, and `GameSession.AllowsFormatChangeTo` - the format-lock rule (`GameFormat.HasSameTimeStructure` ignores `Name`)
- See `Docs/03-domain-and-rules.md` and `Docs/ADR-0005-game-sessions.md`

### Game checkpoints (M4B)

- `GameCheckpoint` - one moment of a game: `Id`, `GameSessionId`, `Source`, `CreatedUtc`, `CorrectedUtc`, and `Entry`
- `CheckpointEntry` - `Timing` (a `GameTiming`), `HomeScore`/`AwayScore`, and `HomeStats`/`AwayStats`, always per Home/Away side. Value equality means "the same data".
- `CheckpointTeamStats` - the `TeamStats` counts, nullable (`null` = not recorded)
- `CheckpointSource` (`Manual`/`PeriodEnd`)
- `CheckpointRules` - `ValidateTiming` (period and clock against a `GameFormat`, using `GameTiming.CurrentPeriodLength` for regulation vs overtime) and `InGameOrder`
- See `Docs/03-domain-and-rules.md` and `Docs/ADR-0006-game-checkpoints.md`

### Game review (M4C)

- `GameReviewCalculator` - pure, read-only. `Timeline` (checkpoints in game order with elapsed game time via `GameTiming.ElapsedGameTime`, the unobserved time since the previous checkpoint, My team's margin, and a decreasing-score flag) and `Compare` (two distinct checkpoints of one game, always in game order)
- `CheckpointComparison` - elapsed game time, points per side and the margin change (withheld while either score decreases), and the recorded endpoint margins
- `IntervalTeamStats`/`IntervalCount`/`IntervalPercentage` - per-side interval counts (`Known`/`Unknown`/`Decreased`), and FG%/3P%/FT% from valid interval makes and attempts only
- See `Docs/03-domain-and-rules.md` and `Docs/ADR-0007-game-review.md`

### Staff review (after M4C)

- `GameCheckpoint.Revision`, `Corrected(...)` (the next revision), `Verified(...)`, and the derived `VerificationStatus` (`NotVerified`/`Verified`/`ChangedSinceVerified`); `CheckpointVerification` records which revision was checked and when (no person - there is no staff identity yet)
- `CheckpointVerificationSummary` - counts per status across a game's checkpoints
- `GameObservations.GameObservation` - append-only staff observation with a self-declared `AuthorName` and the client-generated `OperationId` of its submission; `HasSameContentAs` tells a retry of the same submission (same trimmed author and text) from a reused id
- See `Docs/ADR-0008-staff-review.md`

### Guided stretch review: save and resume

`CoachHoopsAI.Domain.StretchReviews`:

- `StretchPair` - the pair of checkpoints, normalized (`Of(a, b)` in either order gives the same pair; rejects the same checkpoint twice and empty ids)
- `StretchQuestions`/`StretchAnswers` - the stable choice and follow-up ids, `Problems()` (what is invalid), `Normalized()` (question order, trimmed Other), and `SameAs()`
- `StretchEvidence` - what a review is based on, built by `Create` from the game, the two checkpoints (through `GameReviewCalculator.Compare`, in game order) and the observations: team names, My team, format numbers, each checkpoint's id/revision/verification status/moment/score, the comparison values, and the observations (not linked to the stretch). No interval box-score counts. `ForPair(details, first, second, observations)` is the one builder both the service's check and the save's write guard use. `Fingerprint()` is a SHA-256 over an explicit, length-prefixed canonical text
- `StretchReviewDraft` - a saved draft: pair, `Version`, answers, evidence and its fingerprint, `LastOperationId`, timestamps; no author and no approval status. `IsSameSave` recognizes a retry
- See `Docs/ADR-0010-stretch-review-save-resume.md`

### Post-game summary

`CoachHoopsAI.Domain.GameSummaries` (see `Docs/ADR-0011-post-game-summary.md`):

- `GameSummaryEvidence` - what a summary is written from, built by `For(details, checkpoints)` through `GameReviewCalculator.Timeline` and `Compare`: each checkpoint (id, revision, moment, score, margin, elapsed game time), every interval between consecutive checkpoints, up to two margin changes (runs in one direction, the two largest, in game order; none with fewer than 3 checkpoints), points by period where both ends are recorded (partial periods end at their latest checkpoint), the largest lead/deficit at a checkpoint, the longest stretch with no checkpoint, and the latest checkpoint's box score as recorded. `Fingerprint()` covers the game details, every checkpoint's id/revision/moment/score, and that box score - never verification
- `GameSummaryWriter` - fixed-rule text (`Generator = "rules-1"`) in keyed sections; never a cause, a winner, a "run", or a final score
- `GameSummaryChanges.Between` - what changed between two evidence snapshots (corrected with revision and score, added, no longer recorded, team details)
- `GameSummary` - the saved summary: version, evidence and fingerprint, the text as written, a verification snapshot captured while the summary was prepared (reference only; the service's read before the write, so a verification committed in between is not in it), the change note from the previous version, `LastOperationId`
- `GameSummaryVerification.Current` - the current verification of each checkpoint the summary used, against the revision it used (`Verified` only for that exact revision)
- `GameSummaryLabels` - the moment and clock labels Game review uses ("Q3 5:00", "End of Q4", "OT1 2:00")

### Competition feeds

`CoachHoopsAI.Domain.CompetitionFeeds` (see `Docs/ADR-0012-competition-feed-mappings.md`):

- `CompetitionFeedMappingDetails`: competition name, country, an optional season, provider
  id, and the provider's external competition id. `Normalized()` trims every value and
  turns a blank season into `null`.
- `CompetitionFeedMapping` adds `Id`, `Enabled` (the owner's switch), `Version` (from 1),
  and timestamps. It holds identifiers only, never a URL, host, or credential.
- `ProviderConnectionStatus` is the provider's side, derived from the configuration and
  never stored: `NoIntegration`, `NotConfigured`, `CredentialsMissing` or `Ready` (the
  last two appended for ADR-0013). It is independent of `Enabled`.
- `CompetitionFeedRules` holds the length limits and the id rules. Provider ids are
  lower-case letters, digits and hyphens. External ids are letters, digits and
  `. _ : -` only, never a URL or path. `IsValidFixtureId` applies the external-id rule
  to a fixture id.

### Enums

- Level
- ProblemTag
- SuggestionCategory

### Rules

- IStatRulesEngine
- StatRulesEngine
- RulesProfile

### Compatibility

- LegacyPercentageBridge - temporary scaffolding computing shooting percentages
  from raw counts for `StatRulesEngine`; see `Docs/03-domain-and-rules.md`

### Metrics

- TeamCalculatedMetrics - per-side metrics model (M2A single-team fields plus
  M2B possession/opponent-dependent fields); see `Docs/03-domain-and-rules.md`
- CalculatedMetricsCalculator (Milestone 2A) - core numerical metrics derived
  from a single `TeamStats`
- GameCalculatedMetrics - Team + Opponent (`TeamCalculatedMetrics`) plus the
  M2C game-level `GameEstimatedPossessions`/`EstimatedPace`
- GameCalculatedMetricsCalculator (Milestone 2B + 2C) - possession estimates
  and opponent-dependent metrics for a Team/Opponent `TeamStats` pair,
  calculated symmetrically; an additional overload also taking
  `GameFormat`/`GameTiming` adds live estimated pace. Reuses
  CalculatedMetricsCalculator rather than duplicating it
- `StatRulesEngine`'s `LowEffectiveFieldGoalPercentage`, `LowFreeThrowRate`,
  `OffensiveEfficiencyProblem`, `TooManyThreePointAttempts`,
  `LowDefensiveReboundPercentage`, and `HighOpponentEffectiveFieldGoalPercentage`
  rules (Milestone 3) are the production consumers of this layer so far,
  reading `EffectiveFieldGoalPercentage`/`FreeThrowRate`/`OffensiveRating`/
  `ThreePointAttemptRate`/`ThreePointPercentage`/`DefensiveReboundPercentage`
  via `GameCalculatedMetricsCalculator` directly; the rest of M2A/M2B/M2C
  still has no consumer - see `Docs/03-domain-and-rules.md`
- `OpponentHotFromThree` (an M1 rule, trigger unchanged) also reads the
  opponent's `ThreePointPercentage` via `GameCalculatedMetricsCalculator`
  instead of `LegacyPercentageBridge` - a same-formula data-source migration,
  not a new or refined finding - see `Docs/03-domain-and-rules.md`
- `OurShootingInefficiency` (an M1 rule, trigger unchanged) likewise migrated
  its own team-side `ThreePointPercentage` off `LegacyPercentageBridge` onto
  `CalculatedMetricsCalculator`/M2A (via `GameCalculatedMetricsCalculator`) -
  the same same-formula migration pattern as `OpponentHotFromThree`, plus a
  presentation-layer wording correction (see below) - see
  `Docs/03-domain-and-rules.md`
- `LowFreeThrowRate` replaced `LackOfPaintPressure`'s trigger (fouls + score,
  with no defensible connection to what it claimed to measure); the
  `LackOfPaintPressure` enum member is kept, but `StatRulesEngine` no longer
  triggers it - see `Docs/03-domain-and-rules.md`
- `OffensiveEfficiencyProblem`'s trigger was refined in place (same tag, no
  new enum member): it now reads `OffensiveRating` (points per 100 estimated
  possessions) with no score-margin gate, instead of raw FG% gated on losing
  by a margin - see `Docs/03-domain-and-rules.md`
- `TooManyThreePointAttempts`'s trigger was refined in place (same tag, no
  new enum member): its volume gate now reads `ThreePointAttemptRate`
  (3PA/FGA) instead of an absolute 3PA count, with a `FieldGoalsAttempted`
  minimum sample; the "shooting badly" gate (`TooManyThreePctMax`) is
  unchanged - see `Docs/03-domain-and-rules.md`
- `LowDefensiveReboundPercentage` replaced `DefensiveReboundProblem`'s
  trigger (an offensive-rebound differential that never read
  `team.DefensiveRebounds`, unlike the two refinements above); the
  `DefensiveReboundProblem` enum member is kept, but `StatRulesEngine` no
  longer triggers it - see `Docs/03-domain-and-rules.md`
- `PerimeterDefenseProblem` is retired with **no replacement tag**: its old
  trigger read the same opponent three-point percentage/volume evidence as
  `OpponentHotFromThree`, just with a hardcoded, non-profile-driven threshold
  and a materially weaker sample-size gate, wrapped in an unsupported
  "perimeter defense" causal label. `OpponentHotFromThree` is unchanged and
  remains the literal, profile-tunable observation of this evidence; the
  `PerimeterDefenseProblem` enum member is kept, but `StatRulesEngine` no
  longer triggers it - see `Docs/03-domain-and-rules.md`
- `HighOpponentEffectiveFieldGoalPercentage` replaced `InteriorDefenseProblem`'s
  trigger (the opponent's raw, unweighted FG% with **no minimum-attempts gate
  at all** - the weakest sample protection of any rule in `StatRulesEngine`).
  Unlike `PerimeterDefenseProblem`, this signal was not already covered
  elsewhere, so it was replaced rather than retired outright: the new tag
  reads the opponent's `EffectiveFieldGoalPercentage` (M2A), gated on a real
  `FieldGoalsAttempted` minimum, and is distinct from `OpponentHotFromThree`
  (three-point shooting specifically vs. overall shot-profile efficiency).
  The `InteriorDefenseProblem` enum member is kept, but `StatRulesEngine` no
  longer triggers it - see `Docs/03-domain-and-rules.md`
- `TransitionDefenseProblem` is retired with **no replacement tag**: its old
  trigger read only score margin and an absolute team-turnover count, with no
  fast-break, points-off-turnovers, live/dead-ball turnover distinction,
  possession-sequencing, or shot-timing data connecting a turnover to the
  opponent scoring off it. The only measurable fact it used - elevated team
  turnovers - is already covered by `TurnoverProblem`'s own differential-based
  rule (unchanged by this retirement). The `TransitionDefenseProblem` enum
  member is kept, but `StatRulesEngine` no longer triggers it - see
  `Docs/03-domain-and-rules.md`
- `FoulsProblem`'s trigger was refined in place (same tag, no new enum
  member): the original differential condition (`FoulsDiffToFlag`) was found
  directionally sound and is unchanged, but under-inclusive on its own, since
  it can hide a real foul problem when both teams foul heavily. A second,
  independent absolute-count condition (`FoulsHighCountToFlag`) was OR'd in
  to close that gap - a strict expansion, not a replacement. Deliberately
  stayed in plain foul-count terms rather than adopting `TeamCalculatedMetrics.FoulRate`
  (M2B), which solves no problem the count domain doesn't already solve here
  and reads as a far less natural coaching observation. The differential is
  retained for backward compatibility and relative imbalance, but is **not**
  normalized by elapsed time or possessions (`StatRulesEngine.Evaluate` has
  no `GameFormat`/`GameTiming` access) - it still permits an early 5-0 foul
  result to fire at Amateur level; early-live-game confidence remains an
  open, unresolved concern, not something this refinement resolves - see
  `Docs/03-domain-and-rules.md`
- `OurShootingInefficiency`'s trigger was reviewed and found **sound as-is**
  despite its broad name: it reads three-point percentage only, never overall
  FG%/eFG%, gated on a real minimum-attempts sample. No trigger, threshold, or
  ordinal change - only its calculation source (migrated off
  `LegacyPercentageBridge` onto `teamMetrics.ThreePointPercentage`, M2A - an
  identical formula, no `RulesetVersion` bump) and its presentation-layer
  wording (Admin label corrected from "Our Shooting Inefficiency" to "Low
  Three Point Percentage"; LLM prompt value substituted the same way
  `TooManyThreePointAttempts` already was) - see `Docs/03-domain-and-rules.md`
- `TurnoverProblem`'s trigger was refined in place (same tag, no new enum
  member): the original differential condition (`TurnoverDiffToFlag`) was
  found directionally sound and is unchanged, but under-inclusive on its
  own, since it can hide a real turnover problem when both teams turn it
  over heavily - the same defect and fix shape as `FoulsProblem`. A second,
  independent absolute-count condition (`TurnoverHighCountToFlag`) was OR'd
  in to close that gap - a strict expansion, not a replacement. Deliberately
  stayed in plain turnover-count terms rather than adopting
  `TeamCalculatedMetrics.TurnoverRate` (M2B) - an explicit product decision
  to keep the coach-facing finding as an understandable count; `TurnoverRate`
  remains available for diagnostics/comparisons without being wired into
  this rule. The differential is retained for backward compatibility and
  relative imbalance, but is **not** normalized by elapsed time or
  possessions (`StatRulesEngine.Evaluate` has no `GameFormat`/`GameTiming`
  access) - it still permits an early 5-0 turnover result to fire at Amateur
  level; early-live-game confidence remains an open, unresolved concern, not
  something this refinement resolves. Admin label and LLM prompt wording
  were reviewed and left unchanged - "Turnover Problem" does not misname
  either branch of the expanded trigger - see `Docs/03-domain-and-rules.md`
- `PaceControlProblem` is retired with **no replacement tag**: its old trigger
  (absolute score margin >= a hardcoded 15 points) read no possessions, tempo,
  or timing data, so it never measured pace or any team's control of it, and
  being absolute it also fired for a team leading by 15+. The margin is still
  reported as `GameDiagnostics.PointsDiff`. `EstimatedPace` (M2C) was
  deliberately **not** wired in as a substitute: it remains a descriptive
  metric, `StatRulesEngine.Evaluate` has no `GameFormat`/`GameTiming`, and a
  "fast"/"slow" finding would first need a meaningful comparison baseline and
  a sufficient sample. The `PaceControlProblem` enum member (ordinal `12`) is
  kept, but `StatRulesEngine` no longer triggers it. This completes the M3
  review of the pre-existing `ProblemTag` set - see
  `Docs/03-domain-and-rules.md`

---

## Design Philosophy

The Domain layer:

- contains no validation
- contains no configuration binding
- contains no infrastructure dependencies
- should change the least over time

Rules are deterministic, explainable, and testable.

---

## What This Project Does NOT Do

- No HTTP
- No persistence
- No AI integration
