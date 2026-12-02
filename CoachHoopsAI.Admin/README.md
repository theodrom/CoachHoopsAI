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
  - Form: **Period** (Q1-Q4, H1/H2, or P1..Pn by format, then OT1, OT2, ...), **Clock remaining** (`m:ss`), and the **Home** and **Away** scores (the coach's side is badged **My team**). A collapsed **Box score (optional)** table holds the 14 cumulative counts per side; blank counts stay unknown.
  - **Save checkpoint** saves the chosen moment. **Confirm end of Q*n*** saves a 0:00 checkpoint for the selected period (overtime too) with the entered score, then moves the form on to the next period. It is shown only when period-end capture is on; otherwise a note links to the game settings.
  - Repeating a save with the same data reports "Already saved". Different data at a taken moment shows the saved checkpoint with an **Edit that checkpoint** button.
  - While a save, period-end confirmation, or correction is in flight, the whole form (inputs, box score, Save/Confirm/Cancel) and the Edit buttons are disabled, and "Saving..." is shown. The handler also ignores a second submission. The form re-enables when the request finishes. On a validation error, conflict, or network failure every entered value stays in place (a failed period-end confirmation also puts back the clock the coach had typed), so the coach can fix or retry without retyping.
  - **Saved checkpoints** table, in game order: period, clock, Home and Away scores, the My-team margin ("Up 3", "Down 10", "Tied"), and the source (Manual / Period end), with "corrected" and "box score" badges. **Edit** loads a checkpoint for an explicit correction. A period-end checkpoint keeps its 0:00 clock, though its period can be corrected.
- **Game review (M4C)**: `/admin/games/{id}/review`, read-only. It is linked from each row of the games list (**Review**), from the game page, and from the Checkpoints page. Every number comes from the API (Domain `GameReviewCalculator`); the page only formats it.
  - Header: matchup, Home and Away, My team, date, format, and the venue and competition when set.
  - **Score timeline**: saved checkpoints in game order, with game time, the unobserved time since the previous checkpoint, both scores, My team's margin ("Down 10", "Tied"), and the source. A row whose score went down is badged "check score".
  - With zero or one checkpoint, the page explains that a comparison needs two and links to the Checkpoints page.
  - **Compare**: tick any two checkpoints (a third tick replaces the earliest pick). The comparison is always in game order and shows the elapsed game time, both scores with points scored, and My team's margin change ("Down 10 → Tied, a margin change of +10").
  - If a score went down, both recorded scores are shown, with a "Please review these checkpoints" warning linking to the Checkpoints page. Points and margin change are hidden until it is corrected.
  - **Box score in this interval**: rows appear only for counts recorded for that side at both checkpoints; "-" means unknown and "inconsistent (8 → 7)" a decreasing count. FG%/3P%/FT% show a percentage, "no attempts", or "inconsistent".
  - The selection is kept in the URL (`?a=&b=`), so a reload, or Back after correcting a checkpoint, shows the comparison with the saved data.
- **Staff review** (see `Docs/ADR-0008-staff-review.md`):
  - On the Checkpoints page, the list has a **Data check** column; editing a verified checkpoint shows a note that saving a change puts it back to "needs checking", and after a correction opened from the review a **Back to game review** link returns to the same review. A correction sends the revision that was opened. If someone else corrected the checkpoint meanwhile, nothing is saved and the form keeps the coach's input (read-only), with a "This checkpoint was changed after you opened it" panel. It shows each changed field as opened / recorded now / your edit / merged draft (`Models/CheckpointMerge.cs`): fields the coach did not change take the recorded value, fields only they changed keep their edit, the same change in both is kept, and a field both changed differently needs an explicit **Keep recorded** / **Keep yours** choice. **Review the merged draft** (enabled once every conflict is chosen) loads the complete draft into the form on the recorded revision, with a note listing whose values it used; **Save correction** then saves it through the normal validation. A further correction before that save shows a fresh merge against the draft. **Discard my edit and load the current data** is always available.
- **API Integration**: Uses `IAnalysisApiClient`, `IGameSessionApiClient`, `IGameCheckpointApiClient`, `IGameReviewApiClient`, and `IGameObservationApiClient` to call the backend. A `409` `ProblemDetails` becomes `ApiConflictException`, carrying the existing checkpoint when the API names one.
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
