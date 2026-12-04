# CoachHoopsAI.Api.Tests

## Purpose

Regression tests for `CoachHoopsAI.Api`'s request/response mapping and
FluentValidation validators.

## What's covered

- `AnalyzeGameMappings.ToGameAnalysisInput`: a reflection-driven test that walks
  every `TeamStatsDto` property and asserts a same-named property exists on the
  domain `TeamStats` with an equal value - written to fail if a stat property is
  ever added to one side without the other, which is the exact class of bug that
  broke the build before the test suite existed. Also covers null Team/Opponent
  defaulting, `GameFormat`/`GameTiming` mapping (including the `ClockRemainingSeconds`
  -> `TimeSpan` conversion and null-mapping), `Level` string parsing (all levels,
  case variants, blank/garbage fallback), and metadata/notes mapping.
- `AnalyzeGameMappings.ToResponseDto`: tag-to-string and suggestion
  category-bucketing.
- `TeamStatsDtoValidator`: non-negative counts, made-cannot-exceed-attempted for
  field goals/three-pointers/free throws, three-pointers-are-a-subset-of-field-goals,
  and an all-zero stat line passing (zero is legitimate).
- `AnalyzeGameRequestValidator`: required Team/Opponent/GameFormat/GameTiming,
  nested validation propagation, allowed `Level` values, `GameDate`/`Notes`
  bounds, GameFormat field validation, and the GameTiming cross-field
  clock-vs-period-length rule (including the overtime-vs-regulation branch).
- `GameSessionRequestValidator` (M4A): the minimal tip-off request (two teams,
  My team, date, format) passes; required team names, `MyTeam` (only
  `Home`/`Away`, case-insensitive; team names and numeric strings rejected),
  `GameDate`, and `GameFormat` (reusing `GameFormatDtoValidator`); identical
  Home/Away names are **allowed** (regression test); `NeutralSite` values; and
  officials/optional-text limits.
- `GameSessionMappings` (M4A): side and neutral-site parsing (omitted neutral
  site maps to `Unknown`, never `No`), trimming and blank-dropping, and the
  response's stored role plus derived `MyTeamName`/`OpponentTeamName`
  (including when both team names are identical). *(M4B)* An omitted
  `periodEndCaptureEnabled` means enabled, and the response reports the
  opt-out and `formatLocked`.
- `CheckpointTeamStatsDtoValidator` (M4B): all-unknown and partial stats pass;
  pair checks run only when both counts are known. A parity theory proves that
  for fully known stats it gives the same verdict and messages as
  `TeamStatsDtoValidator`.
- `GameCheckpointRequestValidator`/`CreateGameCheckpointRequestValidator`
  (M4B):
  - score-only saves pass, including 0-0
  - `Timing` and both scores are required, and `GameTimingDtoValidator` is reused
  - stats errors are keyed by side
  - box-score `Points` and the points implied by the made shots must equal the
    score; partial makes are not checked
  - `Source` parsing; `PeriodEnd` requires the clock at 0
- `GameCheckpointMappings` (M4B): omitted stats stay unknown, the source
  defaults to `Manual` and rejects ordinals, the response mapping, and a
  reflection test that `CheckpointTeamStatsDto` mirrors `TeamStatsDto`.
- `GameCheckpointsController`/`GameSessionsController` (M4B): each service
  outcome maps to its status code and body:
  - `201` with a location for a new checkpoint
  - `200` with the existing checkpoint for a safe retry
  - `409` with `existingCheckpoint` when different data holds the moment
  - `409` when period-end capture is off or the format is locked
  - `400` keyed `Timing`
  - `404`
  - an invalid request never reaches the service
- `GameReviewMappings` (M4C): the acceptance comparison in seconds, points, and
  margins; null points and the listed side for a decreasing score; interval
  counts and percentages with their statuses; the timeline with equal elapsed
  times for end of Q2 and start of Q3; a review without checkpoints.
- `GameReviewController` (M4C): `404` for an unknown game; `200` for a review and
  a comparison; `400` for a missing id (without calling the service) or the
  same checkpoint twice; `404` for an unknown game or checkpoint.
- Staff review (`StaffReviewControllerTests`, `StaffReviewValidatorTests`, and
  `GameReviewMappingsTests`): verification `200` (verified or already verified),
  `409` with `currentCheckpoint` for a stale revision, `404`, `400` for a
  missing/non-positive revision without calling the service; corrections pass
  `revision` through, return `409` with `currentCheckpoint` for a
  `RevisionConflict`, and `400` without a revision; observations `201` with
  `authorVerified: false` and the `operationId`, `200` with the original for a
  retry, `409` with `existingObservation` for a reused id, `404`, `400` (including
  a missing or empty `operationId`) without storing, listing in order;
  the observation length limits on trimmed values; the review's verification
  summary, each checkpoint's `revision`/`verification`, and a comparison's endpoint
  statuses.
- Stretch reviews (`StretchReviewsControllerTests`): the pair `200` with the saved
  draft, current evidence and status (no status without a draft; a missing
  checkpoint keeps the saved draft and names the missing id), `404`, `400` for
  missing or equal ids; the list with statuses or `404`; save `201`, `200` for an
  update or a retry, `409` with `reason` and `currentDraft` (`DraftConflict`,
  `OperationIdReused`), `currentEvidence` (`EvidenceChanged`) or
  `missingCheckpointIds` (`CheckpointMissing`), `404`, `400` without calling the
  service; the save validator (operation id, fingerprint, answers and their
  Domain problems, a positive expected version); the evidence mapping (My team
  figures, observations `authorVerified: false`, game order).
- *(Competition feeds)*
  - `Authorization/OwnerAccessTests`:
    - the owner-key check: a recognised key, unknown or short keys, no owners configured, malformed entries;
    - `OwnerKeyAuthenticationHandler` on a bare `HttpContext`: success with the owner role, failure for an unknown key, no result for another scheme or no header, and a `401` challenge;
    - that both owner controllers require the `Owner` policy with no anonymous action, and that no other controller uses it.
  - `Validators/CompetitionFeedValidatorTests`: URLs and path characters refused as external ids, and the required and length rules.
  - `Controllers/OwnerCompetitionFeedsControllerTests`: each outcome's status and `409` body, and providers returned without an endpoint. For the fixture preview: date and fixture-id validation (`400`), the list and one fixture (period labels `Q1`-`Q4`, `OT1`), `429` with `Retry-After` and `retryAfterSeconds`, each refusal's status and `reason`, and an unknown mapping `404`.
  - `Host/OwnerRouteErrorResponseTests`: through the real pipeline in Development, an unexpected failure on an owner route is a generic `500` that contains neither the key nor the request headers (see "Testing boundary").

## Testing boundary

No HTTP server is started, except by one test. Validators and mapping extension
methods are called directly. Controller actions are invoked directly on a controller
instance with a `DefaultHttpContext`.

The exception is `Host/OwnerRouteErrorResponseTests`. It guards the API middleware
pipeline itself, which no in-process host can reach: the repository has no
`WebApplicationFactory`/`TestServer` package.

- It starts the built API (`CoachHoopsAI.Api.dll`, copied into this project's output by
  the project reference) as a child process.
- The API runs in Development on a free loopback port, with one synthetic owner key and
  a connection string to a closed local port. No database is created, read or changed,
  and no SQL Server is needed.
- It asserts that an unexpected failure on an owner route (`POST` and `GET
  .../competition-feeds` with a valid key) is a plain `500` problem with the generic
  title. The response must not contain the key, a probe request header, `Authorization`,
  `HEADERS` or exception text, and the process output must not contain the key.
- A control request on a non-owner route must get the Development exception page, with
  the probe header echoed. This shows the host really is in Development.
- It takes about 10 seconds. A negative control (the owner exception handler removed
  from `Program.cs`) failed the test.

## Fakes/helpers

Validators and mappings are pure. The controller tests use small hand-written
fakes of `IGameCheckpointService`/`IGameSessionService`/`IGameReviewService`,
defined inside the test classes.

## Running

```
dotnet test CoachHoopsAI.Api.Tests
```
