# API Contracts

## POST /api/game-analysis

Runs an analysis and persists it. There is no "preview without saving" option -
every valid request is stored.

### Request fields

Required:

- `team` (TeamStats - see below)
- `opponent` (TeamStats)
- `level` (`EasyBasket`, `Youth`, `Amateur`, `Pro`)
- `gameFormat` (GameFormat - see below)
- `gameTiming` (GameTiming - see below)

Optional:

- `notes`
- `gameDate`
- `teamName`
- `opponentName`
- `competition`
- `season`
- `location`
- `rulesProfile` (string override; defaults to the level's default profile)

### TeamStats (`team` / `opponent`)

Raw box-score counts. Shooting percentages are **not** accepted as input - they
are calculated server-side from made/attempted counts where needed.

- `points`
- `fieldGoalsMade`, `fieldGoalsAttempted`
- `threePointsMade`, `threePointsAttempted`
- `freeThrowsMade`, `freeThrowsAttempted`
- `offensiveRebounds`, `defensiveRebounds`
- `assists`, `turnovers`
- `steals`, `blocks`
- `personalFouls`

### GameFormat

- `regulationPeriods`
- `regulationPeriodMinutes`
- `overtimePeriodMinutes`
- `name` (optional, descriptive only - never affects calculations)

### GameTiming

- `currentPeriod` (sequential: `1..regulationPeriods` is regulation, beyond that is overtime)
- `clockRemainingSeconds`

### Response fields (`AnalyzeGameResponse`)

- `analysisId` (Guid of the persisted record)
- `problemTags` (array of strings, e.g. `["TurnoverProblem", "FoulsProblem"]`).
  These are the raw `ProblemTag` enum names, stable for any API consumer - but
  `TooManyThreePointAttempts`'s literal name overstates what it means: it
  fires on a high three-point attempt share combined with a below-threshold
  three-point percentage, which is a coaching-judgment signal worth a look,
  not proof that a different shot mix would have scored more (see
  `Docs/03-domain-and-rules.md`). Its coach-facing display meaning - shown in
  Admin, and used in place of the raw name when this tag is sent to the LLM -
  is "High three-point share with low three-point percentage." The enum
  name/ordinal in this API response is unchanged; only its documented meaning
  differs from its literal wording.
  Retired tags (`LackOfPaintPressure`, `DefensiveReboundProblem`,
  `PerimeterDefenseProblem`, `InteriorDefenseProblem`,
  `TransitionDefenseProblem`, `PaceControlProblem`) are never emitted by new
  analyses, but their names are unchanged and may still appear in historical
  analysis records. The score margin that the retired `PaceControlProblem`
  used to flag is still returned as `diagnostics.pointsDiff`.
- `suggestions`: `{ offense: [...], defense: [...], other: [...] }`, each item `{ suggestion, reason }`
- `diagnostics`: `{ pointsDiff, turnoversDiff, offensiveReboundsDiff, defensiveReboundsDiff, threePointPctDiff, threePointAttemptsDiff, foulsDiff, teamFieldGoalPercentage, opponentFieldGoalPercentage, fieldGoalPctDiff, appliedRulesProfile }`

`appliedRulesProfile` lives **inside** `diagnostics`, not as a separate top-level
response field.

## GET /api/analyses/{id}

Returns the full stored analysis record: `id`, `createdUtc`, `level`,
`requestedRulesProfile`, `appliedRulesProfile`, `gameDate`, `teamName`,
`opponentName`, `season`, `location`, `rulesetVersion`, `promptVersion`,
`aiModel`, `inputJson`, `problemTagsJson`, `diagnosticsJson`, `suggestionsJson`.

`problemTagsJson` and `aiModel` exist on this stored-record shape and on the
list/search endpoint below - they are **not** part of the `POST
/api/game-analysis` response above.

Returns `404` if the id does not exist.

## GET /api/analyses

Paged search over historical analyses. Query parameters: `teamName`, `level`,
`tag`, `fromUtc`, `toUtc`, `page` (default `1`), `pageSize` (default `20`).

`season` and `location` are **not** currently query filters, even though they
are returned on each item (see below).

Returns `{ page, pageSize, total, items: [...] }`. Each item: `id`,
`createdUtc`, `level`, `appliedRulesProfile`, `gameDate`, `teamName`,
`opponentName`, `season`, `location`, `problemTagsJson`, `aiModel`.

`season`/`location` are populated from the request's metadata when supplied,
and `null` when not (they are never defaulted to a value). `aiModel` is
populated from the identifier the LLM client that produced the suggestions
actually reports - `"Fake"` when the fake client is active, otherwise the
configured OpenAI model name.

Example item:

```json
{
  "id": "...",
  "createdUtc": "...",
  "level": "...",
  "appliedRulesProfile": "...",
  "gameDate": "...",
  "teamName": "...",
  "opponentName": "...",
  "season": "2025/2026",
  "location": "Home Arena",
  "problemTagsJson": "[1,3,7]",
  "aiModel": "gpt-4.1-mini"
}
```

## Game sessions (M4A)

A game session is a single game a coach is tracking. It gets a stable `id` on
creation, before any analysis exists, and keeps it through every later edit.
Game sessions are not linked to analyses yet, and the analysis endpoints above
are unchanged. See `Docs/ADR-0005-game-sessions.md`.

### Request body (`GameSessionRequest`)

Used by both create (`POST`) and update (`PUT`). An update is a **full
replacement** of the details: send every field you want to keep. The id comes
from the route, never from the body.

Required:

- `homeTeamName`, `awayTeamName` - the designated Home and Away teams
- `myTeam` - `"Home"` or `"Away"` (case-insensitive): which side is the coach's
  team. Stored as a side, not a name, so it survives a team rename.
- `gameDate` - calendar date, `"yyyy-MM-dd"`; past and future dates allowed
- `gameFormat` - the same GameFormat object as `POST /api/game-analysis`

Optional:

- `competition`, `season`, `venueName`, `city`
- `neutralSite` - `"Yes"`, `"No"`, or `"Unknown"` (case-insensitive). Omitted or
  `null` means `"Unknown"`, which stays distinct from `"No"`.
- `officials` - array of names; blank entries are dropped, names are trimmed
- `periodEndCaptureEnabled` *(M4B)* - `true`/`false`: whether the coach confirms
  period ends (each confirmation saves a 0:00 checkpoint). Omitted or `null` means
  `true`, the default; `false` is the per-game opt-out.

Text fields are trimmed; blank optional text is stored as `null`.

### Response body (`GameSessionResponse`)

`id`, `createdUtc`, `updatedUtc`, `homeTeamName`, `awayTeamName`, `myTeam`
(`"Home"`/`"Away"`), `myTeamName`, `opponentTeamName`, `gameDate`, `gameFormat`,
`competition`, `season`, `venueName`, `city`, `neutralSite`
(`"Unknown"`/`"Yes"`/`"No"`), `officials`,
`periodEndCaptureEnabled`, and `formatLocked` *(M4B)* - `true` once the game has a
checkpoint, after which the format's time structure can no longer change.

`myTeamName` and `opponentTeamName` are derived from `myTeam` and the current
team names on every read. They are not stored.

### POST /api/game-sessions

Creates a game. Returns `201 Created` with a `Location` header pointing to
`/api/game-sessions/{id}` and the created `GameSessionResponse`. Every call
creates a new id, even when the teams and date match an existing game.

### GET /api/game-sessions/{id}

Returns the `GameSessionResponse`, or `404` if the id does not exist.

### GET /api/game-sessions

Paged list. Query parameters: `page` (default `1`), `pageSize` (default `20`,
clamped to `1..100`). Returns `{ page, pageSize, total, items: [GameSessionResponse...] }`,
newest `gameDate` first, then newest `createdUtc` first.

### PUT /api/game-sessions/{id}

Replaces the game's details, keeping its `id` and `createdUtc`, and returns
`200` with the updated `GameSessionResponse`. Returns `404` if the id does not
exist. Concurrent edits are last-write-wins.

*(M4B)* Once the game has a checkpoint (`formatLocked: true`), changing
`gameFormat.regulationPeriods`, `regulationPeriodMinutes`, or
`overtimePeriodMinutes` returns `409 Conflict` (ProblemDetails, title "The game
format is locked.") and nothing is saved. Every other field, including
`gameFormat.name`, stays editable. This is safe against a first checkpoint saved
at the same moment - see `Docs/ADR-0006-game-checkpoints.md`. The lock is
permanent (checkpoints cannot be deleted), so a game whose checkpoints were
saved under the wrong format has to be replaced by a new game.

## Game checkpoints (M4B)

A checkpoint is the cumulative state of one game at one moment: a period and the
clock remaining, the score of the designated **Home and Away** sides, and
optional cumulative box-score counts. There is at most one checkpoint per game,
period, and clock. All routes are scoped to a game session, and return `404` when
the game (or the checkpoint) does not exist. See
`Docs/ADR-0006-game-checkpoints.md`.

| Method | Route | Result |
|---|---|---|
| `GET` | `/api/game-sessions/{sessionId}/checkpoints` | `200`, array in game order |
| `GET` | `/api/game-sessions/{sessionId}/checkpoints/{checkpointId}` | `200` or `404` |
| `POST` | `/api/game-sessions/{sessionId}/checkpoints` | save: `201`, `200` (already saved), `400`, `404`, `409` |
| `PUT` | `/api/game-sessions/{sessionId}/checkpoints/{checkpointId}` | correct: `200`, `400`, `404`, `409` |

### Request body (`GameCheckpointRequest` / `CreateGameCheckpointRequest`)

Required:

- `timing` - `{ currentPeriod, clockRemainingSeconds }`, the same GameTiming shape
  as `POST /api/game-analysis`: sequential period (`1..regulationPeriods`, then
  OT1, OT2, ...) and whole seconds left. Validated against the **game's own**
  `gameFormat`.
- `homeScore`, `awayScore` - cumulative score of the Home and Away sides (not
  "my team"/"opponent"). The score is authoritative.

Optional:

- `homeStats`, `awayStats` - cumulative counts with the same 14 field names as
  `TeamStatsDto` (`points`, `fieldGoalsMade`, ... `personalFouls`), each one
  nullable. An omitted or `null` count is **unknown**, never zero.
- `source` *(POST only)* - `"Manual"` (default when omitted) or `"PeriodEnd"`
  (case-insensitive). `"PeriodEnd"` is the "Confirm period end" action: it must
  be at `clockRemainingSeconds: 0`, and the game must have
  `periodEndCaptureEnabled`. A correction (`PUT`) has no `source`, because the
  original capture source is kept.

### Response body (`GameCheckpointResponse`)

`id`, `gameSessionId`, `timing`, `homeScore`, `awayScore`, `homeStats` and
`awayStats` (every field present, with `null` for unknown), `source`
(`"Manual"`/`"PeriodEnd"`), `createdUtc`, and `correctedUtc` (`null` until the
checkpoint is first corrected).

### GET .../checkpoints

All checkpoints of the game in **game order**: period ascending, then clock
remaining descending. End of Q2 (`period 2, 0`) is listed before start of Q3
(`period 3, 600` in a 4x10 game). They share an elapsed game time but are
different moments.

### POST .../checkpoints (save)

- `201 Created` with a `Location` header and the new checkpoint. The game's
  format becomes locked (see `PUT /api/game-sessions/{id}`).
- `200 OK` with the **existing** checkpoint when one with exactly the same data
  (timing, scores, and stats) is already saved at that moment. A retry is safe
  and stores nothing new.
- `409 Conflict` when a checkpoint with **different** data holds that moment.
  The ProblemDetails body carries `existingCheckpoint` (a
  `GameCheckpointResponse`): edit that checkpoint with `PUT` instead.
- `409 Conflict` for `source: "PeriodEnd"` when the game has period-end capture
  turned off.
- `400` for invalid input, including a clock longer than the period it is in.
  The error is keyed `Timing` when the game's format rejects it.

Concurrent saves of one moment cannot both store a checkpoint: the database's
unique index decides. The losing request gets `200` (same data) or `409`
(different data).

### PUT .../checkpoints/{checkpointId} (correct)

An explicit correction: a full replacement of `timing`, scores, and stats. It may
move the checkpoint to another free moment. `id`, `source`, and `createdUtc` are
kept, and `correctedUtc` is set. It returns `200` (also when nothing changed),
or `409` with `existingCheckpoint` when another checkpoint holds the target
moment. A period-end checkpoint must stay at `0` seconds, though its period can
be corrected.

## Error Handling

Invalid requests return:

- HTTP 400
- ValidationProblemDetails (RFC 7807)
- Field-level errors

Requests that clash with stored game data (M4B: a checkpoint already at that
moment, a locked format, or period-end capture turned off) return HTTP 409 with
ProblemDetails (`title`, `detail`).

See `Docs/06-validation.md` for the validation rules themselves.
