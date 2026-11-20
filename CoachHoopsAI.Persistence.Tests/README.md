# CoachHoopsAI.Persistence.Tests

## Purpose

Tests for `CoachHoopsAI.Persistence`, starting with the M4A game-session
repository and its EF Core mapping.

## What's covered

- `GameSessionRepository` against the real `CoachHoopsAIDbContext` model:
  - a minimal session (teams, My team, date, format) round-trips, and optional
    fields come back `null`/`Unknown`/empty
  - two sessions with the same teams and date are stored separately
  - adding venue/competition/season/city/officials and a format name later keeps
    `Id` and `CreatedUtc` and updates `UpdatedUtc`; timestamps are read back as UTC
  - My team = Away survives retrieval and renaming both teams
  - each `NeutralSiteStatus` (`Unknown`, `Yes`, `No`) round-trips distinctly
  - `MyTeamSide`/`NeutralSite` are stored as names (`"Away"`, `"No"`), not ordinals
  - list ordering (newest `GameDate`, then newest `CreatedUtc`) and paging
  - unknown ids: get returns `null`, update returns `false`

## Testing boundary

Uses an **in-memory SQLite** database (`DataSource=:memory:`, one open
connection per test class instance). The schema comes from
`Database.EnsureCreated()`, built from the EF model. The SQL Server migrations are
**not** run here. Each read uses a fresh `DbContext`, so values really
round-trip through the database instead of coming from the change tracker. No
SQL Server, HTTP, or mocking framework is involved.

`Microsoft.EntityFrameworkCore.Sqlite` comes transitively from
`CoachHoopsAI.Persistence`.

## Running

```
dotnet test CoachHoopsAI.Persistence.Tests
```
