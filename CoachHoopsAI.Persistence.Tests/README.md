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
- `StaffReviewRepositoryTests` *(staff review, SQLite)*: revision 1 and not verified
  on save; a verification persists (UTC); a stale or foreign verification writes
  nothing; a correction after verification reads back `ChangedSinceVerified` and
  can be re-verified; a correction from a stale revision writes nothing (through
  the service: a `RevisionConflict`, then an explicit reapply on revision 2 saves
  revision 3); two differing observations coexist and survive a fresh context,
  oldest first; an observation retry returns the original, identical text under
  a new operation id is stored twice, the unique index rejects a second row for
  one game and operation id, and the same id in two games is allowed.
- `SqlServer/StaffReviewSqlServerTests` *(staff review, opt-in)*:
  - a correction in flight makes a verification of the old revision wait, then
    verify nothing
  - a verification committing between a correction's read and write leaves the
    checkpoint `ChangedSinceVerified`
  - 20 unforced verify-vs-correct races never leave the checkpoint `Verified`
  - 20 races of two corrections from revision 1: exactly one is saved, the other
    is a `RevisionConflict` with the winner's data (never replayed)
  - 20 races of two attempts of one observation submission: one row, both get it
  - the `AddStaffReview` migration on M4C data: revision 1, not verified, the
    acceptance comparison still works, and verify/observations work afterwards

  The three race tests run under both `READ_COMMITTED_SNAPSHOT` settings.
  `PauseInterceptor` gained a reader-executed hook, because SaveChanges runs its
  `UPDATE` as a reader (`OUTPUT 1`).
- `StretchReviewRepositoryTests` *(guided stretch review, SQLite)*: a saved draft
  round-trips with its evidence and answers, read in either pair order; the JSON
  stores enums by name; a second create for the pair is `PairExists`; an update
  writes only from the expected version and keeps `Id`/`CreatedUtc`; the list is
  most recently saved first; a draft outlives a deleted checkpoint and stays
  readable; a correction after a save shows as changed while the saved evidence
  stays as saved; deleting the game deletes its drafts.
- `SqlServer/StretchReviewSqlServerTests` *(guided stretch review, opt-in)*:
  - an update from version 1, paused after its checks while another save commits
    version 2, writes nothing and reports version 2
  - two first saves of one pair: the unique pair index keeps one draft, and the
    loser reports it
  - 10 rounds of unforced races (a first save against its own retry; two different
    saves from version 1): exactly one write each time, never two drafts, never a
    lost newer save
  - the `AddStretchReviewDrafts` migration on staff-review data leaves games,
    checkpoints and observations untouched, and a draft can then be saved and read

  The three race tests run under both `READ_COMMITTED_SNAPSHOT` settings. The
  negative control (the `Version` predicate removed from `UpdateAsync`) fails them.
  The two forced interleavings pause the first save at the start of its write
  transaction (`Transaction != null`): after the service's checks, before its claims.
- `SqlServer/StretchReviewEvidenceBoundarySqlServerTests` *(guided stretch review,
  opt-in)*: the save boundary. Each case commits one evidence change - a checkpoint
  correction, a verification, a new observation, a deleted checkpoint (raw `DELETE`,
  as the app has none), or a team rename - while a save is between the service's
  evidence check and its write, for a first save and for an update, under both
  `READ_COMMITTED_SNAPSHOT` settings:
  - the change commits first (the save paused before its write transaction): the
    save returns `EvidenceChanged` (`CheckpointMissing` for the deletion) and the
    draft is untouched (none created; version 1 unchanged);
  - the save goes first (paused just before its draft write, holding its claims): the
    change is seen **blocked on a lock** in `sys.dm_exec_requests` (not just slow);
    after release the save succeeds with the reviewed evidence, the change then
    commits, and the reopened draft reports `Changed` (`CheckpointMissing`).

  All 20 cases failed before the fix. Negative controls: without the evidence
  re-check 8 fail; without the checkpoint-row claim 3; without the session-row claim
  5 (one a deadlock with the correction). Removing only the observation writer's own
  claim fails none - the insert's foreign-key check already locks the session row.

  Counting: the SQL Server tests are 19 test methods (4 facts, 13 theories with 2 rows
  each, and 2 theories with 10 rows each), so 50 cases when they run. When skipped,
  xUnit reports each theory once, which is why this project shows "49 passed, 19
  skipped" without SQL Server and "99 passed" with it. Both runs contain the same
  tests.
- `Repositories/CompetitionFeedMappingRepositoryTests` *(competition feeds, SQLite)*:
  - a round trip that keeps a null season;
  - the unique (provider, external id, season) index, with "no season" as one value;
  - the version-conditional update, and a duplicate key on update writing nothing;
  - list order;
  - the service on the real model recognising a retried add and a duplicate.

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
test, failing all 12 (then) SQL Server cases at once. The longer timeout absorbs the slow login, and
`NeverBlock` keeps one failure from cascading.

All `SqlServer/` test classes are in one xUnit collection (`SqlServerCollection`),
so they run one class at a time; the SQLite tests still run in parallel with
them. With the classes in parallel, about half of the full runs failed with a 30-second
timeout in one test, a different test each time: in a race test, or in database
creation, migration, or drop. A server-side monitor of one such failure showed
the blocked request waiting on the paused writer's lock as intended. After its
release, though, the writer's session sat idle with its transaction open for the
full 30 seconds. The server showed no other blocking and no long I/O wait. With
the classes run one at a time, every run passed. Parallel SQL Server classes are
the **observed trigger**. Why the released writer stalled is still **unknown**.
One hypothesis, not confirmed, is the process-wide `SqlConnection.ClearAllPools()`
in `SqlServerTestDatabase.DisposeAsync`, which also reaches other classes' pools.
This does not reduce the
concurrency inside a race test: its simultaneous requests (`Task.Run`,
`PauseInterceptor`) still run concurrently. Keep new SQL Server test classes in
the collection (`[Collection(SqlServerCollection.Name)]`).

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
