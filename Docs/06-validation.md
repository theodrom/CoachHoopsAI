# Validation

Validation occurs at the API boundary.

## Technology
- FluentValidation v12+
- Manual invocation

## Key Properties

- Nested validation for Team, Opponent, GameFormat, and GameTiming
- Invalid requests never reach application logic
- Errors returned as ValidationProblemDetails

## Team / Opponent (raw box-score stats)

- All counts must be `>= 0`
- `FieldGoalsMade <= FieldGoalsAttempted`
- `ThreePointsMade <= ThreePointsAttempted`
- `FreeThrowsMade <= FreeThrowsAttempted`
- `ThreePointsMade <= FieldGoalsMade` (a three-pointer is also a field goal)
- `ThreePointsAttempted <= FieldGoalsAttempted`

## GameFormat

- `RegulationPeriods > 0`
- `RegulationPeriodMinutes > 0`
- `OvertimePeriodMinutes > 0`

## GameTiming

- `CurrentPeriod >= 1`
- `ClockRemainingSeconds >= 0`
- `ClockRemainingSeconds` cannot exceed the applicable period length -
  `RegulationPeriodMinutes` while `CurrentPeriod` is regulation,
  `OvertimePeriodMinutes` once it's overtime. This check needs GameFormat and
  GameTiming together, so it runs at the request level rather than on either
  object's own validator.

## Game sessions (`GameSessionRequest`, M4A)

Applies to both `POST /api/game-sessions` and `PUT /api/game-sessions/{id}`.

- `HomeTeamName`, `AwayTeamName`: required (not blank), at most 80 characters.
  They **may be identical** (e.g. two squads of the same club). The sides are
  told apart by role, and `MyTeam` is a side, not a name.
- `MyTeam`: required, and must be `Home` or `Away` (case-insensitive). Numeric
  strings such as `"0"` are rejected.
- `GameDate`: required, year `>= 1900`. Past and future dates are allowed.
- `GameFormat`: required. It is validated by the same `GameFormatDtoValidator`
  as analysis requests (see GameFormat above). There is no timing on a game
  session, so the clock-vs-period cross-field rule does not apply.
- `NeutralSite`: optional. If present, it must be `Yes`, `No`, or `Unknown`
  (case-insensitive).
- `Competition` at most 120 characters, `Season` 20, `VenueName` 120,
  `City` 80.
- `Officials`: at most 10 non-blank names, each at most 80 characters.
- `PeriodEndCaptureEnabled` *(M4B)*: optional boolean; omitted means enabled.
- *(M4B)* The **format lock** is a stored-state rule, not request validation:
  once the game has a checkpoint, a change to `RegulationPeriods`,
  `RegulationPeriodMinutes`, or `OvertimePeriodMinutes` is rejected with `409`.
  The format `Name` is not part of the lock.

## Game checkpoints (`GameCheckpointRequest`, M4B)

Applies to `POST /api/game-sessions/{id}/checkpoints` (save) and `PUT
.../checkpoints/{checkpointId}` (correct).

At the request (`GameCheckpointRequestValidator`):

- `Timing`: required. It is validated by the same `GameTimingDtoValidator` as
  analysis requests (`CurrentPeriod >= 1`, `ClockRemainingSeconds >= 0`).
- `HomeScore`, `AwayScore`: required, `>= 0`. `0`-`0` is valid.
- `HomeStats`, `AwayStats`: optional. They are validated by
  `CheckpointTeamStatsDtoValidator`, which applies the `TeamStatsDtoValidator`
  rules to counts that may be unknown. Every known count must be `>= 0`. Each
  made/attempted pair (and three-pointers as a subset of field goals) is checked
  only when both counts are known. For a fully known side it accepts and rejects
  exactly what `TeamStatsDtoValidator` does, with the same messages.
- **The score is authoritative**:
  - A known `Points` count must equal that side's score.
  - Once `FieldGoalsMade`, `ThreePointsMade`, and `FreeThrowsMade` are all known,
    `2 x FGM + 3PM + FTM` must equal the score as well.
  - Partial makes are not checked against the score.
- `Source` (save only): `Manual` or `PeriodEnd` (case-insensitive), with
  omitted meaning `Manual`. Numeric strings are rejected. `PeriodEnd` requires
  `ClockRemainingSeconds = 0`.

Against the game (`GameCheckpointService`, using the stored `GameFormat` through
`CheckpointRules.ValidateTiming`), reported as `400` keyed `Timing`:

- The clock cannot exceed the length of the period it is in: the period length
  in regulation, the overtime length in overtime. Overtime is open-ended (OT1,
  OT2, ...), as `GameTiming` defines it.
- A period-end checkpoint stays at 0:00 when corrected.

Stored-state conflicts, reported as `409`, are covered in `Docs/02-api-contracts.md`:
an occupied moment with different data, and period-end capture turned off.
Checkpoints are **not** required to have rising scores across the game.

## Game review comparison (M4C)

`GET /api/game-sessions/{id}/review/comparison`:

- `first` and `second` are both required checkpoint ids (`400`, keyed `first`/
  `second`, when missing or empty).
- They must be different checkpoints (`400`, keyed `second`).
- Both must belong to the game (`404` otherwise).

Inconsistent recorded data is **not** a validation error. A decreasing score or
count, or more interval makes than attempts, is returned as part of a `200`
comparison (flagged, with the affected figures withheld) so the coach can see what
to correct.

## Philosophy

Validation enforces:
- data sanity
- invariant protection

It does not enforce basketball correctness.

## Staff review (`CheckpointVerificationRequest`, `CorrectGameCheckpointRequest`, `GameObservationRequest`)

- `CheckpointVerificationRequestValidator`: `Revision` is required and `>= 1`
  (`400`, keyed `Revision`). Whether it is still the current revision is decided by
  `GameCheckpointService.VerifyAsync` against the stored checkpoint, and a stale
  revision is a `409`, not a validation error.
- `CorrectGameCheckpointRequestValidator` (checkpoint `PUT`): every
  `GameCheckpointRequestValidator` rule, plus `Revision` required and `>= 1`
  (`400`, keyed `Revision`). A stale revision is decided by
  `GameCheckpointService.CorrectAsync` (`409` with `currentCheckpoint`), before
  the timing and moment checks.
- `GameObservationRequestValidator`: `OperationId` is required and not the empty
  GUID (`400`, keyed `OperationId`). Whether it was used before is decided by
  `GameObservationService.AddAsync` (a retry is `200`, a reuse for other content
  `409`). `AuthorName` and `Text` are required and may
  not be whitespace only; after trimming, `AuthorName` is at most 80 characters and
  `Text` at most 4000 (the stored values are trimmed). The author name is not
  checked against any identity - there is none yet.

## Competition feeds (`CompetitionFeedMappingRequest`, `CompetitionFeedEnabledRequest`)

Owner endpoints only (`/api/owner/competition-feeds`). See
`Docs/ADR-0012-competition-feed-mappings.md`.

- `CompetitionFeedMappingRequestValidator`. Every value is trimmed before it is checked
  and stored.
  - `CompetitionName`: required, at most 120 characters.
  - `Country`: required, at most 80 characters.
  - `Season`: optional, at most 20 characters. Blank means none.
  - `ProviderId`: lower-case letters, digits and hyphens, at most 50 characters.
  - `ExternalCompetitionId`: required, at most 100 characters. It must start with a letter
    or digit and may contain only letters, digits and `. _ : -`. This refuses a URL,
    slash, space, `?`, `#`, `%` or `@`, so the id can never act as a URL, path or host.
  - `ExpectedVersion`: `>= 1` when present. An edit requires it (checked by the
    controller), and a create ignores it.
  - Shape errors are `400`, keyed by field. Whether `ProviderId` is configured on the
    server is decided by `CompetitionFeedMappingService` against the configuration. An
    unconfigured provider is also a `400` keyed `ProviderId`.
- `CompetitionFeedEnabledRequestValidator`: `Enabled` and `ExpectedVersion` are required,
  with `ExpectedVersion >= 1`. A stale version or an unconfigured provider (when enabling)
  is a `409`, not a validation error.
- Server configuration is validated when the API starts
  (`CompetitionFeedsOptionsValidator`).
  - Each provider id follows the `ProviderId` rule.
  - `DisplayName` is required.
  - `BaseUrl`, when set, must be an absolute `https` URL (or `http` on a loopback host,
    for a local stand-in) without user info, query or fragment.
  - `Integration`, when set, must be a known integration (`BallDontLie`) and needs a
    `BaseUrl`. `ApiKey` is optional; without it the status is `CredentialsMissing`.
  - A failing entry stops the API from starting.
- Fixture preview (ADR-0013), checked by `OwnerCompetitionFeedsController`:
  - `date`: required, exactly `yyyy-MM-dd`, else `400` keyed `Date`.
  - `fixtureId`: the same identifier rule as `ExternalCompetitionId`
    (`CompetitionFeedRules.IsValidFixtureId`), else `400` keyed `FixtureId`.
  - `BallDontLieClient` also requires a numeric game id (`^\d{1,18}$`); anything else is
    answered as not found without a request to the provider.
