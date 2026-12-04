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

Staff review (additive): `revision` (`1` when saved, `+1` for each correction that
changes the entry) and `verification` - `{ status, verifiedRevision, verifiedUtc }`
with `status` `"NotVerified"`, `"Verified"` (the current revision was checked), or
`"ChangedSinceVerified"` (corrected after an earlier revision was checked).
`verifiedRevision`/`verifiedUtc` are `null` until first verified. See
"Staff review" below.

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

An explicit correction: a full replacement of `timing`, scores, and stats, plus
the required `revision` of the checkpoint as the client displayed it
(`CorrectGameCheckpointRequest`; `400` keyed `Revision` when missing or below 1).
It may move the checkpoint to another free moment. `id`, `source`, and
`createdUtc` are kept, and `correctedUtc` is set. It returns `200` (also when
nothing changed), or `409` with `existingCheckpoint` when another checkpoint
holds the target moment.

*(Staff review)* If the checkpoint is no longer at `revision` - someone else
corrected it after it was opened - nothing is written and the response is `409`
(title "The checkpoint was changed after you opened it.") with
`currentCheckpoint`, the current `GameCheckpointResponse`. The client should show
it next to the user's edit and let them decide; to apply the edit anyway, send it
again with `currentCheckpoint.revision`. The revision is checked before the
entry, so the conflict is reported even if the entry has other problems. When
the current data already equals the submitted entry, the stale `revision` is
not a conflict: `200` with the unchanged checkpoint (safe retry). The server
never replays a stale correction. A period-end checkpoint must stay at `0` seconds, though its period can
be corrected. A correction that changes the entry increments `revision`, so a
previous staff verification becomes `ChangedSinceVerified`; one that changes
nothing keeps both.

## Game review (M4C)

Read-only. Every number is computed by the Domain `GameReviewCalculator` from the
game's stored format and My-team side and its saved checkpoints; nothing is stored.
Game times are whole seconds (clocks are whole seconds and period lengths whole
minutes). See `Docs/ADR-0007-game-review.md`.

| Method | Route | Result |
|---|---|---|
| `GET` | `/api/game-sessions/{sessionId}/review` | `200` with the game and its timeline; `404` for an unknown game |
| `GET` | `/api/game-sessions/{sessionId}/review/comparison?first={id}&second={id}` | `200` with the comparison; `400` when an id is missing or both ids are the same; `404` for an unknown game, or a checkpoint that is unknown or belongs to another game |

### GET .../review (`GameReviewResponse`)

- `game` - the `GameSessionResponse` (matchup, sides, `myTeam`, date, format,
  venue, competition, ...).
- `timeline` - the saved checkpoints in game order. Each entry has `checkpoint`
  (a `GameCheckpointResponse`), `elapsedGameSeconds` (game time played, via
  `GameTiming.ElapsedGameTime` under the game's format), `sincePreviousSeconds`
  (the unobserved game time since the previous checkpoint; `null` for the first),
  `myTeamMargin` (My team's score minus the opponent's), and
  `scoreDecreasedSincePrevious`. End of a period and start of the next are separate
  entries with the same `elapsedGameSeconds`.
- `canCompare` - `true` once the game has two checkpoints.
- The response does **not** say whether the game is complete. The stored data
  cannot establish it (no game status, no tie or overtime rule in `GameFormat`), so
  the latest timeline entry is only the latest recorded score. A 0:00 checkpoint
  establishes the end of its period ("End of Q4", "End of OT1"), nothing more.
- `verification` *(staff review)* - `{ total, verified, notVerified,
  changedSinceVerified, needsVerification, allVerified }` across the game's
  checkpoints (`allVerified` is `false` for a game without checkpoints). Each
  timeline `checkpoint` carries its own `verification`, and so do a comparison's
  `from`/`to`; a comparison is available whatever their status.

### GET .../review/comparison (`CheckpointComparisonResponse`)

`first` and `second` can be given in either order: `from` is always the earlier
checkpoint in game order and `to` the later.

- `fromElapsedGameSeconds`, `toElapsedGameSeconds`, `elapsedGameSeconds` (0 for
  end of a period vs start of the next).
- `myTeam` - `"Home"` or `"Away"`.
- `scoresConsistent` and `decreasedScoreSides` - if either side's cumulative score
  is lower at `to`, `scoresConsistent` is `false`, the side is listed, and
  `homePoints`, `awayPoints`, `myTeamPoints`, `opponentPoints`, and
  `myTeamMarginChange` are `null`. Both recorded scores are always in `from`/`to`.
- `homePoints`, `awayPoints`, `myTeamPoints`, `opponentPoints` - points scored in
  the interval.
- `fromMyTeamMargin`, `toMyTeamMargin` (always present) and `myTeamMarginChange`.
- `homeStats`, `awayStats` - `counts`: all 14 `TeamStats` counts in box-score order,
  each `{ stat, from, to, value, status }`. `status` is `"Known"` (both endpoints
  recorded it for this side and it did not go down; `value = to - from`),
  `"Unknown"` (missing at an endpoint; `value` is `null`), or `"Decreased"` (lower
  at `to`; flagged, `value` is `null`). Plus `fieldGoalPercentage`,
  `threePointPercentage`, `freeThrowPercentage`, each `{ status, value }` with
  `status` `"Available"` (`value` is a 0..1 ratio at full precision),
  `"NoAttempts"`, `"Unknown"`, or `"Inconsistent"` (more interval makes than
  attempts).

Example (My team = Away; Q3 6:00 Home 50 / Away 40, Q3 4:00 Home 52 / Away 52):
`elapsedGameSeconds: 120`, `homePoints: 2`, `awayPoints: 12`,
`fromMyTeamMargin: -10`, `toMyTeamMargin: 0`, `myTeamMarginChange: 10` - the same
whichever checkpoint is passed as `first`.

## Staff review (first slice, after M4C)

Staff verify the recorded data of each checkpoint and add their own observations.
See `Docs/ADR-0008-staff-review.md`. This is a **local prototype**: there is no
authentication or team roles yet, so a verification records no person, and an
observation's author name is self-declared. Verification covers a checkpoint's
moment, scores, and box-score counts only - not game details.

| Method | Route | Result |
|---|---|---|
| `PUT` | `/api/game-sessions/{sessionId}/checkpoints/{checkpointId}/verification` | `200` with the `GameCheckpointResponse` (also when that revision was already verified); `409` when the checkpoint was corrected after the given revision; `400` for a missing or non-positive `revision`; `404` for an unknown game or checkpoint (or one of another game) |
| `GET` | `/api/game-sessions/{sessionId}/observations` | `200` with the observations, oldest first; `404` for an unknown game |
| `POST` | `/api/game-sessions/{sessionId}/observations` | `201` with the new observation; `200` with the original when this `operationId` was already stored with the same content (retry); `409` with `existingObservation` when the `operationId` was used for different content; `400` for invalid input (including a missing `operationId`); `404` for an unknown game |

### PUT .../verification (`CheckpointVerificationRequest`)

`{ "revision": 2 }` - the `revision` of the checkpoint the staff member checked,
as returned by the API. It is verified only if it is still the current revision.
Otherwise nothing is verified and the `409` ProblemDetails carries
`currentCheckpoint` (a `GameCheckpointResponse`) with the data to check instead.
This is not period-end confirmation: a `"PeriodEnd"` `source` only says how a
checkpoint was captured.

### Observations (`GameObservationRequest` / `GameObservationResponse`)

Request: `operationId` (required, non-empty GUID), `authorName` (required, up to
80 characters after trimming) and `text` (required, up to 4000 characters after
trimming; line breaks are kept). Response: `id`, `gameSessionId`, `operationId`,
`authorName`, `authorVerified` (always `false` until staff sign-in exists -
clients must not present the name as a verified identity), `text`, `createdUtc`.
Observations are append-only: there is no `PUT` or `DELETE`.

**Retry contract.** Generate a new `operationId` for each observation the user
submits, and send the same one again only to retry that submission (e.g. after a
timeout or a dropped connection, when it is unknown whether the first attempt was
stored). A game stores at most one observation per `operationId` (unique index):

| Request | Response | Stored |
|---|---|---|
| New `operationId` | `201`, the new observation | one new row |
| Same `operationId`, same `authorName` and `text` (compared after trimming) | `200`, the original observation (its `id` and `createdUtc`) | nothing new |
| Same `operationId`, different content | `409`, ProblemDetails with `existingObservation` | nothing |
| Different `operationId`, identical text | `201` - a separate observation | one new row |

Concurrent attempts with one `operationId` store one row; each gets that
observation.

## Stretch reviews (saved guided stretch reviews)

Saved drafts of the guided stretch review (ADR-0009), for handing a review to the
next coach. See `Docs/ADR-0010-stretch-review-save-resume.md`. A game has at most
**one shared draft per pair of checkpoints**; `first`/`second` may name the pair in
either order and address the same draft. This is a **local handoff prototype**:
drafts have no author and no approval status, and any explicit save replaces the
previous version (no history is kept). Reading a pair writes nothing.

| Method | Route | Result |
|---|---|---|
| `GET` | `/api/game-sessions/{sessionId}/stretch-reviews` | `200` with the game's saved drafts, most recently saved first (`StretchReviewListItemResponse`: `draft`, `evidenceStatus`); `404` for an unknown game |
| `GET` | `/api/game-sessions/{sessionId}/stretch-reviews/pair?first=&second=` | `200` with `StretchReviewPairResponse`; `400` for a missing/empty id or the same checkpoint twice; `404` for an unknown game, or when a checkpoint of the pair does not exist **and** no draft is saved for it |
| `PUT` | `/api/game-sessions/{sessionId}/stretch-reviews/pair?first=&second=` | `201` with the first version; `200` with a new version, or with the stored version for a retry of an applied save; `409` (nothing written, see below); `400` for invalid input; `404` for an unknown game |

### Evidence (`StretchEvidenceResponse`)

What a review is based on, **always derived by the API** from the stored game, the
two checkpoints (through `GameReviewCalculator.Compare`) and the game's observations;
never accepted from the client. Fields: `fingerprint`; `game` (team names, `myTeam`,
`myTeamName`, `opponentTeamName`, the three format numbers); `from`/`to` in game
order, whichever order the pair was given in (`id`, `revision`, `verificationStatus`,
`currentPeriod`, `clockRemainingSeconds`, `homeScore`, `awayScore`);
`fromElapsedGameSeconds`, `toElapsedGameSeconds`, `elapsedGameSeconds`;
`scoresConsistent`, `decreasedScoreSides`; `homePoints`/`awayPoints`/
`myTeamPoints`/`opponentPoints` (`null` when scores decreased);
`fromMyTeamMargin`, `toMyTeamMargin`, `myTeamMarginChange` (`null` likewise); and
`observations` (every staff observation of the game, oldest first: `id`,
`authorName`, `authorVerified` - always `false`, `text`, `createdUtc`). Observations
are recorded for the game and are **not linked to the stretch**.

Interval box-score counts are not part of the evidence (the stretch review does not
show them); a box-score correction still changes the evidence, because it raises the
checkpoint's `revision`. `fingerprint` is a SHA-256 hex string over a canonical text
of all of the above: equal evidence always has the same fingerprint. Clients treat it
as opaque.

### GET .../pair (`StretchReviewPairResponse`)

`firstCheckpointId`/`secondCheckpointId` (the pair in storage order), `saved` (the
draft, or `null`), `savedEvidenceStatus` (`Current`, `Changed`, `CheckpointMissing`;
`null` without a draft), `current` (the evidence the data gives now; `null` when a
checkpoint is missing) and `missingCheckpointIds`. A saved draft is returned with its
**saved** evidence even when a checkpoint has since been removed, so it stays
readable.

A draft (`StretchReviewDraftResponse`): `id`, `gameSessionId`, the pair, `version`
(1, 2, ...), `answers`, `evidence` (as saved), `createdUtc`, `savedUtc`.

### PUT .../pair (`StretchReviewSaveRequest`)

| Field | Rule |
|---|---|
| `operationId` | Required, non-empty GUID. New for each save the coach makes; repeated unchanged only to retry that save |
| `expectedVersion` | The saved version the coach opened; omit when no draft was saved. `>= 1` when present |
| `reviewedEvidenceFingerprint` | Required: the `fingerprint` of the evidence the coach's preview was built from |
| `answers` | Required. `choices`: ids from `slow-back`, `hard-shots`, `turnovers`, `second-chances`, `defense-held`, `good-shots`, no duplicates. `slowBackWhen`: `after-turnovers`, `after-shots`, `both`, `not-sure`, only with `slow-back`. `other`: `null` when not ticked, at most 300 characters. `notSure`, `skipped`: a skipped question has no other answer |

The API checks, in this order, and writes nothing unless all pass:

| Situation | Response |
|---|---|
| The stored version was written by this `operationId`, with the same answers and fingerprint (a retry) | `200`, the stored version |
| ... with different content | `409`, `reason: "OperationIdReused"`, `currentDraft` |
| A draft is stored and its version is not `expectedVersion` (or `expectedVersion` was omitted) | `409`, `reason: "DraftConflict"`, `currentDraft` |
| A checkpoint of the pair no longer exists | `409`, `reason: "CheckpointMissing"`, `missingCheckpointIds` |
| The data now gives evidence with a different fingerprint | `409`, `reason: "EvidenceChanged"`, `currentEvidence` |
| Otherwise | `201` (version 1) or `200` (version + 1); the draft is saved with the evidence derived now |

The version and evidence checks are made again inside the write itself, which holds
the game's session row and both checkpoint rows while it re-derives the evidence. A
change to the evidence (a correction, verification, new observation, team rename or
deleted checkpoint) therefore either commits before the write - and the save gets
`EvidenceChanged`/`CheckpointMissing`, nothing written - or waits until the save has
committed, after which `GET .../pair` reports the saved draft's evidence as `Changed`
(or `CheckpointMissing`). A save is never stored against evidence that had already
changed when it committed.

Every `409` is ProblemDetails with the extensions `reason`, `currentDraft`,
`currentEvidence` and `missingCheckpointIds` (whichever apply; the others are `null`
or empty). An update is one conditional `UPDATE ... WHERE Version = @expected`, so of
two saves naming the same version exactly one is written; the other gets
`DraftConflict`, or `200` if it was a retry of the winning save. Only the latest
operation id per draft is kept: a retry of a save that was applied and then replaced
by someone else gets `DraftConflict`, never an overwrite.

## Game summary (post-game summary)

One saved summary per game, written by the API from the recorded checkpoints with
fixed rules (`GameSummaryWriter`, `generator: "rules-1"`). See
`Docs/ADR-0011-post-game-summary.md`. No author and no approval status; a refresh
replaces the stored version (no history). Reading writes nothing.

| Method | Route | Result |
|---|---|---|
| `GET` | `/api/game-sessions/{sessionId}/summary` | `200` with `GameSummaryStateResponse`; `404` for an unknown game |
| `PUT` | `/api/game-sessions/{sessionId}/summary` | `201` with the first version; `200` with a new version, a retry of an applied save, or `Unchanged`; `409` (nothing written, see below); `400` for invalid input; `404` for an unknown game |

### GET .../summary (`GameSummaryStateResponse`)

- `game` (`GameSessionResponse`), `checkpointCount`, `canCreate` (at least one checkpoint).
- `status`: `None` (nothing saved), `UpToDate`, or `DataChanged` (a checkpoint was
  added, corrected, or is gone, or the team details changed since the save). A stale
  summary is still returned with its saved text.
- `saved` (`GameSummaryResponse`, or `null`): `id`, `gameSessionId`, `version`,
  `generator`, `evidenceFingerprint`, `createdUtc`, `savedUtc`; `sections` - the text
  as written, in order, each `{ key, title, lines: [{ key, text }], table? }` (keys:
  `coverage`, `margin-changes`, `development`, `periods`, `extremes`, `box-score`,
  `scope`; a section without content is left out; `box-score` has a `table` with
  `homeHeading`, `awayHeading`, `rows: [{ key, label, home, away }]`, or a `none`
  line when nothing was recorded); `changeNote` (`null` for version 1, otherwise
  `fromVersion`, `textChanged`, `lines` - kept until the next successful refresh); and
  `checkpoints` - the checkpoints the summary used, in game order (`id`, `revision`,
  `label`, `verificationAtSave`). `verificationAtSave` is a snapshot for reference
  only. It is captured while the summary is prepared, before the write transaction, so
  a verification that commits between preparation and commit is not in it. Despite its
  name, it is not read at commit. Use `verification` for the current state.
- `changesSinceSaved`: lines describing what changed (empty unless `DataChanged`).
- `verification` (`null` without a saved summary): the **current** verification of
  each checkpoint the summary used, against the revision it used - counts
  (`checkpoints`, `verified`, `notVerified`, `changedSinceSummary`,
  `noLongerRecorded`, `latestVerified`) and `items` (`checkpointId`, `label`,
  `revision`, `currentRevision`, `state`, `isLatest`). `state` is `Verified` only when
  the checkpoint still has that revision and that revision was verified;
  `ChangedSinceSummary` when it was corrected since (no verification of the newer data
  applies to the saved text); `NotVerified`; or `NoLongerRecorded`. Verification is
  never part of the saved text or the fingerprint.

### PUT .../summary (`GameSummarySaveRequest`)

| Field | Rule |
|---|---|
| `operationId` | Required, non-empty GUID. New for each save; repeated unchanged only to retry it |
| `expectedVersion` | The saved version the coach saw; omit to create the first summary. `>= 1` when present |

The summary is always written from the stored data; the request carries nothing else.
Checks, in order, writing nothing unless all pass:

| Situation | Response |
|---|---|
| The stored version was written by this `operationId` (a retry) | `200`, `outcome: "AlreadySaved"` |
| A summary is stored and its version is not `expectedVersion` (or `expectedVersion` was omitted) | `409`, `reason: "SummaryConflict"`, `currentSummary` |
| The game has no checkpoint | `409`, `reason: "NoCheckpoints"` |
| The stored summary already matches the data (same fingerprint) | `200`, `outcome: "Unchanged"` - nothing written; the version and change note stay |
| Otherwise | `201` `outcome: "Created"` (version 1) or `200` `outcome: "Updated"` (version + 1, with a change note) |

The write claims the game's session row, re-derives the evidence and writes only if it
is unchanged (and, for an update, only `WHERE Version = @expected`). If the data
changed between the read and the write, nothing is written and the API starts again
from the new data, up to three times; then `409`, `reason: "EvidenceKeptChanging"`.
Every `409` is ProblemDetails with the extensions `reason` and `currentSummary`
(`null` when not applicable). The success body is `GameSummarySaveResponse`:
`outcome` and `summary`.

## Competition feeds (owner back office)

Owner-managed mappings of a competition to a feed provider configured on the server.
See `Docs/ADR-0012-competition-feed-mappings.md`. Only the read-only fixture preview
contacts a provider (BALLDONTLIE, `Docs/ADR-0013-balldontlie-fixture-preview.md`); the
mapping routes never do.

**Owner access.** Every route below requires `Authorization: OwnerKey <key>`, where the
SHA-256 of the key matches an entry in the API's `OwnerAccess:Owners` configuration. A
missing, unknown, or too-short key is `401` with `WWW-Authenticate: OwnerKey`. With no
owners configured, every request is `401`. No other endpoint requires this header, and
the existing coach endpoints stay open. An unhandled error on an owner route is a plain
`500` ProblemDetails in every environment. It never includes the request or its headers.

| Method | Route | Result |
|---|---|---|
| `GET` | `/api/owner/me` | `200` `{ name }`: the configured name of the key's owner |
| `GET` | `/api/owner/competition-feeds/providers` | `200` with the configured providers (`FeedProviderResponse`), by display name |
| `GET` | `/api/owner/competition-feeds` | `200` with every mapping (`CompetitionFeedMappingResponse`), by country, competition, newest season first |
| `GET` | `/api/owner/competition-feeds/{id}` | `200`, or `404` |
| `POST` | `/api/owner/competition-feeds` | `201` with the new mapping. Also: `200` if the same mapping already exists (a retry), `409 DuplicateMapping`, or `400` |
| `PUT` | `/api/owner/competition-feeds/{id}` | `200` (also when nothing changed). Also: `409 MappingConflict`, `409 DuplicateMapping`, `400`, or `404` |
| `PUT` | `/api/owner/competition-feeds/{id}/enabled` | `200` (also when already in that state). Also: `409 MappingConflict`, `409 ProviderNotConfigured`, `400`, or `404` |
| `GET` | `/api/owner/competition-feeds/{id}/fixtures?date=yyyy-MM-dd` | `200` `FeedFixtureListResponse`: the provider's fixtures that day. Fixture preview: see below |
| `GET` | `/api/owner/competition-feeds/{id}/fixtures/{fixtureId}` | `200` `FeedFixturePreviewResponse`: one fixture now. Fixture preview: see below |

`FeedProviderResponse`: `id`, `displayName`, `connectionStatus`.

- `connectionStatus`, derived from the configuration on every request (no request is sent
  to the provider to decide it):
  - `NoIntegration`: configured, but no integration is named for it.
  - `CredentialsMissing`: an integration is configured, but no API key.
  - `Ready`: integration and API key configured. A wrong key shows only when a preview is
    asked for (`502 ProviderRejectedKey`).
  - `NotConfigured`: no longer in the configuration.
- The provider's endpoint and credentials are never returned.

`CompetitionFeedMappingResponse` fields:

- `id`, `competitionName`, `country`, `season` (`null` when not relevant), `providerId`,
  `externalCompetitionId`.
- `enabled`: the owner's switch for this mapping.
- `provider`: a `FeedProviderResponse`, derived from the configuration on this request.
  For a provider no longer configured, its `displayName` is the id and its status is
  `NotConfigured`. `enabled` and `provider.connectionStatus` are independent: an enabled
  mapping whose provider is not connected imports nothing.
- `version`, `createdUtc`, `updatedUtc`.

**Create and edit** (`CompetitionFeedMappingRequest`): `competitionName`, `country`,
`season` (optional), `providerId`, `externalCompetitionId`, plus:

- `enabled`: create only, default `false`. An edit keeps the stored value.
- `expectedVersion`: required for an edit, ignored on create.

Field rules are in `Docs/06-validation.md`. A `providerId` that is not configured is a
`400` on `ProviderId`.

**Enable or disable** (`CompetitionFeedEnabledRequest`): `enabled` and `expectedVersion`,
both required. Disabling is always allowed. Enabling needs a configured provider.

Every `409` is ProblemDetails with a `reason`. Nothing was written.

| `reason` | Meaning | Mapping extension |
|---|---|---|
| `DuplicateMapping` | Another mapping already maps this provider, external competition id and season | `existingMapping` |
| `MappingConflict` | The mapping changed since `expectedVersion` | `currentMapping` |
| `ProviderNotConfigured` | Enabling a mapping whose provider is not configured | `currentMapping` |

### Fixture preview (read-only)

Reads a mapping's provider now. Nothing is stored or imported, and the mapping need not be
enabled. Today only BALLDONTLIE (`Integration: BallDontLie`) with the external
competition id `nba` is supported.

- `date` must be `yyyy-MM-dd` (else `400` on `Date`). The day is the provider's game date.
- `fixtureId` must follow the identifier rule in `Docs/06-validation.md` (else `400` on
  `FixtureId`). A BALLDONTLIE id is a number; any other value is `404 FixtureNotFound`
  without a request to the provider.

`FeedFixtureListResponse`: `date`, `retrievedUtc`, `fixtures` (by scheduled start).
`FeedFixturePreviewResponse`: `retrievedUtc`, `fixture`. `retrievedUtc` is when the API
read the provider's answer (Admin's "Last successful refresh").

`FeedFixtureResponse` fields. `null` means the provider gave nothing usable, never zero:

- `fixtureId`, `date`, `scheduledStartUtc`, `home` and `away` (`name`, `abbreviation`).
- `homeScore`, `awayScore`: `null` until the game has started.
- `period` (1-4, then 5+ for overtime; `null` before play) and `periodLabel` (`Q1`-`Q4`,
  `OT1`, `OT2`, ...).
- `clock`: the game clock (`m:ss`) only while in progress; `null` at halftime, between
  periods, before play and at final.
- `state`: `Scheduled`, `InProgress`, `Final`, `Postponed`, `Canceled`, `Delayed`,
  `Suspended`, `Abandoned`, or `Unknown`. `providerStatus`: the provider's own status text.
- `isSettled`: `true` for `Final`, `Postponed`, `Canceled`, `Abandoned`. Clients stop
  polling then.

Refusals are ProblemDetails with a `reason` and never include anything the provider sent:

| Status | `reason` | Meaning |
|---|---|---|
| `404` (no body) | - | No such mapping |
| `404` | `FixtureNotFound` | The provider has no such fixture |
| `409` | `ProviderNotConfigured`, `NoIntegration`, `CredentialsMissing` | The mapping's provider cannot be used now |
| `409` | `CompetitionNotSupported` | The integration does not serve this external competition id |
| `429` | `ProviderRateLimited` | The provider's rate limit was reached. `Retry-After` header and `retryAfterSeconds`; no request is sent to the provider until then |
| `502` | `ProviderRejectedKey` | The provider refused the configured key |
| `502` | `ProviderUnavailable` | The provider failed, timed out, or sent an unreadable answer |

## Error Handling

Invalid requests return:

- HTTP 400
- ValidationProblemDetails (RFC 7807)
- Field-level errors

Requests that clash with stored game data (M4B: a checkpoint already at that
moment, a locked format, or period-end capture turned off; staff review: a
correction or verification of a revision that is no longer current, or an
observation `operationId` reused for different content; a game summary refresh from an
older version; a competition feed mapping that duplicates another or was changed since
it was opened) return HTTP 409 with
ProblemDetails (`title`, `detail`).

Owner endpoints (`/api/owner/...`) answer HTTP 401 without a recognised owner key.

See `Docs/06-validation.md` for the validation rules themselves.
