# CoachHoopsAI.Domain.Tests

## Purpose

Unit tests for `CoachHoopsAI.Domain` - the rules engine and the `GameFormat`/`GameTiming` model.

## What's covered

- `StatRulesEngine.Evaluate`: all 10 current rules, boundary cases (`>=` thresholds
  exactly at/above/below the flag point) for turnover diff, opponent field-goal %,
  and fouls diff, a "healthy stats trigger nothing" baseline, and a
  multiple-tags-at-once case. Retired tags (including `PaceControlProblem`, whose
  old point-margin boundary test was replaced by regression cases showing a
  15-point lead or deficit no longer emits it) have never-fires regression tests,
  and `ProblemTag` ordinals 5-16 are locked against reordering. Percentage-driven scenarios are built from exact
  made/attempted ratios (e.g. `4/16 = 0.25`), matching how the engine actually
  derives percentages via `LegacyPercentageBridge`.
- `GameFormat.RegulationDuration` across several period/length combinations, and
  that `Name` never affects it.
- `GameTiming.ElapsedGameTime`/`RegulationProgress`/`IsOvertime`/`OvertimeNumber`
  across regulation (start of game, mid-period, halftime, end of regulation) and
  overtime (OT1 start, OT2 underway), plus a defensive clamp check.
- `GameSessionDetails` (M4A): `MyTeamName`/`OpponentTeamName`/`OpponentSide`
  follow the stored `MyTeam` side for both Home and Away, a team-name edit keeps
  the side, identical Home/Away names still resolve roles by side, and
  `NeutralSite` defaults to `Unknown` with no officials.
- Format lock (M4B): `GameFormat.HasSameTimeStructure` ignores `Name` and
  catches each time-defining change; `GameSession.AllowsFormatChangeTo` for
  unlocked and locked games; `GameTiming.CurrentPeriodLength` (regulation vs
  overtime); period-end capture defaults to on.
- `CheckpointRules` (M4B): `ValidateTiming` across regulation, period ends,
  full-clock period starts, OT1-OT3, an overtime clock capped by the overtime
  (not regulation) length in both directions, period 0, negative and
  fractional clocks; `InGameOrder` for out-of-order input; end of Q2 vs start
  of Q3 (same elapsed time, distinct ordered moments) and end of regulation vs
  start of OT1.
- `CheckpointEntry`/`CheckpointTeamStats` (M4B): value equality as "the same
  data", the same moment with different data, unknown vs a known zero, per-side
  access, and a reflection test that `CheckpointTeamStats` mirrors `TeamStats`.
- `GameReviewCalculator` (M4C):
  - the acceptance case (My team = Away; Q3 6:00 50-40 to Q3 4:00 52-52) in both
    selection orders: 2:00 elapsed, Away 12, Home 2, from down 10 to tied (+10);
    with My team = Home the sign flips
  - elapsed time from `GameTiming` under the stored format: overtime, across
    overtimes, halves, and 8x4 into overtime
  - end of Q2 vs start of Q3 (0:00 apart, still distinct and ordered)
  - decreasing scores withhold points and swing but keep both recorded scores
  - sparse and partial counts (only the same side's two values, missing stays
    unknown, a known zero stays known), decreasing counts flagged
  - percentages from interval makes and attempts: no attempts, unknown,
    decreased, more makes than attempts, full precision
  - the same checkpoint twice or checkpoints of different games are rejected
  - the timeline: order, gaps, margins, decrease flags, and zero or one checkpoint
- Checkpoint verification (staff review, `CheckpointVerificationTests`): a new
  checkpoint is revision 1 and not verified; verifying records the current
  revision; a correction after verification is `ChangedSinceVerified` and keeps the
  old record; re-verifying covers the new revision; a period-end checkpoint is not
  verified by being captured; the summary counts.
- Stretch reviews (guided stretch review save/resume, `StretchReviewTests`): the
  pair is the same in either order and rejects the same checkpoint twice and empty
  ids; answer validation (unknown or duplicate choices, a follow-up without its
  choice or with an unknown id, Other's length, a skipped question with other
  answers) and normalization; evidence from the acceptance comparison, withheld
  points and margin change when a score decreased, observations oldest first with
  authors as written; the fingerprint is equal for equal data in either selection
  order, changes when anything the review shows changes (revision, verification,
  scores, team names, an observation), and does not run fields together; a draft
  recognizes the same save after normalization; `ForPair` gives the same evidence as
  the comparison plus the observations, in either order.
- `CompetitionFeeds/CompetitionFeedRulesTests` *(competition feeds)*: the provider id and external competition id rules (a URL, slash, space, `?`, `#`, `%`, `@` or backslash is refused) `CompetitionFeedMappingDetails.Normalized()`, and `IsValidFixtureId`.

## Testing boundary

Pure domain-layer tests - no HTTP, no EF Core, no AI calls, no test doubles or
mocking framework. `CoachHoopsAI.Domain` has no external dependencies to fake at
this layer.

## Fakes/helpers

None - `StatRulesEngine`, `GameFormat`, and `GameTiming` are exercised directly.

## Running

```
dotnet test CoachHoopsAI.Domain.Tests
```
