# CoachHoopsAI.Persistence.Tests

## Purpose

Tests for `CoachHoopsAI.Persistence`: the game-session (M4A) and game-checkpoint
(M4B) repositories, their EF Core mapping, and, against a real SQL Server
(opt-in), the checkpoint concurrency guarantees and the M4B migration.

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
  - unknown ids: get returns `null`, update returns `NotFound`
  - *(M4B)* `PeriodEndCaptureEnabled` defaults to on and round-trips the opt-out;
    an update whose format-lock check saw an unlocked game conflicts once a
    checkpoint has locked it, while an update checked against the locked game
    saves metadata and keeps the lock
- `GameCheckpointRepository` *(M4B)*:
  - score-only checkpoints round-trip with unknown stats; partial stats keep a
    known `0` distinct from unknown (`null`)
  - the first checkpoint locks the session's format
  - a write validated against an outdated format writes nothing and leaves the
    format unlocked (`FormatChanged`); a format-name-only difference is not a
    format change
  - the unique index rejects a second checkpoint at the same moment of a game
    (also when a correction moves onto it); the same moment in another game is
    fine
  - game order, with end of Q2 kept distinct from start of Q3
  - a correction keeps `Source` and `CreatedUtc` and sets `CorrectedUtc`
  - `Source` is stored by name
- `SqlServer/CheckpointConcurrencySqlServerTests` *(M4B, opt-in)*:
  - a format edit arriving while the first checkpoint is mid-transaction waits
    for it, then is rejected
  - a format edit committing after a checkpoint was validated stops that
    checkpoint from committing under the old format: it is re-validated and
    rejected
  - a first checkpoint committing between a format edit's read and write makes
    the edit fail its lock check: a format change is rejected, and a
    metadata-only edit is retried and saved
  - 25 unforced races, each of which must end in one of the two consistent
    outcomes
  - two concurrent saves of one moment produce exactly one row: the other request
    is a safe retry (same data) or a conflict (different data)
  - the `AddGameCheckpoints` migration gives existing games period-end capture
    and an unlocked format

  The race tests run with `READ_COMMITTED_SNAPSHOT` both off (SQL Server's
  default) and on (as in the development database).

  Counting: these are 7 test methods (2 facts and 5 theories with 2 rows each),
  so 12 cases when they run. When skipped, xUnit reports each theory once, which
  is why this project shows "28 passed, 7 skipped" without SQL Server and "40
  passed" with it. Both runs contain the same tests.

## Testing boundary

The repository tests use an **in-memory SQLite** database (`DataSource=:memory:`,
one open connection per test class instance), with the schema from
`Database.EnsureCreated()`. Each read uses a fresh `DbContext`, so values really
round-trip through the database instead of coming from the change tracker.

The `SqlServer/` tests need a real SQL Server and are **skipped** unless
`COACHHOOPSAI_TEST_SQLSERVER` holds a server connection string. Each test
creates its own database (`CoachHoopsAI_Test_<guid>`), applies the real
migrations, and drops it at the end. It never touches any other database. Each
simulated request gets its own `DbContext`. `PauseInterceptor` (an EF Core
command interceptor) pauses one real repository command so a test can force a
particular interleaving. No HTTP or mocking framework is involved.

The harness connects with a 60-second connect timeout and
`PoolBlockingPeriod.NeverBlock`; the app's own settings are unaffected. On the
development server a login to `master` occasionally took about 15 seconds while
other test hosts started, just over SqlClient's default 15-second connect timeout.
The pool's blocking period then rethrew that one cached error to every following
test, failing all 12 cases at once. The longer timeout absorbs the slow login, and
`NeverBlock` keeps one failure from cascading.

`Microsoft.EntityFrameworkCore.Sqlite` and `Microsoft.Data.SqlClient` come
transitively from `CoachHoopsAI.Persistence`.

## Running

```
dotnet test CoachHoopsAI.Persistence.Tests
```

Including the SQL Server tests (PowerShell):

```
$env:COACHHOOPSAI_TEST_SQLSERVER = "Server=localhost;Trusted_Connection=True;TrustServerCertificate=True"
dotnet test CoachHoopsAI.Persistence.Tests
```
