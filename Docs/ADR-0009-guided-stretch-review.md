# ADR-0009: Guided stretch review (first guided post-game review)

> **Partly superseded (2026-12-02) by ADR-0010.** The questions, the deterministic
> draft and its wording rules below still hold. What changed: a coach can now save the
> draft explicitly (one shared draft per game and pair) and resume it later, so the
> "no writes" / "unsaved" / "not kept anywhere" statements below describe this slice
> as first shipped. Opening, answering and previewing still write nothing.

## Context

Game review (ADR-0007) lets a coach compare two checkpoints, and Staff review
(ADR-0008) adds per-revision verification and append-only staff observations. A
coach looking at a comparison still has to work out on their own what to say about
that stretch. The first guided post-game review should help with that without
inventing facts: a comparison shows the change between two selected checkpoints
(score, and box-score counts where both recorded them), not what caused it; there is
no game status; and observations are not linked to any stretch.

## Decision

- **Start from a comparison.** The comparison panel on the Admin Game review page
  offers **Review this stretch**. The review opens under the timeline and comparison
  for exactly that pair of checkpoints. Games with fewer than two checkpoints say
  what is needed (a second checkpoint at the start or end of the stretch) and keep
  the observation form available.
- **The stretch as recorded.** Both moments ("End of Q4" for a 0:00 checkpoint,
  otherwise "Q3 4:00"), both scores, My team's margin at each, the elapsed game time,
  the margin change, and each checkpoint's verification status - all from the
  existing comparison response (`GET .../review/comparison`). Nothing is recalculated
  in Admin. It says what the comparison is: "This comparison shows the change between
  the two selected checkpoints. On its own it cannot establish what caused that
  change." It does not claim that only two scores are recorded or that nothing was
  observed in between - other checkpoints and box-score counts may exist there. No
  cause, no judgment, no claim that the game ended (see ADR-0007, "Game completion
  is not established").
- **Predefined questions.** One question, "What stood out in this stretch?", with a
  short set of checkboxes that ask what the coach saw, so they work however sparse
  the data is:
  - We were slow getting back - optional follow-up "When did you notice it?": After
    our turnovers / After our shots / In both situations / Not sure. It can be left
    blank.
  - We had trouble getting good shots
  - We turned the ball over
  - They got second chances
  - Our defense held up
  - Our offense found good shots
  - Other (optional free text)
  - I'm not sure (alone or alongside any choice)
  - **Skip this question** (also when nothing is ticked)
- **Deterministic draft, on the page, unsaved.** **Generate draft** builds a draft
  (`StretchDraftBuilder`, Admin) from the comparison, the answers, and the game's
  staff observations. The same inputs always produce the same text. Sections:
  what the record shows; the coach's answers (follow-up "not answered" when blank,
  "tentative" when also marked not sure, "skipped" when skipped); staff observations,
  headed and labelled **"not linked to this stretch"**, each as written with its
  writer and "name not verified" - observations are recorded for the game with no
  link to any interval, so the draft neither says what they were about nor implies
  they apply to the selected stretch, and different views stay side by side,
  unmerged; and **Still open** (unverified endpoints, inconsistent scores, an
  unanswered follow-up, "not sure", that the observations are not linked to this
  stretch, and that the comparison alone cannot establish what caused the change). The draft is badged "Draft · not saved". Revising answers marks it
  out of date until it is regenerated.
- **No writes.** The guided review calls only read endpoints. It does not change
  checkpoints, verifications, or observations; saving an observation stays on the
  existing staff observation form. Leaving the page discards the answers and draft,
  and the page says so.
- **A draft never outlives its data.** A draft is tied to a `StretchKey`: both
  checkpoint ids, revisions, and verification statuses. Before building, the page
  re-reads the review, the comparison, and the observations. If the key changed
  since the coach last looked (a correction or verification, here or by someone
  else), no draft is built: the page says what changed, shows the current stretch,
  keeps the answers, and the coach generates again. A change that arrives while a
  draft is shown (for example after Verify on the page) withdraws the draft the same
  way. Selecting a different pair closes the review and discards its answers and
  draft. A correction made through **Correct** leaves the page, so on return the
  comparison shows the corrected data and no earlier draft exists.

## Consequences

- No API, Domain, persistence, or migration change. The questions and the draft
  builder are Admin presentation code (`Models/StretchReview.cs`,
  `Components/Pages/Admin/StretchReview.razor`). There is no Admin test project, so
  they are covered by the browser checks; a pure-function test project for Admin
  would be the place for unit tests if this grows.
- Answers and drafts are not kept anywhere. Storing a stretch review, linking
  observations to a stretch, AI-written summaries, more questions, sign-in, team
  permissions, and practice planning are separate later work.
- The question set is fixed in code. Changing it is a code change, and the draft's
  wording follows the labels.
