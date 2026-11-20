# ADR-0005: Game Sessions (M4A)

## Context

Every analysis so far has been a stand-alone, immutable record with no notion
of "the game" it belongs to. Milestone 4 introduces game sessions so that
checkpoints (M4B) and a game review (M4C) can hang off one stable game. A
coach needs to create that game quickly at tip-off - often with only the two
teams known - and complete or correct the details later.

## Decision

- A **game session** (`CoachHoopsAI.Domain.GameSessions.GameSession`) gets a
  new `Guid` on creation, before any analysis or checkpoint exists. Updates
  replace its details (`GameSessionDetails`) but never its `Id` or
  `CreatedUtc`. Two games with the same teams and date are two sessions with
  different Ids - there is no natural-key uniqueness.
- The game has a **designated Home and Away team**, both required, stored as
  names (text) on the game. There is no team entity yet.
- **My team is stored as an explicit side** (`TeamSide.Home`/`Away`), not as a
  team name and not as a display position. Renaming either team, or listing
  them in a different order, cannot change which side is the coach's.
  `MyTeamName`/`OpponentTeamName` are derived from the side on every read.
- **Neutral site is a three-state value** (`Unknown`/`Yes`/`No`). `Unknown`
  means "not recorded" and is never collapsed into `No`; omitting it on the
  API means `Unknown`. A neutral-site game still has designated Home and Away
  teams.
- **Enums are persisted by name** (`"Home"`, `"Away"`, `"Unknown"`, `"Yes"`,
  `"No"`), not by ordinal - unlike `ProblemTag` in analysis history - so adding
  an enum member can never change the meaning of a stored row.
- The game reuses **`GameFormat`** (and the API's `GameFormatDtoValidator`)
  unchanged. It is required, and remains independent of competition `Level`;
  a game session has no `Level` at all.
- `GameDate` is a calendar date (`DateOnly`, SQL `date`), not a timestamp. The
  Admin form prefills it with the coach's *browser-local* today, since the
  Blazor Server process may run in a different time zone. Past and future
  dates are both allowed.
- Officials are a list of names stored as a JSON array in one text column on
  the game (EF Core primitive collection) - no official entity.
- Game sessions are **mutable** rows in a new `GameSessions` table. Analysis
  records (`Analyses`) remain append-only and are not linked to sessions yet.

## Consequences

- The existing analysis endpoints, `AnalysisRecord`, and history behavior are
  unchanged.
- Updates are last-write-wins full replacements; there is no optimistic
  concurrency token yet.
- M4B must decide how game-format edits behave once checkpoints exist (a
  checkpoint's elapsed time depends on the format in force when it was
  captured). Today any format edit is accepted. *(Decided in
  `Docs/ADR-0006-game-checkpoints.md`: once a game has a checkpoint, its format's
  time structure is locked.)*
