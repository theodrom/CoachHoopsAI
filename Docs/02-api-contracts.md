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

Text fields are trimmed; blank optional text is stored as `null`.

### Response body (`GameSessionResponse`)

`id`, `createdUtc`, `updatedUtc`, `homeTeamName`, `awayTeamName`, `myTeam`
(`"Home"`/`"Away"`), `myTeamName`, `opponentTeamName`, `gameDate`, `gameFormat`,
`competition`, `season`, `venueName`, `city`, `neutralSite`
(`"Unknown"`/`"Yes"`/`"No"`), `officials`.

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

## Error Handling

Invalid requests return:

- HTTP 400
- ValidationProblemDetails (RFC 7807)
- Field-level errors

See `Docs/06-validation.md` for the validation rules themselves.
