# ADR-0008: Staff Review (first slice, after M4C)

**Status: local prototype.** Staff Review runs in a local-development app with no
sign-in and no team roles. It shows which checkpoint data was checked and keeps
each coach's observations, but it does not establish who did either. Sign-in and
team roles are a separate implementation (see "Left open" below).

## Context

Game data is often entered by an assistant during or after the game. The head coach
wants to start reviewing it immediately, see which data still needs checking,
confirm or correct the shared record, and add their own observations. Coaches can
disagree about how a game unfolded, and both views should be kept.

M4C (ADR-0007) already gives a read-only Game review: a timeline and a comparison
of any two checkpoints. M4B (ADR-0006) already has corrections and a "Confirm
period end" action, which is a **capture** action: it saves a 0:00 checkpoint with
`Source = PeriodEnd`. It says how a checkpoint was recorded, not whether anyone
checked it.

The app has **no staff identity**: no sign-in, no users, no roles. The API has no
authentication scheme.

## Decision

### Staff verification is per checkpoint and per revision

Verification covers **checkpoint data only**: the moment (period and clock), both
scores, and the box-score counts recorded at that checkpoint. It says nothing
about game details (teams, My team, format, venue), observations, or analyses.

- Each checkpoint has a **`Revision`**: `1` when saved, `+1` for every correction
  that changes its entry. A correction that submits identical data (`Unchanged`)
  does not create a revision.
- **Verifying** records the revision that was checked and when
  (`VerifiedRevision`, `VerifiedUtc`). The status is **derived**, never stored:
  - `NotVerified` - never verified (every checkpoint that existed before this
    slice starts here, so existing games stay reviewable).
  - `Verified` - the current revision was verified.
  - `ChangedSinceVerified` - an earlier revision was verified, then the
    checkpoint was corrected.
- A correction therefore puts the data back into "needs checking" **without
  having to clear anything**. A previous verification cannot look current after a
  correction, because it names a revision that is no longer stored.
- The client sends the revision it displayed
  (`PUT .../checkpoints/{id}/verification` with `{ "revision": n }`). If the
  checkpoint was corrected since, nothing is verified (`409` with
  `currentCheckpoint`). The verification always names data the staff member
  actually saw.
- Staff verification is **separate from period-end confirmation**. The words
  differ in the UI ("Verify" and "Verified" vs "Confirm end of Q*n*"), a
  `PeriodEnd` checkpoint starts `NotVerified`, and verifying never changes
  `Source`.

### Concurrency

- **A correction names the revision the coach opened** (`PUT
  .../checkpoints/{id}` with `revision`, required). If the checkpoint has been
  corrected since, nothing is written: the API returns `409` ("The checkpoint was
  changed after you opened it.") with `currentCheckpoint`. A stale correction is
  never replayed silently over someone else's correction. The only exception also
  writes nothing: when the current data already equals the submitted entry (e.g.
  a retry of a correction that committed), the result is `200` Unchanged.
- The same holds in a race. The repository checks the stored revision after
  claiming the session row, and `Revision` is an EF concurrency token. A write
  that loses (`RevisionChanged`) is re-read and reported as the same `409`, not
  re-applied. Verified on SQL Server with RCSI off and on: of two concurrent
  corrections from revision 1, exactly one is saved as revision 2 and the other
  gets the conflict with the winner's data (20 races per mode).
- Admin keeps the coach's unsaved input when this happens and prepares a
  **three-way merge** (`CheckpointMerge`) of the version they opened, the version
  recorded now, and their draft. Per field:
  - the coach did not change it: the recorded value is kept;
  - only the coach changed it: their edit is carried forward;
  - both changed it to the same value: that value is kept;
  - both changed it to different values: a conflict. The coach must choose "Keep
    recorded" or "Keep yours" before the draft can be used.

  The moment (period and clock) is one field, so a merge never combines one
  coach's period with the other's clock. The panel ("This checkpoint was changed
  after you opened it") shows each changed field with all three versions and the
  merged result, and the form is read-only meanwhile. **Review the merged draft**
  loads the complete result into the form on the recorded revision, with a note
  saying which fields came from whom; nothing is saved until the coach clicks
  **Save correction**, which runs the normal form and API validation on the whole
  checkpoint (e.g. box-score points against the score). If the checkpoint changed
  again before that save, a fresh conflict merges against the coach's merged
  draft. **Discard my edit and load the current data** remains. Pressing Enter
  does nothing while the merge is pending.
- A verification is one conditional `UPDATE ... WHERE Revision = @checked`. On SQL
  Server it waits for an in-flight correction of that row and then re-evaluates.
  It does not claim the session row, because verifying changes no recorded data.
- Verified on SQL Server with `READ_COMMITTED_SNAPSHOT` off and on:
  - a correction in flight makes a concurrent verification of the old revision
    wait, then verify nothing;
  - a verification that commits between a correction's read and its write
    leaves the checkpoint `ChangedSinceVerified`;
  - 20 unforced races per mode never leave the checkpoint `Verified`.
- A negative control was run: removing the revision predicate from the
  verification `UPDATE` makes the RCSI-on interleaving test fail. With RCSI on,
  the service's own pre-check reads the old committed revision, so only the
  database predicate protects it.

### Observations are append-only and self-attributed

- A game has **observations**: free text with an author name and a timestamp. They
  are only ever added (no edit, no delete), so one coach cannot overwrite or
  remove another's view. Differing observations sit side by side, oldest first.
- The author name is **typed by the writer and is not a verified identity**. The
  API returns `authorVerified: false`, and Admin shows "name not verified". It must
  never be presented as proof of authorship.
- **Adding is safe to retry.** No idempotency convention existed in the codebase,
  so each submission carries a client-generated `operationId` (a GUID), unique per
  game in the database (`IX_GameObservations_GameSessionId_OperationId`). The
  contract:
  - first `POST` of an `operationId`: `201` with the new observation;
  - the same `operationId` again with the same author and text (after trimming):
    `200` with the **original** observation - nothing new is stored;
  - the same `operationId` with different content: `409` with
    `existingObservation`, nothing stored (a client bug, not a retry);
  - a new `operationId`: a new observation, even when the text is identical to an
    earlier one.
  Two concurrent attempts of one submission are decided by the unique index: the
  loser reads the winner and returns it (`200`). Verified on SQL Server with RCSI
  off and on.
- Admin generates one `operationId` per submission. If a request gets no usable
  response, it keeps that id and tells the coach the observation "may or may not
  have been stored" and that clicking **Add observation** again is safe. A retry
  with the same name and text reuses the id. If the coach changes either, the
  warning says the next click is a new observation. After a definite answer
  (success, `400`, `409`) the next click starts a new submission.
- Verification records **no person at all**. A typed "verified by" name would look
  like an accountable sign-off it is not. The status says which data was checked
  and when, not by whom.

### Where it shows

- Game review shows a summary ("2 of 3 checkpoints still to check"), a status per
  timeline row with **Verify** and **Correct**, and, on a comparison, a note naming
  any endpoint whose data is not verified. Viewing and comparing never wait for
  verification.
- **Correct** opens the existing M4B correction form on the Checkpoints page
  (`?edit=<id>&returnUrl=<review url>`). After saving, it links back to the same
  review with the same selection. Only this game's review page is accepted as a
  return target.

## Consequences

- Migration `AddStaffReview`: `GameCheckpoints.Revision` (`int`, default `1` -
  hand-edited from the generated `0`), `VerifiedRevision` and `VerifiedUtc`
  (nullable), and a new `GameObservations` table. Existing games need no backfill.
- `GameCheckpointResponse` gains `revision` and `verification`, and
  `GameReviewResponse` gains `verification` (a summary). These are additive. New
  endpoints: `PUT .../checkpoints/{id}/verification`, and `GET`/`POST`
  `.../observations`.
- `IGameCheckpointRepository.UpdateAsync` now requires the correction to name the
  next revision (`RevisionChanged` otherwise).
- **Contract change:** `PUT .../checkpoints/{id}` now requires `revision` (`400`
  without it). Before this slice, corrections were last-write-wins (ADR-0006).
  Admin is the only client, and it sends the revision it displayed.
- Game details (teams, My team, format) are not part of verification. Only
  checkpoint data is. The format is already locked once checkpoints exist.
- There is no bulk "verify all", on purpose: each verification should mean a
  checkpoint was looked at.
- `POST .../observations` requires `operationId`. The `GameObservations` table
  has an `OperationId` column with a unique index per game. The migration was
  folded into `AddStaffReview` before release.
- The merge is client-side (Admin) and per field. The API contract is unchanged:
  any client sends the revision it based its draft on and gets a `409` with
  `currentCheckpoint` when it is stale. A merged draft can be valid field by field
  and still inconsistent as a whole (e.g. one coach's score with the other's
  box-score points); the normal validation on save catches that, and the draft
  stays in the form for the coach to fix.

### Left open: authenticated staff identity

Attribution of verifications and observations needs a decision on staff identity:
how staff sign in, and whether staff roles exist. For example, whether only a
head coach may verify. Sign-in and team roles are a separate implementation, not
part of Staff Review. Until then:

- verifications record no person;
- observation author names are self-declared;
- observations cannot be edited, even by their writer.

Once identity exists, a verification can record its verifier, and an observation
its authenticated author. Edits could then be allowed to the author only.

### Later work (not in this slice)

AI summaries, guided questionnaires, approval of coaching priorities, practice
planning, and pre-game follow-up. (A first guided review of one stretch, with
predefined questions and a deterministic draft, followed in ADR-0009; saving and
resuming that draft in ADR-0010.)
