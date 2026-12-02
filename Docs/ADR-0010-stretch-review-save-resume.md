# ADR-0010: Saving and resuming a guided stretch review

## Context

The guided stretch review (ADR-0009) builds a deterministic draft on the page and
keeps nothing. A coach who wants to hand a review to the next coach has to keep the
page open, or describe the pair from memory. This slice adds an explicit save and a
way back in, for a **local handoff prototype**: there is no staff sign-in yet
(ADR-0008), so nothing about a saved draft can say who wrote or approved it.

Three things make this harder than storing text:

- The draft describes data that can change after it was written: a checkpoint can
  be corrected or verified, a staff observation can be added, a team can be renamed,
  and (outside the app) a checkpoint can disappear.
- Two coaches can work on the same stretch at the same time.
- A save can be applied by the server while its response is lost.

## Decision

### One shared draft per game and pair, saved only on request

- A game has **at most one saved draft per pair of checkpoints**. The pair is
  normalized (`StretchPair`, Domain: the two ids in .NET `Guid` order), so selecting
  the same two checkpoints in either order opens the same draft. A unique index on
  `(GameSessionId, FirstCheckpointId, SecondCheckpointId)` enforces it.
- **Opening, answering, and previewing write nothing.** Only **Save draft** writes.
  The page shows one of three save states (`#stretch-save-state`): *Not saved*
  (nothing saved for the pair), *Unsaved changes* (answers or preview differ from the
  saved version, or nothing saved yet but the coach has started), *Saved draft*
  (version N, no unsaved changes).
- **Save requires a current preview.** The button sits in the preview and is enabled
  only while the preview was built from the current evidence and shows the current
  answers. A preview that is already the saved version cannot be saved again.
- Drafts have **no author and no approval status**, and the page says so. Any coach
  may replace one with an explicit save.

### The evidence is derived on the server and saved with the draft

- A saved draft stores the coach's **answers** (by stable choice id, validated in the
  Domain - `StretchAnswers.Problems()`) and the **evidence** they were reviewed
  against (`StretchEvidence`, Domain). The draft text itself is not stored: it is
  rebuilt deterministically from the two, so a saved draft reads the same every time.
- The evidence is always **derived by the API** from the stored game, the two
  checkpoints (through `GameReviewCalculator.Compare`) and the game's observations -
  never accepted from the client. It holds: team names, My team, the format numbers;
  each checkpoint's id, **revision**, **verification status**, moment and score; the
  comparison values the review shows (elapsed game time, score consistency, points,
  margins, margin change); and every staff observation with its id, self-declared
  author, text and time.
- Observations stay **"not linked to this stretch"** with "name not verified", in the
  saved draft exactly as in the preview (ADR-0009).
- Interval box-score counts are **not** part of the evidence: the stretch review does
  not show them. A box-score-only correction still changes the evidence, because it
  raises the checkpoint's revision.
- `StretchEvidence.Fingerprint()` is a SHA-256 over an explicit, length-prefixed
  canonical text of all of the above (not a serializer's output), so equal evidence
  always has the same fingerprint, and the client can name the evidence it reviewed
  without sending it back.

### Reopening shows what changed, and refreshing is explicit

- `GET .../stretch-reviews/pair` returns the saved draft (with its saved evidence)
  **and** the evidence the data gives now. The page shows the saved draft as saved,
  with its answers restored into the form. If the evidence now differs, it lists what
  changed (corrections with old and new revision and score, verification changes,
  new observations with their writer, team renames, elapsed/points/margin changes) and
  keeps the saved version readable.
- **Refreshing is the normal preview**: it reads the current evidence and builds a
  new preview with the coach's answers. It replaces nothing. Only a save afterwards
  replaces the saved version.
- If a checkpoint of the pair **no longer exists** (the app has no checkpoint delete;
  this covers rows removed outside the app), the saved draft stays readable from its
  saved evidence, and the page explains that the pair can no longer be compared, so
  the draft can no longer be previewed or saved for it. There is deliberately **no
  foreign key from drafts to checkpoints**; drafts cascade only with their game.
- Saved drafts are listed on Game review (**Saved stretch reviews**) with their pair,
  version, save time, and whether their evidence is *Up to date*, *Data changed since
  saved*, or *Checkpoint deleted*. **Open** selects the pair and opens the review, so
  the next coach does not need to know which checkpoints were used. An open review is
  part of the page URL (`&stretch=true`), so reload, Back, and a return from a
  correction reopen it (unsaved answers and preview are still page-only).

### A save names both the evidence and the version it replaces

`PUT .../stretch-reviews/pair?first=&second=` carries `operationId`,
`expectedVersion` (the saved version the coach opened, or none),
`reviewedEvidenceFingerprint` (of the previewed evidence), and `answers`. The
service checks, in order, writing nothing unless all pass:

1. **Retry of an applied save.** If the stored version was written by this
   `operationId`, it is returned (`200`) when the content is the same, or refused as
   `OperationIdReused` when not. This comes before the version check, so retrying an
   applied update (whose `expectedVersion` is now old) is recognized as itself.
2. **Version.** If the stored version is not `expectedVersion` (or a draft exists
   when none was expected), `409 DraftConflict` with `currentDraft`. A save never
   overwrites a version it did not see.
3. **Evidence.** If a checkpoint is missing, `409 CheckpointMissing` with
   `missingCheckpointIds`. If the evidence the data gives now has a different
   fingerprint from `reviewedEvidenceFingerprint`, `409 EvidenceChanged` with
   `currentEvidence`.
4. **Write, re-checking the evidence.** One transaction (READ COMMITTED, the same
   convention as checkpoint writes) first **claims the rows the evidence comes
   from**, each with a no-op conditional `UPDATE` whose exclusive lock is held until
   commit: the game's session row, then both checkpoint rows of the pair (fewer than
   two means `CheckpointMissing`). Holding them, it re-derives the evidence from the
   stored data with the same Domain function the service uses
   (`StretchEvidence.ForPair`) and writes only if the fingerprint is unchanged
   (otherwise `EvidenceChanged`). A first save then inserts version 1 (the unique pair
   index decides a race: the loser re-reads, and is either a retry of the same save or
   a `DraftConflict`). A later save is **one conditional
   `UPDATE ... WHERE Version = @expected`** that sets version + 1; zero rows means
   another save won, handled the same way. Nothing is written unless every step
   passes.

Every writer of the evidence takes one of those locks: checkpoint saves and
corrections claim the session row first (M4B), a game-detail update (team names)
updates it, an observation add claims it before inserting, and a verification or a
deletion locks its checkpoint row. So an evidence change and a draft save are always
ordered: **if the change commits first, the save sees it and writes nothing; if the
save holds the rows first, the change waits for it to commit**, and the reopened draft
then reports its evidence as changed (or its checkpoint as deleted). A save can never
commit against evidence that a change had already replaced. The lock order (session
row, then checkpoint rows) is the one a checkpoint correction uses, so the two cannot
deadlock.

The SQL Server negative controls showed each part is load-bearing (RCSI off and on):

- without the version predicate, the forced interleaving and the repeated races of
  two saves fail;
- without the evidence re-check, a correction, verification, new observation or team
  rename that commits after the service's check is saved over;
- without the checkpoint-row claim, a deletion (and, with RCSI on, a verification)
  commits while the save is between its check and its write;
- without the session-row claim first, an observation or a team rename commits in
  that window, and a correction deadlocks with the save (it holds the session row and
  waits for the checkpoint row, while the save's insert then needs the session row
  for its foreign-key check).

The observation writer's own claim is defence in depth: on SQL Server the insert's
foreign-key check already locks the session row (also under RCSI), so removing just
that claim fails no test. It keeps "every writer of the evidence claims or locks one
of these rows" true by construction rather than through that check.

On the page:

- **Stale preview** (`EvidenceChanged`): the preview is withdrawn, the answers are
  kept, and the page lists what changed; the coach previews again and saves.
- **Someone else saved first** (`DraftConflict`, or noticed earlier when a preview
  re-reads the pair): their version becomes the saved draft shown, the coach's
  answers and preview stay in the form, and saving is blocked until they choose
  **Keep my answers** (the next save names their version and replaces it) or **Load
  version N's answers** (discarding their own).
- **Lost response**: the page says it could not confirm the save and keeps the
  answers; **Save draft** again reuses the same `operationId` (only while the
  content, expected version and fingerprint are unchanged), so an applied save comes
  back as `200` and is never written twice, and a save that another coach has since
  replaced comes back as a conflict instead of overwriting it.

## Consequences

- New Domain types (`CoachHoopsAI.Domain.StretchReviews`: `StretchPair`,
  `StretchAnswers`/`StretchQuestions`, `StretchEvidence`, `StretchReviewDraft`),
  Application service and repository interface (`IStretchReviewService`,
  `IStretchReviewRepository`), EF repository, API controller
  (`StretchReviewsController`), and Admin client. Admin still computes no numbers: the
  preview and the saved draft are both built from API evidence, and the change list
  only compares values the API returned.
- **Migration** `20261202210211_AddStretchReviewDrafts`: one new table,
  `StretchReviewDrafts` (answers and evidence as JSON with enums by name, a 64-char
  fingerprint, `Version`, `LastOperationId`, UTC timestamps), the unique pair index,
  and a cascade FK to `GameSessions` only. No existing table changes.
- Only the latest operation id per draft is kept. A retry whose save was applied and
  then replaced by someone else is reported as a conflict, not as "already saved" -
  the safe answer, since the newer version is what is stored.
- A save commits only the evidence that is current when it commits (see step 4):
  there is no window between the evidence check and the write. A draft write
  serializes with every other write to its game for a few milliseconds; observation
  adds now run in a short transaction that claims the session row.
- Still out of scope: authenticated authors, approval or sign-off, AI-written text,
  practice planning, deleting drafts, and history of earlier versions (each save
  replaces the previous one).
