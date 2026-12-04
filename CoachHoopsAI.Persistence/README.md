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

- `CoachHoopsAIDbContext` � exposes `Analyses` (`DbSet<AnalysisRecordEntity>`), with indexes on `CreatedUtc`, `TeamName`, `GameDate`, and `GameSessions` (`DbSet<GameSessionEntity>`, M4A), with indexes on `GameDate` and `CreatedUtc`, and `GameCheckpoints` (`DbSet<GameCheckpointEntity>`, M4B), with a **unique** index on `(GameSessionId, Period, ClockRemainingSeconds)`, and `GameObservations` (`DbSet<GameObservationEntity>`, staff review), indexed on `(GameSessionId, CreatedUtc)`, and `StretchReviewDrafts` (`DbSet<StretchReviewDraftEntity>`, guided stretch review), with a **unique** index on `(GameSessionId, FirstCheckpointId, SecondCheckpointId)`, and `GameSummaries` (`DbSet<GameSummaryEntity>`, post-game summary), with a **unique** index on `GameSessionId`, and `CompetitionFeedMappings` (`DbSet<CompetitionFeedMappingEntity>`, competition feeds), with a **unique** index on `(ProviderId, ExternalCompetitionId, Season)`

### Entities

- `AnalysisRecordEntity` � immutable row capturing a single analysis: input JSON snapshot, problem tags JSON, diagnostics JSON, suggestions JSON, applied/requested rules profiles, ruleset and prompt versions, AI model, **season, location** columns (added V3.1)

- `GameSessionEntity` *(M4A)* - one **mutable** row per game session in the `GameSessions` table. It holds the Home/Away team names, `MyTeamSide` and `NeutralSite` (both stored **by name**, e.g. `"Away"`/`"Unknown"`, never by ordinal), `GameDate` (SQL `date`), the `GameFormat` flattened into `RegulationPeriods`/`RegulationPeriodMinutes`/`OvertimePeriodMinutes`/`GameFormatName`, the optional competition/season/venue/city, and `Officials` as a JSON array in one text column. `CreatedUtc`/`UpdatedUtc` are read back as UTC. *(M4B)* `PeriodEndCaptureEnabled` (bit, existing rows default to on) and `FormatLocked` (bit, set by the first checkpoint, never cleared; an EF Core **concurrency token**).

- `GameCheckpointEntity` *(M4B)* - one row per checkpoint in the `GameCheckpoints` table (FK to `GameSessions`, cascade delete): `Period`, `ClockRemainingSeconds`, `HomeScore`/`AwayScore`, `Source` (by name), `CreatedUtc`/`CorrectedUtc` (read back as UTC), and 28 nullable box-score columns (`HomeStats_*`/`AwayStats_*`, EF Core complex types). Null means not recorded. *(Staff review)* `Revision` (`int`, `1` when saved, `+1` per correction; an EF Core **concurrency token**), and `VerifiedRevision`/`VerifiedUtc` (nullable; the latest staff verification, current only while `VerifiedRevision = Revision`; corrections never write them).

- `GameObservationEntity` *(staff review)* - one row per observation in `GameObservations` (FK to `GameSessions`, cascade delete): `OperationId` (client-generated per submission; unique per game), `AuthorName` (max 80, self-declared), `Text` (max 4000), `CreatedUtc` (read back as UTC). Insert-only.

- `StretchReviewDraftEntity` *(guided stretch review)* - one row per saved draft in `StretchReviewDrafts` (FK to `GameSessions` only, cascade delete; deliberately **no FK to the checkpoints**, so a draft stays readable if one disappears): the normalized pair (`FirstCheckpointId`/`SecondCheckpointId`), `Version`, `AnswersJson` and `EvidenceJson` (System.Text.Json, enums **by name**), `EvidenceFingerprint` (64 hex chars), `LastOperationId`, `CreatedUtc`/`SavedUtc` (read back as UTC).
- `GameSummaryEntity` *(post-game summary)* - one row per game in `GameSummaries` (FK to `GameSessions` only, cascade delete; no FK to the checkpoints): `Version` (concurrency token), `Generator`, `EvidenceJson`, `EvidenceFingerprint` (64 hex chars), `DocumentJson` (the text as written), `VerificationJson` (the verification snapshot captured while the summary was prepared; reference only), `ChangeNoteJson` (null for version 1), `LastOperationId`, `CreatedUtc`/`SavedUtc` (read back as UTC). JSON as for drafts (enums by name).

- `CompetitionFeedMappingEntity` *(competition feeds)* - one row per mapping in `CompetitionFeedMappings`, linked to nothing else. Columns: `CompetitionName` (max 120), `Country` (max 80), `Season` (max 20; `""` when the mapping has none, so "no season" is one value for the unique index on every database), `ProviderId` (max 50), `ExternalCompetitionId` (max 100), `Enabled`, `Version` (concurrency token), and `CreatedUtc`/`UpdatedUtc` (read back as UTC). Identifiers only: no endpoint or credential.

### Repositories

- `AnalysisRepository` � `SaveAsync`, `GetByIdAsync`, `SearchAsync` with paging and optional filters (team, level, tag, date range). `season`/`location` are **not** search filters, but are returned (along with `aiModel`) on every `GetByIdAsync`/`SearchAsync` result.

- `GameSessionRepository` *(M4A)* - `AddAsync`, `GetByIdAsync`, `UpdateAsync` (overwrites the details and `UpdatedUtc`, never `Id`/`CreatedUtc`; returns `NotFound` for an unknown id; M4B: writes only while `FormatLocked` still matches the caller's value, otherwise `Conflict`), and `ListAsync` (newest `GameDate`, then newest `CreatedUtc`; page size clamped to `1..100`).

- `GameCheckpointRepository` *(M4B)* - `ListAsync` (game order), `GetAsync`, `GetAtAsync`, `AddAsync`, and `UpdateAsync`. Each write runs in one transaction that first claims the session row with `UPDATE ... SET FormatLocked = 1 WHERE Id =  AND <format = the validated format>`. No match means `FormatChanged` (nothing written), so a checkpoint never commits under a format it was not validated against. A unique-index violation (SQL Server 2601/2627, SQLite 2067/1555) becomes `MomentOccupied`. *(Staff review)* `UpdateAsync` writes only when the stored `Revision` is the one the correction was made from (`RevisionChanged` otherwise, also via the concurrency token). `VerifyAsync` is one conditional `UPDATE ... WHERE Revision = @checked` (`RevisionChanged` when it no longer matches); it does not claim the session row.

- `GameObservationRepository` *(staff review)* - `ListAsync` (oldest first), `GetByOperationAsync`, and `AddAsync`, which returns `OperationExists` when the unique `(GameSessionId, OperationId)` index rejects the insert (so concurrent retries store one row). No update or delete. *(Guided stretch review)* `AddAsync` runs in one transaction that first claims the game's session row (a no-op conditional `UPDATE`), so an observation cannot commit while a stretch review draft write is re-checking its evidence.

- `StretchReviewRepository` *(guided stretch review)* - `GetAsync` (by game and pair), `ListAsync` (most recently saved first), `CreateAsync` (returns `PairExists` when the unique pair index rejects the insert), and `UpdateAsync(draft, expectedVersion)`, one conditional `UPDATE ... WHERE Version = @expected` (`ExecuteUpdateAsync`) that returns `VersionChanged` when another save committed first. No delete. Both writes run in one transaction that first claims the game's session row and then both checkpoint rows of the pair (no-op conditional `UPDATE`s, held until commit), re-derives the evidence from the stored data (`StretchEvidence.ForPair`, reading through the sibling repositories on the same context), and writes only if its fingerprint is still the draft's: otherwise `EvidenceChanged`, `CheckpointMissing` (fewer than two checkpoint rows) or `GameNotFound`, with nothing written. An evidence change therefore commits either before the write (and is seen) or after it. The SQL Server negative controls showed the version predicate, the re-check, and both claims are required; claim the session row before the checkpoint rows (a checkpoint correction's order), or a correction and a draft insert deadlock.
- `GameSummaryRepository` *(post-game summary)* - `GetAsync` (by game), `CreateAsync` (`SummaryExists` when the unique index rejects the insert) and `UpdateAsync(summary, expectedVersion)`, one conditional `UPDATE ... WHERE Version = @expected` (`VersionChanged`). Both writes run in one transaction that claims **only the game's session row** (a no-op conditional `UPDATE`, held until commit), re-reads the game and its checkpoints, re-derives the evidence (`GameSummaryEvidence.For`), and writes only if its fingerprint is unchanged (`EvidenceChanged` otherwise). Checkpoint rows are not claimed: every supported writer of the evidence takes the session row first, and verification (the one that does not) is not evidence. The SQL Server negative controls showed the claim, the re-check and the version predicate are each required. With `READ_COMMITTED_SNAPSHOT` off, a save can wait for another game's open checkpoint correction and then completes. The waiting statement is `GameCheckpointRepository.ListAsync`, and it waits only when the optimizer scans `PK_GameCheckpoints`, which it does on a near-empty table (2 games). With 50 or 300 games it seeks `IX_GameCheckpoints_GameSessionId_Period_ClockRemainingSeconds` and does not wait. When the waiting read is the re-read inside the write transaction, that game's writers queue behind the save. See ADR-0011, "Waits and deadlocks".
- `CompetitionFeedMappingRepository` *(competition feeds)*: `ListAsync` (by country, competition, then newest season), `GetAsync`, `FindByKeyAsync`, `AddAsync`, and `UpdateAsync(mapping, expectedVersion)`.
  - `AddAsync` returns `DuplicateKey` when the unique index rejects the insert.
  - `UpdateAsync` is one conditional `UPDATE ... WHERE Version = @expected` (`ExecuteUpdateAsync`). It returns `VersionChanged` when nothing matched, and `DuplicateKey` when the unique index rejects the new key.
  - The bulk update surfaces the provider's exception unwrapped, so `DbExceptions.IsUniqueViolation(Exception)` also recognises a raw `SqlException`/`SqliteException`.
  - No delete.

### Migrations

- `20260220131412_InitialSqlServer` � creates the `Analyses` table and indexes
- `20260505154155_AddSeasonAndLocationToAnalysisRecord` � adds `Season` and `Location` columns to `Analyses`
- `20261120171329_AddGameSessions` - creates the `GameSessions` table and its indexes; `Analyses` is untouched
- `20261120191818_AddGameCheckpoints` - creates `GameCheckpoints` with its unique moment index, and adds `GameSessions.PeriodEndCaptureEnabled` (default `1` for existing games, hand-edited from the generated `false`) and `GameSessions.FormatLocked` (default `0`)
- `20261202190816_AddStaffReview` - adds `GameCheckpoints.Revision` (default `1` for existing checkpoints, hand-edited from the generated `0`), `VerifiedRevision`, and `VerifiedUtc` (nullable, so existing checkpoints read as not verified), and creates `GameObservations` (with a unique index on `GameSessionId, OperationId`)
- `20261202210211_AddStretchReviewDrafts` - creates `StretchReviewDrafts` with its unique pair index and the cascade FK to `GameSessions`; no existing table changes
- `20261204142552_AddGameSummaries` - creates `GameSummaries` with a unique index on `GameSessionId` and the cascade FK to `GameSessions`; no existing table changes
- `20261204181537_AddCompetitionFeedMappings` - creates `CompetitionFeedMappings` with its unique `(ProviderId, ExternalCompetitionId, Season)` index; no foreign keys, no existing table changes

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
