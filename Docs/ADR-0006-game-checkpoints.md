# ADR-0006: Game Checkpoints (M4B)

## Context

A game session (ADR-0005) records what a game is, but nothing about how it went.
M4C needs a coach-facing timeline and comparisons between intervals of a game
("Q3 6:00 to Q3 4:00"). M4B makes that possible by capturing **checkpoints**: the
cumulative state of a game at a moment. A coach captures them live, often in a
hurry, and fills gaps or fixes mistakes after the game.

ADR-0005 left one decision open: a checkpoint's period and clock only mean
something under the format they were validated against, so what happens when the
format is edited once checkpoints exist?

## Decision

### What a checkpoint is

- A checkpoint belongs to one game session and has a stable `Id`. It records a
  **moment** - a sequential period (`1..RegulationPeriods`, then OT1, OT2, ...,
  exactly as `GameTiming` defines it) and whole seconds left on the clock - and
  the **cumulative score of the designated Home and Away sides**. That is enough
  on its own.
- Optional **cumulative box-score counts** can be added for either side. They
  reuse the `TeamStats` model (the same 14 counts), but each count is nullable:
  an omitted count is *unknown*, never zero. Validation reuses the
  `TeamStatsDtoValidator` rules, applied when the counts involved are known.
- **The score is authoritative.** A box-score `Points` count, and the points
  implied by the made shots (`2 x FGM + 3PM + FTM`, once all three are known),
  must agree with it.
- Scores and stats are stored against **Home and Away, never "my team"/
  "opponent"**. MyTeam only changes the coach's perspective (e.g. "Down 10"), so
  changing it later never rewrites a checkpoint.
- A checkpoint also records its **capture source** (`Manual` or `PeriodEnd`) and
  `CreatedUtc`. A correction keeps both, and sets `CorrectedUtc`.

### Moments and order

- **One checkpoint per game, period, and clock**, enforced by a unique index on
  `(GameSessionId, Period, ClockRemainingSeconds)` so that concurrent saves can
  never both commit.
- Checkpoints are listed in **game order**: period, then clock remaining
  descending. End of Q2 (period 2, 0:00) and start of Q3 (period 3, 10:00) share
  an elapsed game time but are different moments, kept and ordered distinctly.
- The period and clock are validated **against the session's stored
  `GameFormat`**: a regulation clock is capped by the period length, an overtime
  clock by the overtime length, and overtime is open-ended.

### Saving, retrying, correcting

- Saving equal data again at an occupied moment is **safe**: the API answers
  `200` with the existing checkpoint, and nothing new is stored. A retry after a
  lost response therefore never duplicates or fails.
- Saving **different** data at an occupied moment is a `409` that carries the
  existing checkpoint, so the coach is directed to edit it. A save never silently
  overwrites.
- Corrections are **explicit** (`PUT` on the checkpoint), may move a checkpoint
  to a free moment, and are the only way to change saved data.
- Checkpoints can be entered **in any order** (e.g. filling gaps after the game).
  Cumulative scores are **not** required to rise between consecutive checkpoints,
  since enforcing that would block correcting one wrong entry. The M4C timeline is
  the place to surface such inconsistencies.

### Period-end capture

- "Confirm period end" saves a `PeriodEnd` checkpoint at 0:00 for the selected
  period, with the score the coach enters, as **one action**. Overtime uses the
  same flow.
- It is **on by default**, with an explicit **per-game opt-out**
  (`PeriodEndCaptureEnabled`), e.g. for EasyBasket. A session has no competition
  `Level`, so the coach decides; nothing is inferred. With it off, the API
  rejects `PeriodEnd` saves (`409`), and manual capture (including at 0:00) stays
  available.
- A period-end checkpoint stays at 0:00 when corrected, though its period can be
  corrected.

### The format lock

- Once the first checkpoint is saved, the format's **time structure** -
  `RegulationPeriods`, `RegulationPeriodMinutes`, `OvertimePeriodMinutes` - can no
  longer change (`409`). The descriptive format `Name` and every other game detail
  stay editable.
- The lock is a **stored flag** (`GameSessions.FormatLocked`), set by the first
  checkpoint save in the same transaction and never cleared (checkpoints cannot
  be deleted in M4B).
- **Race safety**, without application-level locks:
  - Every checkpoint write runs in one transaction that first issues
    `UPDATE GameSessions SET FormatLocked = 1 WHERE Id = @id AND <format = the
    format the checkpoint was validated against>`. If that matches no row, the
    format changed after validation: nothing is written, and the service
    re-validates against the current format. **A checkpoint can never commit
    under a format other than the one it was validated against.** The statement
    also holds the session row's lock until commit.
  - A game update writes only if `FormatLocked` is still the value its rule check
    saw (`FormatLocked` is an EF Core concurrency token). If a first checkpoint
    committed in between, the update matches no row and is re-checked against
    the locked game: a format change is rejected, while a metadata-only edit is
    retried and saved.
  - Both sides meet on the same row, so either order is safe. This was verified
    against SQL Server, both with `READ_COMMITTED_SNAPSHOT` off (SQL Server's
    default) and on (the development database), by forcing each interleaving
    (see `Docs/09-testing.md`).

## Consequences

- New `GameCheckpoints` table and two `GameSessions` columns (migration
  `AddGameCheckpoints`). Existing games get period-end capture enabled and an
  unlocked format.
- `PUT /api/game-sessions/{id}` can now return `409` (format locked).
  `GameSessionRequest.PeriodEndCaptureEnabled` is optional and defaults to
  enabled, so an M4A client that never sends it keeps the default.
- Clock resolution is whole seconds (as in `GameTimingDto`). Tenths of a second
  in the last minute are not captured.
- Checkpoint corrections are last-write-wins, like game details. There is no
  delete, so a mistaken checkpoint can be corrected but not removed. *(Superseded
  for corrections by ADR-0008: a correction now names the revision it was made
  from, and a stale one is a `409` with the current checkpoint.)*
- **The format lock is permanent - an accepted limitation of this slice.** A
  coach who saves checkpoints under the wrong format cannot fix that game's
  format. They have to **create a replacement game** with the correct format and
  re-enter its details and checkpoints. Unlocking (e.g. after deleting every
  checkpoint) is left to a later slice.
- M4C reads checkpoints that may be inconsistent: scores are not required to
  rise. Where a cumulative score decreases across an interval, M4C must ask the
  coach to review those entries before presenting points scored for that
  interval.
- Checkpoints are not linked to analyses, live feeds, or findings. M4C reads them
  for the timeline and interval comparison.
