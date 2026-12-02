# CoachHoopsAI

CoachHoopsAI is an AI-assisted basketball coaching analysis platform.

The system analyzes team and opponent game statistics, applies configurable basketball rules, detects problem areas, and generates actionable coaching suggestions tailored to the competition context.

The current version (**V3.1.0**) includes:

- deterministic, explainable rule-based analysis
- configurable rule thresholds via Rules Profiles
- real AI-powered coaching suggestions
- structured, schema-validated AI output
- diagnostics used as AI grounding
- strong API validation and regression samples
- **persistence of every analysis (input, diagnostics, tags, suggestions, season, location, AI model) to SQL Server as top-level columns**
- **history retrieval and search endpoints**
- **Blazor Admin UI for browsing analyses, suggestions, and diagnostics**
- game format and game timing captured per analysis, alongside raw box-score inputs (made/attempted counts, not percentages)
- automated unit and integration tests across the Domain, Application, Infrastructure, API, and Persistence layers
- **game sessions (M4A)**: create a game at tip-off with just the two teams, My team, the date, and the format, then reopen it later to add venue, competition, season, or officials under the same game ID (`/api/game-sessions`, Admin **Games** page)
- **game checkpoints (M4B)**: capture the score at any moment, or confirm each period end with one click. Fill gaps after the game and correct entries. The game format locks once checkpoints exist (`/api/game-sessions/{id}/checkpoints`, Admin **Checkpoints** page)
- **game review (M4C)**: a read-only score timeline per game, plus a comparison of any two checkpoints showing elapsed game time, points per side, My team's margin change, and interval box-score counts. Inconsistent entries are flagged for review instead of producing wrong numbers (`/api/game-sessions/{id}/review`, Admin **Game review** page)
- **staff review**: verify each checkpoint's recorded data (a correction puts it back to "needs checking"), open corrections from the review, and keep coaches' differing observations side by side
- **guided stretch review**: answer "What stood out in this stretch?" for two compared checkpoints, preview a deterministic draft, and save it as one shared draft per pair that the next coach can find and resume on Game review (`/api/game-sessions/{id}/stretch-reviews`)

---

## Architecture Overview

The solution follows a layered architecture:

- **API** � HTTP boundary, validation, DTOs, mapping
- **Application** � orchestration, diagnostics, rules profile resolution
- **Domain** � basketball concepts and deterministic rules
- **Infrastructure** � AI and external service implementations

Each layer has a single responsibility and minimal coupling.

---

## Admin UI (V3.1.0)

CoachHoopsAI.Admin is a Blazor Server project providing a modern admin interface:

- Browse/search persisted analyses
- View coaching suggestions, diagnostics, and applied rules profile
- Paginated, filterable history
- Responsive UI (Bootstrap)
- **New in 3.1.0:** Add Analysis form, improved navigation, and custom sidebar icon

### Launching the UI

- Use the VS Code compound launch config (**Run API + Admin**) to start both API and Admin together
- Admin UI opens automatically at `https://localhost:7071`
- API runs at `https://localhost:7294` (no root page)

See [CoachHoopsAI.Admin/README.md](CoachHoopsAI.Admin/README.md) for details.

---

## Key Concepts

### Game Analysis

Input:

- Team stats and opponent stats (raw box-score counts: made/attempted shooting, rebounds, assists, turnovers, steals, blocks, fouls)
- Game format (regulation periods/length, overtime length) and game timing (current period, clock remaining) — both required
- Competition level
- Season (now a top-level field and column)
- Location (now a top-level field and column)
- Optional game metadata
- Optional rules profile override

Output:

- ProblemTags (deterministic)
- Coaching suggestions (AI-generated)
- Diagnostics explaining *why* tags fired
- Applied rules profile

### Rules Profiles (V1.3)

Rules are no longer hardcoded.

- Thresholds are defined in named **Rules Profiles**
- Each Level maps to a default profile
- Requests can override the profile
- Profiles are currently configured via `appsettings.json`

This enables �levels inside levels� (e.g. development vs advanced teams).

### AI Integration (V2.0)

AI suggestions are generated using a real LLM via the OpenAI Responses API.

- Deterministic rules and diagnostics provide grounding
- Suggestions are returned as structured JSON (schema enforced)
- AI is isolated behind an interface and can be swapped or disabled
- A fake AI client remains available for development and testing

### Game Sessions (M4A)

A game session is one game a coach is tracking. It gets a stable ID when it is created, before any analysis exists.

- Required: Home team, Away team, My team (stored as the Home/Away side, so renaming a team never changes it), game date, game format
- Optional: competition, season, venue, city, neutral site (Unknown/Yes/No), officials
- Editable later; the ID never changes
- Not linked to analyses yet.

See [Docs/ADR-0005-game-sessions.md](Docs/ADR-0005-game-sessions.md).

### Game Checkpoints (M4B)

A checkpoint is the cumulative state of a game at one moment: the period, the clock, and the Home and Away score. Optional cumulative box-score counts can be added, and any count left out stays unknown.

- **Save checkpoint** at any period and clock. **Confirm period end** saves a 0:00 checkpoint for the selected period, including overtime, with the current score. Period-end confirmation is on by default and can be turned off per game (e.g. EasyBasket).
- One checkpoint per game, period, and clock. Saving the same data again is safe. Saving different data at a taken moment points the coach to the existing checkpoint to correct it.
- Checkpoints can be added out of order after the game and corrected explicitly. They are always listed in game order.
- Scores are stored per Home/Away side. My team only changes the coach's view (e.g. "Down 10").
- Once a game has a checkpoint, its format's periods and lengths are locked. Other game details stay editable.

Routes are `/api/game-sessions/{id}/checkpoints`, and the Admin **Checkpoints** page is reachable from each game. See [Docs/ADR-0006-game-checkpoints.md](Docs/ADR-0006-game-checkpoints.md).

### Game Review (M4C)

A read-only review of a game's checkpoints. Nothing is stored and no analysis is generated.

- **Timeline**: every saved checkpoint in game order, with elapsed game time, the unobserved game time since the previous checkpoint, both scores, and My team's margin.
- **Compare two checkpoints**, in either order: elapsed game time, points scored by each side, and the change in My team's margin. If a score went down between the two, both recorded scores are shown and the coach is asked to review them; points and margin change are withheld until corrected.
- **Interval box score**: a count appears only when both checkpoints recorded it for the same side. Missing counts stay unknown, and decreasing counts are flagged. FG%, 3P%, and FT% come from the interval's own makes and attempts; with no attempts there is no percentage.
- The calculations live in the Domain and are served by `/api/game-sessions/{id}/review`, so every frontend shows the same numbers.

The Admin **Game review** page is reachable from the Games list, the game page, and the Checkpoints page. It is laid out for a coach and works on a phone: first the matchup with the latest recorded score and its moment (e.g. "End of Q4"; the app does not record when a game is complete, so it never claims a final score) and how much of the record staff have verified; then the timeline, with unobserved stretches shown explicitly, and the comparison of two checkpoints; then the staff observations. See [Docs/ADR-0007-game-review.md](Docs/ADR-0007-game-review.md).

### Staff Review (first slice, after M4C)

Staff check the data an assistant entered, on the Game review page:

- Each checkpoint shows whether staff have **verified** its recorded data. Verification names the exact version that was checked, so a later correction puts the checkpoint back to "needs checking". An old verification never looks current.
- **Verify** and **Correct** sit on each timeline row; Correct opens the existing correction form and returns to the review. Viewing and comparing work while verification is pending.
- **Staff observations**: coaches add their own view of the game. Observations are append-only, so differing views stay side by side.
- A correction is made to the version the coach opened. If someone else corrected the checkpoint in the meantime, nothing is overwritten: the coach's edit is merged field by field with the recorded version (edits to different fields both survive; a field both coaches changed differently needs an explicit choice), and the merged draft is shown for review before it is saved.
- Adding an observation is safe to retry after a lost response; a retry never stores a duplicate.
- **Review this stretch** (guided post-game review): from a comparison, the coach answers "What stood out in this stretch?" (predefined choices, an optional follow-up, Other, I'm not sure, or skip) and gets a deterministic draft on the page that combines the recorded comparison, their answers, and the staff observations (shown as not linked to this stretch). Opening, answering, and previewing change nothing; **Save draft** keeps one shared draft per game and pair (either selection order), listed under **Saved stretch reviews** so the next coach can resume it. A saved draft keeps the evidence it was based on (checkpoint revisions and verification, the comparison values, the observations). If the data has changed since, the page shows what changed and the coach refreshes explicitly, with their answers kept. A save never overwrites someone else's newer save, never saves over changed data, and is safe to retry. Drafts have no verified author or approval status. See [Docs/ADR-0009-guided-stretch-review.md](Docs/ADR-0009-guided-stretch-review.md) and [Docs/ADR-0010-stretch-review-save-resume.md](Docs/ADR-0010-stretch-review-save-resume.md).
- Staff Review is a **local prototype**. Verification covers checkpoint scores and stats only. There is no staff sign-in or team roles yet (planned separately): a verification records no person, and an observation's author name is self-declared and shown as "not verified".

Routes: `PUT /api/game-sessions/{id}/checkpoints/{checkpointId}/verification`, `GET`/`POST /api/game-sessions/{id}/observations`, `GET /api/game-sessions/{id}/stretch-reviews`, `GET`/`PUT /api/game-sessions/{id}/stretch-reviews/pair?first=&second=`. See [Docs/ADR-0008-staff-review.md](Docs/ADR-0008-staff-review.md).

### Analysis History (V2.1)

Every analysis request is persisted as an immutable record.

- Stored fields include: input snapshot, applied rules profile, problem tags, diagnostics, AI suggestions, ruleset and prompt versions
- Each `POST /api/game-analysis` response now returns an `AnalysisId`
- History is queryable via `GET /api/analyses/{id}` and `GET /api/analyses` (filter by team, level, tag, date range; paged)
- Backed by SQL Server via the `CoachHoopsAI.Persistence` project (EF Core, with migrations)

---

## Samples

`Docs/samples/` contains regression JSON payloads for:

- common basketball scenarios
- expanded rule coverage
- validation failures

See [Docs/samples/README.md](Docs/samples/README.md) for per-sample details. These samples should be used to verify system behavior after any rule or AI change.

---

## Current Limitations

- No authentication. Staff review therefore records no verifier, and observation author names are self-declared (shown as "not verified").

Authentication and user roles will be introduced in a future version.

---

## Documentation

See [Docs/README.md](Docs/README.md) for the full documentation index.
