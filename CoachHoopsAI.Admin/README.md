# CoachHoopsAI.Admin

## Purpose


This project provides the Blazor Server admin UI for CoachHoopsAI.

## What's New in 3.1.0

- **New Analysis Form**: Enter basketball game data manually and submit to the API
- **Menu Update**: "Add Analysis" link with custom icon in the sidebar
- **Improved Navigation**: Only one menu item is active at a time

It allows users to:

- Browse and search persisted analyses
- View coaching suggestions and diagnostics
- Trigger new analyses from the UI
- Create, list, and edit game sessions (M4A)
- Capture, list, and correct game checkpoints, including period-end confirmation (M4B)
- Review a game's score timeline and compare any two checkpoints (M4C)
- Verify a game's recorded checkpoints, open their correction from the review, and add staff observations (staff review)
- Answer a guided review of one compared stretch, preview a deterministic draft, and save it as one shared draft per pair for the next coach to resume (guided stretch review)

---

## Responsibilities

- Display analysis history and details
- Call the API via `AnalysisApiClient`
- Render suggestions, diagnostics, and rules profile info
- Provide a modern, responsive UI using Bootstrap

---

## Key Features

- **Analysis List**: Paginated, filterable list of all analyses
- **Analysis Details**: View problem tags, suggestions, diagnostics, applied rules profile, **season, and location** for a single analysis; rules-profile names are reformatted for display (e.g. `Amateur_Default` shows as `Amateur (Default)`)
- **New Analysis Form**: captures raw box-score stats (made/attempted counts, not percentages) for Team and Opponent, plus Game Format (regulation/overtime structure) and Game Timing (current period, clock remaining) - both required, alongside Level and the existing metadata fields
- **Games (M4A)**: set up and edit game sessions.
  - `/admin/games` - list of games, newest date first, showing Home, Away, and My team; **New game** button
  - `/admin/games/new` - quick tip-off entry. Required fields come first: **Home team**, **Away team**, **My team** (Home/Away radio buttons labelled with the typed team names, no default, so the coach must pick), **Game date** (prefilled with today in the browser's local time zone, editable for past games), and **Game format** (defaults to 4x10, OT 5). Competition, season, venue, city, neutral site (Unknown/Yes/No), and officials (one per line) sit in a collapsed **More details (optional)** section.
  - `/admin/games/{id}` - reopens the same form for editing, showing the Game ID. The optional section opens automatically if it already has data. Saving keeps the same ID.
  - API validation errors (400 `ValidationProblemDetails`) are listed above the form.
  - *(M4B)* **Confirm period ends** checkbox (on by default) is the per-game opt-out from period-end capture. It is not tied to any competition level, so the coach decides. Once the game has a checkpoint, the period count and lengths are disabled, with the note "The game format is locked after the first checkpoint. If the format is wrong, create a replacement game and re-enter its checkpoints." The format name and every other detail stay editable. A `409` from the API is shown as an error.
- **Checkpoints (M4B)**: `/admin/games/{id}/checkpoints`, linked from the game page and from each row of the games list.
  - Form: **Period** (Q1-Q4, H1/H2, or P1..Pn by format, then OT1, OT2, ...), **Clock remaining**, and the **Home** and **Away** scores (the coach's side is badged **My team**). A collapsed **Box score (optional)** table holds the 14 cumulative counts per side; blank counts stay unknown.
  - **Clock remaining** takes digits only (numeric keyboard on a phone): the last two digits are seconds and any before them minutes. The colon is placed as you type (`745` shows `7:45`, `1200` shows `12:00`); one or two digits stay as typed, so `12` can still become `12:00`. A pasted `7:45` is read the same way. Backspace, Delete, selection and replacement work on the digits, and deleting the colon deletes the digit beside it. No digit is refused because the value so far is invalid (`0:80` can still become `08:00`); a fifth digit is. When the field loses focus or the form is saved, the value is normalized (`30` becomes `0:30`) and checked against the selected period: seconds 00-59, and no more than the period's length (the overtime length in overtime), e.g. "Enter a time between 0:00 and 8:00 for this period." Changing the period re-checks it. An invalid clock stays in the field with the message. The help text under the field shows the selected period's range. This applies to new checkpoints and corrections; a period-end checkpoint's clock stays disabled at 0:00. The live formatting is `GameCheckpoints.razor.js`, the parsing and checks are `Helpers/ClockEntry.cs`; the API still validates the clock against the stored format.
  - **Save checkpoint** saves the chosen moment. **Confirm end of Q*n*** saves a 0:00 checkpoint for the selected period (overtime too) with the entered score, then moves the form on to the next period. It is shown only when period-end capture is on; otherwise a note links to the game settings.
  - Repeating a save with the same data reports "Already saved". Different data at a taken moment shows the saved checkpoint with an **Edit that checkpoint** button.
  - While a save, period-end confirmation, or correction is in flight, the whole form (inputs, box score, Save/Confirm/Cancel) and the Edit buttons are disabled, and "Saving..." is shown. The handler also ignores a second submission. The form re-enables when the request finishes. On a validation error, conflict, or network failure every entered value stays in place (a failed period-end confirmation also puts back the clock the coach had typed), so the coach can fix or retry without retyping.
  - **Saved checkpoints** table, in game order: period, clock, Home and Away scores, the My-team margin ("Up 3", "Down 10", "Tied"), and the source (Manual / Period end), with "corrected" and "box score" badges. **Edit** loads a checkpoint for an explicit correction. A period-end checkpoint keeps its 0:00 clock, though its period can be corrected.
- **Game review (M4C)**: `/admin/games/{id}/review`, read-only. It is linked from each row of the games list (**Review**), from the game page, and from the Checkpoints page. Every number comes from the API (Domain `GameReviewCalculator`); the page only formats it.
  - The page is laid out for a coach, top to bottom, in three sections; it works on a phone (single column) and a desktop (timeline and comparison side by side). Styles are in `GameReview.razor.css`.
  - **1. Summary card**: matchup, date, format, venue, competition, and My team; the **Latest recorded score** with its moment ("End of Q4" or "End of OT1" for a 0:00 checkpoint, otherwise "Q3 4:00") and game time, and My team's margin ("Hawks up 6", "tied"). The page never says "Final", "won", or "Game over": nothing stored establishes that a game is complete (see `Docs/ADR-0007-game-review.md`). Beside it, **What has been recorded**: how many checkpoints (first to latest), how many staff observations from how many writers (with a link to them), and the **Data check** summary ("2 of 6 verified · 1 corrected since verified · 3 not verified") with a stacked bar and a "What does verified mean?" note. A game without checkpoints says "No score recorded yet" and links to the Checkpoints page.
  - **2. How the game developed**: the **timeline** of saved checkpoints in game order, each a card with the moment, game time, both scores (Home – Away), My team's margin ("Down 10", "Tied"), the source, and badges ("corrected", "check score" when a score went down). Between cards, the gaps are explicit, with durations from the API: play before the first checkpoint ("Tip-off to Q1 5:00: 5:00 of play ... not observed"), "6:00 of play not observed" between checkpoints, "Period break - no game time between these checkpoints" for end of a period vs start of the next, and at the end "Nothing recorded after End of Q4" (or the last moment).
  - With zero checkpoints the section explains what a checkpoint is and links to the Checkpoints page; with one, the comparison panel shows that checkpoint's score and asks for another moment.
  - **Compare**: tick any two checkpoints (a third tick replaces the earliest pick), or use **Compare first and latest**. On a desktop the comparison sits in a sticky panel beside the timeline; on a phone a bar at the bottom of the screen names the selection ("Comparing Q1 0:00 → Q3 4:00") with a **Show** button that moves to it. The comparison is always in game order and shows My team's margin change ("Hawks: Down 10 → Tied" with a "+10" badge, or "No change"), the elapsed game time, and a table of both scores with points scored.
  - If a score went down, both recorded scores are shown, with a "Please review these checkpoints" warning linking to the Checkpoints page. Points and margin change are hidden until it is corrected.
  - **Box score in this stretch** (collapsed): rows appear only for counts recorded for that side at both checkpoints; "-" means unknown and "inconsistent (8 → 7)" a decreasing count. FG%/3P%/FT% show a percentage, "no attempts", or "inconsistent".
  - The selection is kept in the URL (`?a=&b=`), so a reload, or Back after correcting a checkpoint, shows the comparison with the saved data.
- **Staff review** (on the Game review page; see `Docs/ADR-0008-staff-review.md`):
  - The **Data check** summary in the summary card (see above): "2 of 6 verified · 1 corrected since verified · 3 not verified", or "all N checkpoints are verified". Its "What does verified mean?" note explains that **Verify** is staff checking the data, separate from *Confirm end of period* (a capture action), and that who verified is not recorded yet.
  - Each timeline row has a **Data check** badge (Not verified / Verified / Corrected since verified, as computed by the API), a **Verify** button (sends the revision shown on the row), and **Correct**, which opens that checkpoint's correction form on the Checkpoints page (`?edit=<id>&returnUrl=<this review>`). If the checkpoint was corrected after the page loaded, Verify verifies nothing, says so, and reloads the current data.
  - A comparison says when it is based on data not yet verified, naming the endpoint; it is never blocked.
  - **3. What the coaches saw** (staff observations): cards side by side (stacked on a phone), oldest first, each with the author name badged "name not verified" and a UTC time. A form takes **Your name** and the **Observation**; adding never changes existing observations. The name stays filled in for the writer's next observation. Each submission sends a new `operationId`; if no usable response arrives, the page says the observation may or may not have been stored and that clicking **Add observation** again is safe (the retry reuses the id, so the API returns the original instead of a duplicate). Changing the name or text after that makes it a new submission, and the page says so.
  - On the Checkpoints page, the list has a **Data check** column; editing a verified checkpoint shows a note that saving a change puts it back to "needs checking", and after a correction opened from the review a **Back to game review** link returns to the same review. A correction sends the revision that was opened. If someone else corrected the checkpoint meanwhile, nothing is saved and the form keeps the coach's input (read-only), with a "This checkpoint was changed after you opened it" panel. It shows each changed field as opened / recorded now / your edit / merged draft (`Models/CheckpointMerge.cs`): fields the coach did not change take the recorded value, fields only they changed keep their edit, the same change in both is kept, and a field both changed differently needs an explicit **Keep recorded** / **Keep yours** choice. **Review the merged draft** (enabled once every conflict is chosen) loads the complete draft into the form on the recorded revision, with a note listing whose values it used; **Save correction** then saves it through the normal validation. A further correction before that save shows a fresh merge against the draft. **Discard my edit and load the current data** is always available.
- **Guided stretch review** (on the Game review page; see `Docs/ADR-0009-guided-stretch-review.md`, and `Docs/ADR-0010-stretch-review-save-resume.md` for saving): **Review this stretch** on a comparison opens a guided review of that pair under the timeline (`Components/Pages/Admin/StretchReview.razor`; labels, draft builder and change list in `Models/StretchReview.cs`; API DTOs in `Models/StretchReviewDtos.cs`; client `Services/StretchReviewApiClient.cs`). If a draft is saved for the pair, the button reads **Open the saved stretch review**.
  - The stretch as recorded: both moments, both scores, My team's margin at each, elapsed game time, the margin change, and each checkpoint's verification badge - from the API's evidence only.
  - "What stood out in this stretch?": We were slow getting back (optional follow-up: after our turnovers / after our shots / in both situations / not sure, can be left blank), We had trouble getting good shots, We turned the ball over, They got second chances, Our defense held up, Our offense found good shots, Other (text, up to 300 characters), I'm not sure, and **Skip this question**.
  - **Preview draft** re-reads the pair, then shows a deterministic preview badged "Preview · not saved": what the record shows, your answers, what the comparison shows (the change between the selected checkpoints, which on its own cannot establish a cause), staff observations labelled "not linked to this stretch" (writer, "name not verified", unmerged), and what is still open. Changing an answer (or the observations) marks the preview out of date until **Preview again**. **Revise answers** and **Discard preview** are available.
  - **Save draft** (in the preview) is the only action that writes: one shared draft per game and pair, in either selection order. The save state is always shown: **Not saved**, **Unsaved changes**, or **Saved draft** (version N). Saved drafts have no verified author and no approval status. Save is enabled only for a preview built from the current data that shows the current answers.
  - **Saved stretch reviews** (a card on Game review) lists the game's drafts: the pair, version, save time, and *Up to date* / *Data changed since saved* / *Checkpoint deleted*. **Open** selects the pair and opens the review with the saved answers restored and the saved draft shown as saved. The open review is in the URL (`&stretch=true`), so reload, Back, and a return from a correction reopen it; unsaved answers and previews stay page-only.
  - If the data changed since the save (a correction, a verification, a new observation, a renamed team), the page lists what changed and keeps the saved draft readable; **Preview again** builds a new preview from the current data with the answers kept, and only **Save draft** replaces the saved version. If a checkpoint of the pair no longer exists, the saved draft stays readable and the page explains that the pair can no longer be compared, so it cannot be previewed or saved again.
  - Save outcomes: a data change between preview and save withdraws the preview (answers kept) and lists the change. A save by someone else since you opened the draft shows their version as the saved draft, keeps your answers and preview, and asks you to choose **Keep my answers** (your next save replaces their version) or **Load version N's answers**. An unconfirmed save (lost response) says so, and **Save draft** again retries with the same `operationId`: it never saves a second copy or overwrites a newer save. Selecting another pair closes the review (unsaved answers are discarded). With fewer than two checkpoints the page explains that a stretch review needs two.
- **Post-game summary** (see `Docs/ADR-0011-post-game-summary.md`): the API writes the text; Admin only displays it and the statuses the API computes.
  - **Game review** shows a compact **Game summary** card in its summary section (`Components/Pages/Admin/GameSummaryCard.razor`): it leads with the latest recorded score and time, then up to two margin changes, then **Data check now** (the current verification of the checkpoints the summary used), and **View full summary**. Without a summary it offers **Create summary** (disabled with no checkpoint). When the data changed since the save, the card keeps the saved headline, lists the first changes, and offers **Refresh summary**. The card re-reads its status whenever the review reloads (e.g. after **Verify**).
  - **`/admin/games/{id}/summary`** (`Components/Pages/Admin/GameSummary.razor`): the full saved text (coverage, margin changes, every interval, points by period with partial periods labelled "through m:ss remaining", the margins at checkpoints, and the box score as of the latest checkpoint with "not recorded" kept), the list of changes when stale, the note the last refresh left (kept until the next refresh, including "The summary text did not change."), the current verification of each checkpoint against the revision the summary used, and the verification snapshot captured when the summary was prepared (collapsed, labelled "Verification when this summary was prepared"; reference only, never used for the current state). DTOs in `Models/GameSummaryDtos.cs`, wording and the retry-safe save in `Models/GameSummaryView.cs`, client `Services/GameSummaryApiClient.cs` (a save with no usable response is retried with the same `operationId`).
- **Competition feeds (owner back office)**: `/owner/competition-feeds` (`Components/Pages/Owner/CompetitionFeeds.razor`; nav: **Feeds (owner)**). See `Docs/ADR-0012-competition-feed-mappings.md`.
  - **Sign-in.** Nothing but the **Owner sign-in** form is shown until the API recognises the owner key (`GET api/owner/me`).
    - The key is held in server memory for that Blazor circuit only (`Services/OwnerSession.cs`). It is never rendered, and never put in a cookie or browser storage. A reload asks for it again.
    - `Services/CompetitionFeedsApiClient.cs` sends it as `Authorization: OwnerKey ...`. Any `401` signs the circuit out.
    - **Sign out** clears it.
  - **Providers configured on the server** lists each provider's name, id and connection status. Endpoints are never shown, and providers are added in the server's configuration, not here.
  - **Mappings** table.
    - Columns: competition, country, season ("-" when none), provider, the provider's competition id.
    - **Enabled (this mapping)**, with an **Enable**/**Disable** button, is a separate column from **Provider connection (server)**. A note above the table says that an enabled mapping imports nothing while its provider is not connected.
    - A mapping whose provider is no longer configured shows "Provider not configured on the server" and cannot be enabled.
  - **Add mapping** and **Edit** open a form.
    - Fields: competition name, country, optional season, a provider selector filled from the API's provider list, and the provider's competition id ("not a URL").
    - Add has an **Enable this mapping now** checkbox, off by default. Edit keeps the current switch.
    - Field errors from the API are shown under each field.
    - On a duplicate, the stored mapping is named and the form keeps the input.
    - On a stale edit ("changed since you opened it"), the stored version is shown and the input is kept; **Save** then applies it to the version shown.
  - **Fixture preview** (read-only; `Docs/ADR-0013-balldontlie-fixture-preview.md`). A mapping whose provider is **Ready** has **Preview fixtures**. Without one, the page says that no provider is ready.
    - Pick the provider's game date and **Find fixtures**: the day's games (start, teams, status, score). **Follow** one to show its teams, score, quarter, clock (or "not available"), status, and **Last successful refresh** (the time the API read the provider).
    - Scores show "-" before play, never 0. A scheduled game reads "Scheduled, starts ... UTC".
    - Polls once every 20 s while followed. On a rate limit (`429`) it waits at least the API's `Retry-After` and keeps the last good data. It stops at a settled state (final, postponed, canceled, abandoned), on **Stop following** (shown only while polling), **Close preview**, sign-out, leaving the page, or an error a retry cannot fix.
    - Nothing is saved. Checkpoints stay manual; the panel links to the games list.
    - `CompetitionFeedsApiClient.FindFixturesAsync`/`GetFixtureAsync` return an outcome (ok, rate limited with the wait, refused with the API's `reason`, or failed). They read ProblemDetails only for `404`, `409`, `429` and `502`; any other failure is a generic "API error" without a body.
- **API Integration**: Uses `IAnalysisApiClient`, `IGameSessionApiClient`, `IGameCheckpointApiClient`, `IGameReviewApiClient`, `IGameObservationApiClient`, `IStretchReviewApiClient`, and `IGameSummaryApiClient` to call the backend. `IStretchReviewApiClient.SaveAsync` returns an outcome (saved; the API's 409 `reason` with its `currentDraft`/`currentEvidence`/`missingCheckpointIds`; or uncertain, when no usable response arrived) instead of throwing. A `409` `ProblemDetails` becomes `ApiConflictException`, carrying the existing checkpoint when the API names one.
- **Blazor Server**: Real-time UI updates, no client-side build required

---

## Configuration

- API base URL is set in `appsettings.Development.json` and `appsettings.json`
- Requires the API project (`CoachHoopsAI.Api`) to be running

---

## Launching

- Use the VS Code compound launch config (`Run API + Admin`) to start both API and Admin together
- Admin UI will open automatically at `https://localhost:7071`

---

## Future Improvements

- Edit and manage rules profiles
- User authentication and roles
- Enhanced filtering and export
