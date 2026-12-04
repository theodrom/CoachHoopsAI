# ADR-0011: The first post-game summary

## Context

After a game, a coach opens Game review and wants one readable account of the
recorded game: how the score developed between checkpoints and the relevant stats,
without having to compare checkpoints two at a time (ADR-0007). The record is often
partial. Checkpoints may stop deep into Q4, gaps between them are unobserved, box-score
counts may be missing, and nothing stored establishes that the game ended (ADR-0007:
no status, no result, and a 0:00 checkpoint is the end of its period only). The
summary must say what the record supports and nothing more. It must also stay honest
when the record changes after it was written: checkpoints can be corrected, added, or
verified (ADR-0008).

## Decision

### Written on the server, with fixed rules, from the existing review calculations

- `GameSummaryEvidence.For(details, checkpoints)` (Domain, `GameSummaries`) derives
  everything from `GameReviewCalculator.Timeline` and `GameReviewCalculator.Compare`.
  It holds no new numbers: elapsed game time, margins, interval points (withheld when
  a recorded score goes down) and the clock labels Game review already uses.
- `GameSummaryWriter.Write(evidence)` (Domain) turns it into keyed sections of text.
  The same evidence always gives the same text (`Generator = "rules-1"`). The text
  never names a cause, a "run", a winner, or a final score. The latest checkpoint is
  "the latest recorded score", and the text says so even at the end of regulation.
  A tie at End of Q4 implies nothing about overtime.
- The text is stored with the summary exactly as written, so a reopened summary
  reads as it was saved. This also prepares for a later phrased version, whose text
  would have to be stored.

### What the summary says

| Section (key) | Content |
|---|---|
| `coverage` | Latest recorded score and time (moment + game time of regulation), My team's margin there, "not a final score", the checkpoint count, the longest stretch with no checkpoint |
| `margin-changes` | Up to two margin changes in game order (below); left out with fewer than 3 checkpoints |
| `development` | Every interval between consecutive checkpoints: points per side and margin change, or "withheld" when a score goes down |
| `periods` | Points by period where the period's start and its end (or its latest checkpoint) are recorded; a partial period is labelled "Q4 through 1:12 remaining" |
| `extremes` | Largest lead/deficit **at a checkpoint** (2+ checkpoints) |
| `box-score` | The latest checkpoint's counts, with "not recorded" for every missing count (never zero, never taken from an earlier checkpoint); FG/3P/FT shown as makes/attempts with a percentage only when the two are valid together |
| `scope` | The record cannot show what caused a change |

**Margin changes are chosen the same way every time.** The intervals are walked in
game order and grouped into runs in which My team's margin moves one way. An interval
with no change neither ends nor extends a run; an interval with a decreased score ends
it. A run starts at the latest checkpoint at its starting margin and ends at the first
checkpoint that reaches its final margin. The two runs with the largest absolute
change (on a tie, the earlier) are listed in game order. No threshold is applied:
this ranks recorded changes, it does not judge them (M3 owns judgments).

A summary can be created from **one** checkpoint (the latest score is still a fact).
Period 1 starts from the start of the game (cumulative scores start at 0-0), so a
lone End of Q1 gives the Q1 points.

### One saved summary per game, versioned, refreshed explicitly

- `GameSummaries` table, unique on `GameSessionId`. Version 1 is created on request
  (**Create summary**); **Refresh summary** writes version + 1 from the current data.
  No author, no approval status, no history of earlier versions.
- A save sends a client-generated `operationId` and the `expectedVersion` the coach
  saw. The API checks, in order: a retry of the stored version's operation
  (`AlreadySaved`); the version (`SummaryConflict` with the stored summary); at least
  one checkpoint (`NoCheckpoints`); and, if the data gives the stored fingerprint,
  `Unchanged` (nothing written: **the version and its change note stay as they are**).
  Otherwise it writes `Created` or `Updated`.
- The evidence fingerprint (SHA-256 of a canonical text) covers the team names, My
  team, the format, every checkpoint's id, **revision**, moment and score, and the
  latest checkpoint's box score. **Any checkpoint correction raises a revision, so it
  makes the summary stale**, even a box-score count the summary does not show.
- **A stale summary stays readable** until a refresh. The API lists what changed
  since it was saved (`GameSummaryChanges.Between`: corrected with revision and score,
  added, no longer recorded, team details). A refresh stores the same list as the new
  version's **change note**, with `TextChanged = false` when the text reads the same.
  The note stays until the next successful refresh.

### Verification is outside the text and the fingerprint

- Staff verification changes no data and no revision (`VerifyAsync` writes only
  `VerifiedRevision`/`VerifiedUtc`). It is **not** part of the evidence, the text, or
  the fingerprint, so verifying never makes a summary stale.
- The summary keeps a **snapshot** of each checkpoint's verification, for reference
  only. It is **captured while the summary is prepared**, from the service's read of the
  checkpoints, before the write transaction, not at commit. The in-transaction re-check
  guarantees the snapshot's **revisions** are still current when the summary commits. It
  does not check verification, which is not evidence, so a verification that commits
  between the preparation and the commit is not in the snapshot. The API field keeps its
  name, `verificationAtSave`.
- What coaches see as the verification is **current and revision-matched**: it is read
  from the data on every request and checked **against the revision the summary used**
  (`GameSummaryVerification.Current`). It is `Verified` only if the checkpoint still has
  that revision **and** exactly that revision was verified. A checkpoint corrected since
  is `ChangedSinceSummary`, so verifying a newer revision can never make the older saved
  text look verified. The snapshot is never used for this.

### The save keeps the summary and its evidence consistent

The service reads the game and its checkpoints and derives the evidence and the text
without locks. The repository write then runs in one transaction (READ COMMITTED) that:

1. claims the game's **session row** with a no-op conditional `UPDATE` (exclusive lock
   until commit);
2. re-reads the game and its checkpoints and re-derives the evidence;
3. writes only if the fingerprint is unchanged - insert (unique index) or
   `UPDATE ... WHERE Version = @expected`.

Every supported writer of the evidence takes the session row before it commits:
checkpoint saves and corrections claim it (ADR-0006), and a game-detail update updates
it. So a change either commits before the claim, and the write sees it
(`EvidenceChanged`, nothing written; the service then starts again from the new data,
at most `MaxSaveAttempts = 3` times, then `EvidenceKeptChanging`), or it waits for the
summary to commit, and the reopened summary is stale. **Checkpoint rows are not
claimed**: the only supported write that does not take the session row is
verification, which is not evidence. The app has no checkpoint or game delete; a row
removed outside the app after the write read it shows up as "no longer recorded" on
the next read.

The SQL Server negative controls (removing one safeguard at a time) failed the tests:
without the session claim, changes committed mid-save and two saves overwrote each
other; without the re-check, a change committed before the write was saved over;
without the version predicate, two refreshes from one version both wrote (RCSI on;
with RCSI off the second save's unlocked session read already waits and then sees the
new version).

**Waits and deadlocks.** The same session-row-first order as every other writer rules
out a cycle among the app's supported writers (none holds a checkpoint lock while
waiting for a session row), but the order alone is not the argument. The tests also
show:

- **Verification** locks only its checkpoint row. Its service reads the session row
  first, so with `READ_COMMITTED_SNAPSHOT` **off** it waits for an in-flight summary
  save and then succeeds (never refused, never makes the summary stale); with it on, it
  is not delayed.
- With `READ_COMMITTED_SNAPSHOT` **off**, a summary save can wait for **another
  game's** open correction. A temporary SQL Server diagnostic (2026-12-04) confirmed
  the details:
  - **The statement that waits** is the checkpoint list read,
    `GameCheckpointRepository.ListAsync`
    (`SELECT ... FROM [GameCheckpoints] WHERE [GameSessionId] = @id ORDER BY ...`).
    This query also serves Game review and the Checkpoints page.
  - **The reason** is the plan. On a near-empty table the optimizer **scans the
    clustered primary key** (`PK_GameCheckpoints`, then a Sort) instead of seeking
    `IX_GameCheckpoints_GameSessionId_Period_ClockRemainingSeconds`. The scan asks
    for a shared lock on every row, including the other game's row that the
    correction holds exclusively (`LCK_M_S` on that row's key).
  - **Observed plans by table size.** With 2 games (6 rows) the plan is the scan,
    and the read waits. With 50 games (151 rows, 8 pages) and with 300 games (901
    rows), the plan is an Index Seek with a Clustered Index Seek lookup. The save
    then completed while the other game's correction was still open. The same query
    with the index forced did not wait even with 2 games.
  - **Which read waits depends on timing.** If the other correction is open before
    the save starts, the service's read waits. That read runs before the write
    transaction and holds no locks. If the correction opens after the save has
    claimed its session row, the **re-read inside the write transaction** waits
    while holding this game's session row. This game's checkpoint writers then queue
    behind the save (observed: a new checkpoint on the saved game waited on the save,
    which waited on the other game's correction) until that correction commits.
    There is no cycle, because the other game's correction never waits for this
    game's rows.
  - **No fix was made.** The wait is pre-existing behavior of a shared query. It
    appears only with RCSI off on a near-empty table, and it lasts only as long as
    another game's correction transaction. Removing it would mean a covering index or
    a forced plan for an effect seen only at test scale.
  - With RCSI on, there is no wait.
- A concurrent stress test (refreshes, corrections, new checkpoints, verifications and
  renames on two games) completed with no failures under both settings. No deadlock
  retry was added: there is no existing pattern for one, and no deadlock was seen.
  A future writer that locks checkpoint rows before the session row, or a delete run
  outside the app, could still deadlock with a save.

### Where the coach sees it

- **Game review** gets a compact card in its summary section. It leads with the latest
  recorded score and time, then the margin changes, then "Data check now" (from the
  current verification), then **View full summary**. A stale summary shows its saved
  headline, the changes, and **Refresh summary**.
- **`/admin/games/{id}/summary`** shows the full text, the stale list, the change
  note, the current verification per checkpoint against the revision the summary used,
  and the snapshot captured when the summary was prepared (collapsed, labelled
  "Verification when this summary was prepared").

## Consequences

- The summary can be trusted as a description of the record: every number traces to a
  checkpoint and an existing calculation, and staleness is exact (revision-based).
- A correction that does not change the text still asks for a refresh. The refresh
  says so ("The summary text did not change.").
- Moment labels are the existing ones ("End of Q2"), not colloquial ones ("halftime").
- Observations and guided stretch review answers are not part of this summary. They
  are expected to enter later as separate, attributed context, never merged into the
  facts. OpenAI phrasing is a later slice: it would phrase these facts only, with the
  rule-based text as the fallback.
- Not in this slice: approval, practice planning, CMS integration, live feeds,
  billing, findings/ProblemTags (sessions have no `Level`, and checkpoint counts can be
  partial), and the M2 metrics (eFG%, possessions, pace).
