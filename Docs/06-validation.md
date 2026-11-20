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

## Philosophy

Validation enforces:
- data sanity
- invariant protection

It does not enforce basketball correctness.
