# CoachHoopsAI.Application.Tests

## Purpose

Orchestration tests for `CoachHoopsAI.Application` - primarily `GameAnalysisService`,
plus `GameDiagnosticsCalculator`.

## What's covered

- `GameAnalysisService.AnalyzeAsync`: that it passes team/opponent stats and the
  resolved `RulesProfile` to the rules engine, passes `Level`/override to the
  profile provider, passes the engine's tags and computed diagnostics into the LLM
  client, assembles the final `GameAnalysisResult` from all three dependencies'
  outputs, and still calls the LLM client (with an empty tag collection) when no
  rules fire. These are wiring tests - rule thresholds themselves are covered in
  `CoachHoopsAI.Domain.Tests`. One exception uses the real `StatRulesEngine`: a
  regression check that a 15-point lead or deficit never hands the retired
  `PaceControlProblem` tag to the LLM client, while `PointsDiff` still reaches it.
- `GameDiagnosticsCalculator.Calculate`: diff/percentage arithmetic from raw
  `TeamStats` counts, including a zero-attempts case (no divide-by-zero).
- `GameSessionService` (M4A): create assigns an id and stores the session; the
  same teams and date twice give distinct ids; adding optional metadata later
  keeps `Id`/`CreatedUtc`; a My-team-Away game keeps that side after its team
  is renamed; updating an unknown id returns `NotFound` and getting one returns
  `null`. *(M4B)* The format lock:
  - an unlocked game's format can change
  - a locked game rejects any time-structure change without writing, but accepts
    metadata, the format name, My team, and the period-end opt-out
  - a first checkpoint landing between the read and the write is re-checked: a
    format change is rejected, and a metadata edit is retried and saved
- `GameCheckpointService` (M4B):
  - score-only saves lock the format, and partial stats stay partial
  - regulation and overtime clocks are validated against the game's format
  - period-end confirmation in Q2, Q4, and OT1; with the opt-out it is rejected
    while a manual 0:00 save still works; it must be at 0:00
  - out-of-order entry is listed in game order with the original Home/Away
    scores (the Q3 4:00 tied / Q3 6:00 down-10 example)
  - safe retries; a conflict at an occupied moment points to the existing
    checkpoint
  - a concurrent winner with the same or different data
  - a format edit between validation and commit is re-validated, and the
    checkpoint never commits under the old format
  - corrections: they keep id, source, and created time; an unchanged
    correction is a no-op; a checkpoint can move to a free moment but not onto
    another one; a period-end checkpoint stays at 0:00 but can change period;
    invalid clocks and unknown or foreign checkpoints are rejected
- `GameReviewService` (M4C):
  - an unknown game; zero and one checkpoint (no comparison yet)
  - the timeline in game order with only this game's checkpoints
  - the acceptance comparison in reverse selection order
  - the same checkpoint twice; another game's or an unknown checkpoint
  - reviewing writes nothing

## Testing boundary

No real HTTP calls, no real OpenAI calls, no database. `IStatRulesEngine`,
`ILlmSuggestionClient`, and `IRulesProfileProvider` are replaced with hand-written
fakes (except the one real-`StatRulesEngine` regression test noted above, which
is pure and deterministic); `GameDiagnosticsCalculator` is exercised directly
since it's a pure static method.

## Fakes/helpers

All in `TestDoubles/` - hand-written, no mocking framework:

- `FakeStatRulesEngine` - records the team/opponent/profile it was called with; returns a configured tag list
- `FakeLlmSuggestionClient` - records what it was grounded with; returns configured suggestions
- `FakeRulesProfileProvider` - records the level/override it was called with; returns a configured `ResolvedRulesProfile`
- `FakeGameSessionRepository` - in-memory dictionary honoring the real repository's contract: update never changes `Id`/`CreatedUtc`/`FormatLocked`, an unknown id returns `NotFound`, and a stale `FormatLocked` returns `Conflict`. A `BeforeUpdate` hook simulates a first checkpoint landing mid-update.
- `FakeGameCheckpointRepository` *(M4B)* - in-memory checkpoints sharing the session fake's store. Each write checks the validated format against the session's current format (`FormatChanged`) and the moment against existing checkpoints (`MomentOccupied`), then locks the format. A `BeforeWrite` hook simulates a concurrent format edit or save.

## Running

```
dotnet test CoachHoopsAI.Application.Tests
```
