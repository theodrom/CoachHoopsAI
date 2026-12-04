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
- Checkpoint verification (staff review, `CheckpointVerificationServiceTests`):
  verify, verify again (no new timestamp), a correction after verification needs
  checking again, an unchanged correction keeps it, a stale revision verifies
  nothing, a correction committing between the verify's read and write verifies
  nothing, a correction from a stale revision is a `RevisionConflict` that writes
  nothing (also when it loses a write race, and before the entry is checked),
  reapplying on the current revision saves it, a stale revision whose data
  already matches is `Unchanged`, not-found cases, period-end capture is not verification, and
  the review's summary and comparison before any verification.
- `GameObservationService` (staff review): trimmed author and text, two differing
  observations kept, oldest first and scoped to the game, an unknown game; the
  operation-id contract - a retry returns the original, identical text with a new
  id is a second observation, an id reused for other content stores nothing, the
  same id in another game is separate, a concurrent attempt winning the index
  returns the winner, and an empty id is rejected.
- `StretchReviewService` (guided stretch review save/resume, `StretchReviewServiceTests`):
  the current evidence without a draft, in either order; same checkpoint, unknown
  game, and a missing checkpoint without a draft; the first save is version 1 and
  the reverse order opens and updates the same draft; a retry of an applied create
  or update returns it and writes nothing (even though the update's expected
  version is now old); a retry after someone else saved is a conflict and never
  overwrites; a reused operation id with other content is refused; a stale version
  (or a first save when one exists) is `DraftConflict` with the newer version; a
  correction, verification, or new observation between preview and save is
  `EvidenceChanged`; the refresh flow keeps the saved evidence until an explicit
  save with the new evidence; a deleted checkpoint keeps the draft readable and
  refuses saves; lost create/update races (`PairExists`/`VersionChanged`) become a
  conflict, or `AlreadySaved` for a retry of the same save; list statuses; invalid
  answers are rejected before anything is read. Changes that land after the
  service's checks (applied in the fake's `BeforeWrite`, then caught by its evidence
  guard): a correction (create and update), a verification or an observation is
  `EvidenceChanged`, a deletion `CheckpointMissing`, a removed game
  `SessionNotFound` - all writing nothing - and an evidence change together with
  another save is reported as the `DraftConflict` first.
- `CompetitionFeedMappingServiceTests` *(competition feeds)*, with `FakeCompetitionFeedMappingRepository` and `FakeCompetitionFeedProviderCatalog`. It covers:
  - the provider checked against the configuration, with trimmed input;
  - an identical add being a retry, and a duplicate key (including a lost race) naming the stored mapping;
  - a new season being a new mapping;
  - stale edits and switches refused and never replayed (including a race after the check), and no-change requests unwritten;
  - edits keeping `Enabled`;
  - disabling allowed but enabling refused once the provider is removed;
  - the connection status being independent of `Enabled`.
- `CompetitionFeedPreviewServiceTests` *(fixture preview)*, with a fake fixture client: refusals before any provider request (unknown mapping, provider not configured, no integration, missing key), the client chosen by the provider's integration, `RetrievedUtc` on success, a disabled mapping still previewed, and each fetch status translated (not supported, not found, rate limited with its wait, key rejected, unavailable).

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
- `FakeGameCheckpointRepository` *(M4B)* - in-memory checkpoints sharing the session fake's store. Each write checks the validated format against the session's current format (`FormatChanged`) and the moment against existing checkpoints (`MomentOccupied`), then locks the format. A `BeforeWrite` hook simulates a concurrent format edit or save. *(Staff review)* A correction commits only from the stored revision (`RevisionChanged` otherwise) and never writes the verification; `VerifyAsync` checks the revision, and a `BeforeVerify` hook simulates a correction landing mid-verify.
- `FakeGameObservationRepository` *(staff review)* - in-memory, append-only list with the unique (game, operation id) check, and a `BeforeAdd` hook to simulate a concurrent attempt.
- `FakeStretchReviewRepository` *(guided stretch review)* - in-memory drafts with the unique pair check (`PairExists`) and the expected-version check (`VersionChanged`), a `Writes` counter, a `BeforeWrite` hook to simulate a concurrent save or data change landing before a write, and an `EvidenceGuard` (the tests wire it to re-derive the evidence from the other fakes with `StretchEvidence.ForPair`, like the real write).

## Running

```
dotnet test CoachHoopsAI.Application.Tests
```
