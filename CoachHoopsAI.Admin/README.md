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
- **Games (M4A)**: set up and edit game sessions. These screens cover game setup and editing only. Checkpoints and the game review come in later milestones.
  - `/admin/games` - list of games, newest date first, showing Home, Away, and My team; **New game** button
  - `/admin/games/new` - quick tip-off entry. Required fields come first: **Home team**, **Away team**, **My team** (Home/Away radio buttons labelled with the typed team names, no default, so the coach must pick), **Game date** (prefilled with today in the browser's local time zone, editable for past games), and **Game format** (defaults to 4x10, OT 5). Competition, season, venue, city, neutral site (Unknown/Yes/No), and officials (one per line) sit in a collapsed **More details (optional)** section.
  - `/admin/games/{id}` - reopens the same form for editing, showing the Game ID. The optional section opens automatically if it already has data. Saving keeps the same ID.
  - API validation errors (400 `ValidationProblemDetails`) are listed above the form.
- **API Integration**: Uses `IAnalysisApiClient` and `IGameSessionApiClient` to call the backend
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
