# CoachHoopsAI.Api

## Purpose

This project exposes the HTTP API for CoachHoopsAI.

It handles request validation, mapping, and response formatting, acting as a clean boundary between clients and application logic.

---

## Responsibilities

- Expose REST endpoints
- Define API request/response DTOs
- Perform validation using FluentValidation
- Map DTOs to application models
- Return RFC 7807–compliant error responses

---

## Endpoints

### POST /api/game-analysis

Accepts:

- Team and opponent statistics (raw box-score counts - made/attempted shooting, rebounds, assists, turnovers, steals, blocks, fouls; see `Docs/02-api-contracts.md`)
- Competition level
- **Game format and game timing (required)** - the structure of the game and where it currently stands
- Optional game metadata (date, team names, competition, **season, location**)
- Optional rules profile override

Returns (`AnalyzeGameResponse`):

- `AnalysisId` (Guid) of the persisted analysis record (V2.1)
- Detected ProblemTags
- Coaching suggestions grouped by category
- Diagnostics explaining stat differences, including the applied rules profile name (nested inside `Diagnostics`, not top-level)

This response does not include Season or Location - those are metadata fields on the stored record, not fields the analysis endpoint echoes back.

Every successful request is persisted via `IAnalysisHistoryService` before the response is returned.

### GET /api/analyses/{id}  *(V2.1)*

Returns the full stored `AnalysisRecord` for the given id (input snapshot, problem tags, diagnostics, suggestions, ruleset/prompt versions, applied profile, timestamps, **season, location**).

Returns `404` if the id does not exist.

### GET /api/analyses  *(V2.1)*

Paged search over historical analyses. Query parameters:

| Name | Type | Notes |
|------|------|-------|
| `teamName` | string | optional filter |
| `level` | string | optional filter (`EasyBasket`, `Youth`, `Amateur`, `Pro`) |
| `tag` | string | optional ProblemTag filter |
| `fromUtc` | DateTime | optional inclusive lower bound on `CreatedUtc` |
| `toUtc` | DateTime | optional inclusive upper bound on `CreatedUtc` |
| `page` | int | defaults to `1` |
| `pageSize` | int | defaults to `20` |

`season` and `location` are **not** query filters. Each returned item does
include **season**, **location**, `problemTagsJson`, and `aiModel` as fields,
populated from what was actually submitted/used for that analysis (`season`/
`location` are `null` when not supplied).

### Game sessions *(M4A)*

`GameSessionsController` handles creating, listing, opening, and editing a game a coach is tracking. Full field list: `Docs/02-api-contracts.md`.

| Method | Route | Result |
|--------|-------|--------|
| `POST` | `/api/game-sessions` | `201 Created` + `Location`, new id every time |
| `GET` | `/api/game-sessions` | paged list (`page`, `pageSize`), newest game date first |
| `GET` | `/api/game-sessions/{id}` | `200` or `404` |
| `PUT` | `/api/game-sessions/{id}` | full replacement of the details; id and `createdUtc` kept; `200`, `404`, or `409` (M4B: the format's time structure is locked once the game has a checkpoint) |

`GameSessionRequestValidator` validates both create and update. It reuses `GameFormatDtoValidator`. `myTeam` (`Home`/`Away`) and `neutralSite` (`Yes`/`No`/`Unknown`, default `Unknown`) are strings on the wire, like `level` on analysis requests. `GameSessionMappings` reuses `AnalyzeGameMappings.ToGameFormat`. *(M4B)* `periodEndCaptureEnabled` is optional (omitted means enabled), and the response adds `periodEndCaptureEnabled` and `formatLocked`.

### Game checkpoints *(M4B)*

`GameCheckpointsController` handles listing, saving, and correcting a game's checkpoints. Scores and stats are always Home/Away. Full field list: `Docs/02-api-contracts.md`.

| Method | Route | Result |
|--------|-------|--------|
| `GET` | `/api/game-sessions/{sessionId}/checkpoints` | `200`, in game order (period, then clock descending); `404` for an unknown game |
| `GET` | `/api/game-sessions/{sessionId}/checkpoints/{checkpointId}` | `200` or `404` |
| `POST` | `/api/game-sessions/{sessionId}/checkpoints` | `201` + `Location`; `200` with the existing checkpoint when equal data is already saved there (safe retry); `409` + `existingCheckpoint` when different data holds the moment; `409` for `PeriodEnd` with period-end capture off; `400`; `404` |
| `PUT` | `/api/game-sessions/{sessionId}/checkpoints/{checkpointId}` | explicit correction (may move to a free moment); body includes the required `revision` the client opened. `200`, `400`, `404`, or `409` (`existingCheckpoint` for an occupied moment; `currentCheckpoint` when the checkpoint was corrected after `revision` - nothing is written) |

- `GameCheckpointRequestValidator` (also used for corrections) reuses `GameTimingDtoValidator` and `CheckpointTeamStatsDtoValidator`, which applies the `TeamStatsDtoValidator` rules to nullable counts. It also checks that box-score points agree with the authoritative score. `CreateGameCheckpointRequestValidator` adds `source` (`Manual`/`PeriodEnd`), and `PeriodEnd` requires the clock at 0. `CorrectGameCheckpointRequestValidator` (staff review) adds the required `revision` (>= 1).
- `StretchReviewSaveRequestValidator` requires a non-empty `operationId`, a `reviewedEvidenceFingerprint`, and `answers` (checked by the Domain's `StretchAnswers.Problems()`: known, unique choice ids; a follow-up only with its choice; Other up to 300 characters; a skipped question carries no other answer); `expectedVersion`, when given, is >= 1.
- `GameSummarySaveRequestValidator` requires a non-empty `operationId`; `expectedVersion`, when given, is >= 1.
- Whether the clock fits the game's own format is checked by `GameCheckpointService` and returned as `400` keyed `Timing`.
- Conflicts with stored data return `409` `ProblemDetails`.

### Game review *(M4C)*

`GameReviewController` is read-only. All numbers come from the Domain `GameReviewCalculator`; `GameReviewMappings` only projects them, converting game times to whole seconds. Full field list: `Docs/02-api-contracts.md`.

| Method | Route | Result |
|--------|-------|--------|
| `GET` | `/api/game-sessions/{sessionId}/review` | `200`: the game, its timeline in game order, and `canCompare`; `404` for an unknown game |
| `GET` | `/api/game-sessions/{sessionId}/review/comparison?first=&second=` | `200`: the comparison in game order, whichever id comes first; `400` when an id is missing or both are the same; `404` for an unknown game or a checkpoint not in it |

Inconsistent recorded data (a decreasing score or count) is a `200` with the affected figures withheld and flagged, not an error.

*(Staff review)* The review response also has a `verification` summary, and every checkpoint response (`GameCheckpointResponse`) has `revision` and `verification` (`NotVerified`/`Verified`/`ChangedSinceVerified`).

### Staff review *(after M4C)*

`CheckpointVerificationController` and `GameObservationsController`. Staff Review is a local prototype with no authentication or team roles: a verification records no person, and an observation's `authorName` is self-declared (`authorVerified` is always `false`). Verification covers checkpoint data only. See `Docs/ADR-0008-staff-review.md`.

| Method | Route | Result |
|--------|-------|--------|
| `PUT` | `/api/game-sessions/{sessionId}/checkpoints/{checkpointId}/verification` | body `{ "revision": n }`. `200` with the checkpoint (also when already verified); `409` with `currentCheckpoint` when it was corrected after revision `n` (nothing is verified); `400` for a missing/non-positive revision; `404` for an unknown game or checkpoint |
| `GET` | `/api/game-sessions/{sessionId}/observations` | `200`, oldest first; `404` for an unknown game |
| `POST` | `/api/game-sessions/{sessionId}/observations` | body `{ operationId, authorName, text }` (`operationId`: client-generated per submission, repeated only to retry it). `201` with the new observation; `200` with the original for a retry (same id and content); `409` with `existingObservation` for the same id with other content; `400` for invalid input; `404` for an unknown game. Append-only - no `PUT`/`DELETE` |

### Stretch reviews *(guided stretch review, save and resume)*

`StretchReviewsController`: saved drafts of the guided stretch review, one shared draft per game and checkpoint pair (`first`/`second` in either order). A local handoff prototype: drafts have no author and no approval status. The evidence a draft is saved with (`StretchEvidenceResponse`: game, both checkpoints with revision and verification status, the comparison values, and the game's observations, with a `fingerprint`) is always derived by the API, never accepted from the client. See `Docs/ADR-0010-stretch-review-save-resume.md` and `Docs/02-api-contracts.md` ("Stretch reviews").

| Method | Route | Result |
|--------|-------|--------|
| `GET` | `/api/game-sessions/{sessionId}/stretch-reviews` | `200` with the saved drafts, most recently saved first, each with `evidenceStatus` (`Current`/`Changed`/`CheckpointMissing`); `404` for an unknown game |
| `GET` | `/api/game-sessions/{sessionId}/stretch-reviews/pair?first=&second=` | `200` with `saved` (or `null`), `savedEvidenceStatus`, `current` evidence (or `null`) and `missingCheckpointIds`; `400` for missing ids or the same checkpoint twice; `404` for an unknown game, or a missing checkpoint with no saved draft |
| `PUT` | `/api/game-sessions/{sessionId}/stretch-reviews/pair?first=&second=` | body `{ operationId, expectedVersion, reviewedEvidenceFingerprint, answers }`. `201` for version 1, `200` for the next version or a retry of an applied save; `409` with `reason` `DraftConflict` (`currentDraft`), `EvidenceChanged` (`currentEvidence`), `CheckpointMissing` (`missingCheckpointIds`) or `OperationIdReused` - nothing is written; `400` for invalid input; `404` for an unknown game |

---

### Game summary *(post-game summary)*

`GameSummariesController`: one saved summary per game, written by the API from the recorded checkpoints with fixed rules. No author and no approval status. See `Docs/ADR-0011-post-game-summary.md` and `Docs/02-api-contracts.md` ("Game summary").

| Method | Route | Result |
|---|---|---|
| `GET` | `/api/game-sessions/{sessionId}/summary` | `200` with `GameSummaryStateResponse` (the saved text, `status`, `changesSinceSaved`, and the current `verification` against the revisions the summary used); `404` for an unknown game |
| `PUT` | `/api/game-sessions/{sessionId}/summary` | `201` (`Created`), `200` (`Updated`, `AlreadySaved`, `Unchanged`); `409` with `reason` `SummaryConflict` (`currentSummary`), `NoCheckpoints`, or `EvidenceKeptChanging`; `400`; `404` |

---

### Competition feeds *(owner back office)*

`OwnerController` and `OwnerCompetitionFeedsController` manage competition feed mappings.
Both require the `Owner` policy: `Authorization: OwnerKey <key>`, checked by
`Authorization/OwnerKeyAuthenticationHandler` against `OwnerAccess:Owners`. Without a
recognised key the answer is `401`. No other controller uses this policy. Only the
fixture preview contacts a provider (BALLDONTLIE). See
`Docs/ADR-0012-competition-feed-mappings.md`, `Docs/ADR-0013-balldontlie-fixture-preview.md`
and `Docs/02-api-contracts.md` ("Competition feeds").

| Method | Route | Result |
|---|---|---|
| `GET` | `/api/owner/me` | `200` `{ name }` of the key's owner |
| `GET` | `/api/owner/competition-feeds/providers` | `200`: configured providers (`id`, `displayName`, `connectionStatus`). Never an endpoint or a credential |
| `GET` | `/api/owner/competition-feeds` and `.../{id}` | `200` (each mapping with `enabled` and, separately, `provider.connectionStatus`); `404` |
| `POST` | `/api/owner/competition-feeds` | `201`; `200` for a repeated identical add; `409 DuplicateMapping` (`existingMapping`); `400` |
| `PUT` | `/api/owner/competition-feeds/{id}` | `200`; `409 MappingConflict` (`currentMapping`) or `DuplicateMapping`; `400`; `404` |
| `PUT` | `/api/owner/competition-feeds/{id}/enabled` | `200`; `409 MappingConflict` or `ProviderNotConfigured` (`currentMapping`); `400`; `404` |
| `GET` | `/api/owner/competition-feeds/{id}/fixtures?date=yyyy-MM-dd` | `200` the provider's fixtures that day; `400`; `404`; `409` (`ProviderNotConfigured`, `NoIntegration`, `CredentialsMissing`, `CompetitionNotSupported`); `429 ProviderRateLimited` (`Retry-After`); `502` |
| `GET` | `/api/owner/competition-feeds/{id}/fixtures/{fixtureId}` | `200` one fixture with `retrievedUtc`; `404 FixtureNotFound`; otherwise as above |

## Validation

- Manual FluentValidation invocation (v12+)
- Nested validation for Team, Opponent, GameFormat, and GameTiming
- Game-session requests are validated the same way, with the same 400 `ValidationProblemDetails` shape
- Invalid requests return `ValidationProblemDetails`
- Invalid requests never reach application logic

---

## What This Project Does NOT Do

- No business logic
- No basketball rules
- No AI calls
- No direct database access (delegated to `CoachHoopsAI.Persistence` via Application interfaces)

---

## Dependencies

- CoachHoopsAI.Application
- CoachHoopsAI.Domain
- CoachHoopsAI.Infrastructure
- CoachHoopsAI.Persistence (registered for DI; not referenced by controllers directly)

---

## Configuration (V2.1)

Requires a SQL Server connection string at `ConnectionStrings:CoachHoopsAI` in `appsettings.json` (or user-secrets / environment). The application fails fast at startup if it is missing.

Competition feeds:

- `OwnerAccess:Owners`: the owners of the back office, as `[{ "Name", "KeySha256" }]`.
  Each `KeySha256` is the hex SHA-256 of a random owner key. Set it in user secrets or the
  environment; ADR-0012 shows how to generate a key. Empty (the default) means every owner
  endpoint answers `401`.
- `CompetitionFeeds:Providers`: the feed providers owners can map to, keyed by provider id,
  as `{ "DisplayName", "BaseUrl", "Integration", "ApiKey" }`.
  - `BaseUrl` is optional; when set it must be an absolute https URL (http only on a
    loopback host). `Integration` (`BallDontLie`) needs a `BaseUrl`. An invalid entry
    stops the API at startup.
  - `appsettings.json` ships `balldontlie` (`https://api.balldontlie.io`, `BallDontLie`)
    without a key. The key goes in user secrets or the environment, never in
    `appsettings.json`:
    `dotnet user-secrets set "CompetitionFeeds:Providers:balldontlie:ApiKey" "<key>" --project CoachHoopsAI.Api`.
  - `Program.cs` registers `BallDontLieClient` as a typed `HttpClient` (10 s timeout, no
    redirects, default HTTP logging removed), the singleton `FeedRateLimitGate`, and
    `CompetitionFeedPreviewService`.
