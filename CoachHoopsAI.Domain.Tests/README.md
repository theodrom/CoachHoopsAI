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
