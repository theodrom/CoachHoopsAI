# CoachHoopsAI.Persistence

## Purpose

This project provides the data persistence layer for CoachHoopsAI.

It implements the storage contracts defined by the Application layer, using **Entity Framework Core** against **SQL Server**.

Introduced in **V2.1**.

---

## Responsibilities

- Define the EF Core `DbContext` (`CoachHoopsAIDbContext`)
- Map application records to persistence entities (`AnalysisRecordEntity`)
- Implement `IAnalysisRepository` (`AnalysisRepository`) and `IGameSessionRepository` (`GameSessionRepository`, M4A)
- Own EF Core migrations for the CoachHoopsAI database

---

## Key Components

### DbContext

- `CoachHoopsAIDbContext` � exposes `Analyses` (`DbSet<AnalysisRecordEntity>`), with indexes on `CreatedUtc`, `TeamName`, `GameDate`, and `GameSessions` (`DbSet<GameSessionEntity>`, M4A), with indexes on `GameDate` and `CreatedUtc`

### Entities

- `AnalysisRecordEntity` � immutable row capturing a single analysis: input JSON snapshot, problem tags JSON, diagnostics JSON, suggestions JSON, applied/requested rules profiles, ruleset and prompt versions, AI model, **season, location** columns (added V3.1)

- `GameSessionEntity` *(M4A)* - one **mutable** row per game session in the `GameSessions` table. It holds the Home/Away team names, `MyTeamSide` and `NeutralSite` (both stored **by name**, e.g. `"Away"`/`"Unknown"`, never by ordinal), `GameDate` (SQL `date`), the `GameFormat` flattened into `RegulationPeriods`/`RegulationPeriodMinutes`/`OvertimePeriodMinutes`/`GameFormatName`, the optional competition/season/venue/city, and `Officials` as a JSON array in one text column. `CreatedUtc`/`UpdatedUtc` are read back as UTC.

### Repositories

- `AnalysisRepository` � `SaveAsync`, `GetByIdAsync`, `SearchAsync` with paging and optional filters (team, level, tag, date range). `season`/`location` are **not** search filters, but are returned (along with `aiModel`) on every `GetByIdAsync`/`SearchAsync` result.

- `GameSessionRepository` *(M4A)* - `AddAsync`, `GetByIdAsync`, `UpdateAsync` (overwrites the details and `UpdatedUtc`, never `Id`/`CreatedUtc`; returns `false` for an unknown id), and `ListAsync` (newest `GameDate`, then newest `CreatedUtc`; page size clamped to `1..100`).

### Migrations

- `20260220131412_InitialSqlServer` � creates the `Analyses` table and indexes
- `20260505154155_AddSeasonAndLocationToAnalysisRecord` � adds `Season` and `Location` columns to `Analyses`
- `20261120171329_AddGameSessions` - creates the `GameSessions` table and its indexes; `Analyses` is untouched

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
- Analysis records are append-only (never mutated after write). Game sessions are the exception: they are mutable by design, so a coach can complete or correct the details under the same id.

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
