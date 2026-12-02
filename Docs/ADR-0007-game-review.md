# ADR-0007: Game Review (M4C)

## Context

M4B captures checkpoints: the cumulative Home/Away score, and optionally box-score
counts, at moments of a game. A coach now needs to read them back: the game's score
over time, and what happened between two chosen moments ("from Q3 6:00 to Q3 4:00
we went from down 10 to tied"). Checkpoints are sparse, can be entered out of order,
may carry only some counts, and can be wrong; M4B deliberately does not require
scores to rise.

## Decision

### Where the numbers come from

- All review calculations live in the Domain (`CoachHoopsAI.Domain.GameReview`,
  `GameReviewCalculator`) as pure functions of the game's details (stored
  `GameFormat` and `MyTeam` side) and its checkpoints. They are exposed by a
  read-only API (`GET /api/game-sessions/{id}/review` and `.../review/comparison`).
  Admin, which only talks to the API, formats results and never recomputes them,
  so any future frontend gets the same numbers.
- Elapsed game time reuses `GameTiming.ElapsedGameTime` under the game's stored
  format, which is locked once checkpoints exist (ADR-0006). Overtime, and formats
  other than four quarters, follow from it.
- Nothing is stored and nothing is generated: no new tables, no analysis, no
  findings. The review is a read of existing data.

### Timeline

- The timeline lists the saved checkpoints in game order (period, then clock
  descending), with elapsed game time, the game time since the previous checkpoint,
  both scores, and My team's margin (My team's score minus the opponent's).
- Checkpoints are the observations. The gaps between them are **unobserved play**;
  the review shows how much game time each gap covers but never interpolates.
- End of a period and start of the next keep their own rows even though they share
  an elapsed game time.
- A row whose score is lower than at the previous checkpoint is flagged.

### Game completion is not established

- The review never calls a score final and never says a game is over, won, or
  lost. What is stored cannot establish completion:
  - `GameFormat` holds the number and length of regulation periods and the length
    of an overtime period. `OvertimePeriodMinutes` must be above zero in every
    format, so it says how long an overtime would run, not whether one is played
    or whether a game may end tied.
  - `GameSession` has no status, result, or completion flag.
  - A checkpoint is a recorded moment. A 0:00 checkpoint establishes the end of
    **its period** ("End of Q4", "End of OT1"), not the end of the game: a lead
    there does not prove no further play was recorded later or will be, and a tie
    there does not prove that overtime follows.
- So the latest checkpoint is shown as the **latest recorded score** with its
  moment, and the timeline ends with "Nothing recorded after <moment>".
- A `gameEnded` flag and `GameReviewCalculator.EndsGame` (lead at 0:00 of the last
  regulation or an overtime period) were tried with the coach-facing layout and
  removed before release, because they encoded basketball conventions the stored
  rules do not state. A reliable "final" needs stored state - for example an
  explicit coach-confirmed game result or a competition tie/overtime rule - which
  is later work, not an inference from checkpoints.

### Comparing two checkpoints

- The coach picks any two distinct checkpoints; they are compared in game order
  whichever is picked first.
- The comparison shows elapsed game time, points scored by each side, and the
  change in My team's margin (`to margin - from margin`).
- **Decreasing scores.** If either side's cumulative score is lower at the later
  checkpoint, the review shows both recorded scores and asks the coach to review
  the entries. Interval points and the margin change are withheld until the data is
  corrected - a negative "points scored" is never presented as real.
- **Interval box-score counts.** A count is calculated only when both endpoints
  recorded it for the **same side**. Missing stays unknown (never zero, never
  borrowed from the other side), and a decreasing cumulative count is flagged as
  inconsistent rather than computed. A count problem does not withhold the
  scoring summary.
- **Shooting percentages** (FG%, 3P%, FT%) come only from valid interval makes and
  attempts: both counts known and non-decreasing, attempts above zero, and no more
  makes than attempts. A zero-attempt interval has no percentage ("no attempts",
  not 0%). Values are full-precision ratios; display owns rounding.

## Consequences

- With zero or one checkpoint the review shows what it has and explains that a
  comparison needs two, linking to the checkpoint page.
- The two selected checkpoints live in the Admin URL (`?a=&b=`), so a reload, or a
  return from correcting a checkpoint, shows the comparison with the saved data.
- A completed game and a game whose later checkpoints were never entered look the
  same in the review until completion is stored explicitly.
- The review flags inconsistencies but cannot say which entry is wrong. Fixing one
  is the existing M4B correction workflow.
- Analysis integration, live feeds, and findings about an interval remain later
  work (M5).
