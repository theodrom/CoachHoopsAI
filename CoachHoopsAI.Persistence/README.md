# CoachHoopsAI.Persistence

## Purpose

This project provides the data persistence layer for CoachHoopsAI.

It implements the storage contracts defined by the Application layer, using **Entity Framework Core** against **SQL Server**.

Introduced in **V2.1**.

---

## Responsibilities

- Define the EF Core `DbContext` (`CoachHoopsAIDbContext`)
- Map application records to persistence entities (`AnalysisRecordEntity`)
- Implement `IAnalysisRepository` (`AnalysisRepository`), `IGameSessionRepository` (`GameSessionRepository`, M4A), and `IGameCheckpointRepository` (`GameCheckpointRepository`, M4B)
- Own EF Core migrations for the CoachHoopsAI database

---

## Key Components

### DbContext

- `CoachHoopsAIDbContext` � exposes `Analyses` (`DbSet<AnalysisRecordEntity>`), with indexes on `CreatedUtc`, `TeamName`, `GameDate`, and `GameSessions` (`DbSet<GameSessionEntity>`, M4A), with indexes on `GameDate` and `CreatedUtc`, and `GameCheckpoints` (`DbSet<GameCheckpointEntity>`, M4B), with a **unique** index on `(GameSessionId, Period, ClockRemainingSeconds)`

### Entities

- `AnalysisRecordEntity` � immutable row capturing a single analysis: input JSON snapshot, problem tags JSON, diagnostics JSON, suggestions JSON, applied/requested rules profiles, ruleset and prompt versions, AI model, **season, location** columns (added V3.1)

- `GameSessionEntity` *(M4A)* - one **mutable** row per game session in the `GameSessions` table. It holds the Home/Away team names, `MyTeamSide` and `NeutralSite` (both stored **by name**, e.g. `"Away"`/`"Unknown"`, never by ordinal), `GameDate` (SQL `date`), the `GameFormat` flattened into `RegulationPeriods`/`RegulationPeriodMinutes`/`OvertimePeriodMinutes`/`GameFormatName`, the optional competition/season/venue/city, and `Officials` as a JSON array in one text column. `CreatedUtc`/`UpdatedUtc` are read back as UTC. *(M4B)* `PeriodEndCaptureEnabled` (bit, existing rows default to on) and `FormatLocked` (bit, set by the first checkpoint, never cleared; an EF Core **concurrency token**).

- `GameCheckpointEntity` *(M4B)* - one row per checkpoint in the `GameCheckpoints` table (FK to `GameSessions`, cascade delete): `Period`, `ClockRemainingSeconds`, `HomeScore`/`AwayScore`, `Source` (by name), `CreatedUtc`/`CorrectedUtc` (read back as UTC), and 28 nullable box-score columns (`HomeStats_*`/`AwayStats_*`, EF Core complex types). Null means not recorded.

### Repositories

- `AnalysisRepository` � `SaveAsync`, `GetByIdAsync`, `SearchAsync` with paging and optional filters (team, level, tag, date range). `season`/`location` are **not** search filters, but are returned (along with `aiModel`) on every `GetByIdAsync`/`SearchAsync` result.

- `GameSessionRepository` *(M4A)* - `AddAsync`, `GetByIdAsync`, `UpdateAsync` (overwrites the details and `UpdatedUtc`, never `Id`/`CreatedUtc`; returns `NotFound` for an unknown id; M4B: writes only while `FormatLocked` still matches the caller's value, otherwise `Conflict`), and `ListAsync` (newest `GameDate`, then newest `CreatedUtc`; page size clamped to `1..100`).

- `GameCheckpointRepository` *(M4B)* - `ListAsync` (game order), `GetAsync`, `GetAtAsync`, `AddAsync`, and `UpdateAsync`. Each write runs in one transaction that first claims the session row with `UPDATE ... SET FormatLocked = 1 WHERE Id =  AND <format = the validated format>`. No match means `FormatChanged` (nothing written), so a checkpoint never commits under a format it was not validated against. A unique-index violation (SQL Server 2601/2627, SQLite 2067/1555) becomes `MomentOccupied`.

### Migrations

- `20260220131412_InitialSqlServer` � creates the `Analyses` table and indexes
- `20260505154155_AddSeasonAndLocationToAnalysisRecord` � adds `Season` and `Location` columns to `Analyses`
- `20261120171329_AddGameSessions` - creates the `GameSessions` table and its indexes; `Analyses` is untouched
- `20261120191818_AddGameCheckpoints` - creates `GameCheckpoints` with its unique moment index, and adds `GameSessions.PeriodEndCaptureEnabled` (default `1` for existing games, hand-edited from the generated `false`) and `GameSessions.FormatLocked` (default `0`)

To add a migration:

```powershell
dotnet ef migrations add <Name> --project CoachHoopsAI.Persistence --startup-project CoachHoopsAI.Api
```

---

## Configuration

Requires a connection string at `ConnectionStrings:CoachHoopsAI` (configured in the API host). Example:

```json
"ConnectionStrings": {
  "CoachHoopsAI": "Server=localhost;Database=CoachHoopsAI;Trusted_Connection=True;TrustServerCertificate=True"
}
```

To create or update the database:

```powershell
dotnet ef database update --project CoachHoopsAI.Persistence --startup-project CoachHoopsAI.Api
```

---

## Design Principles

- No business logic; storage only
- Application code depends on `IAnalysisRepository`, never on EF Core types
- Snapshots (input, tags, diagnostics, suggestions) are stored as serialized JSON for full auditability
- Analysis records are append-only (never mutated after write). Game sessions are the exception: they are mutable by design, so a coach can complete or correct the details under the same id. Checkpoints are mutable only through explicit corrections.

---

## What This Project Does NOT Do

- No HTTP handling
- No validation
- No basketball rules
- No AI calls

---

## Dependencies

- CoachHoopsAI.Application (for `IAnalysisRepository` and models)
- Microsoft.EntityFrameworkCore.SqlServer
