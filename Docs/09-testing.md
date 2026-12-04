# Testing

## Test projects

| Project | Tests what | Boundary |
|---|---|---|
| `CoachHoopsAI.Domain.Tests` | `StatRulesEngine` rules and boundaries, `GameFormat`/`GameTiming`, `CalculatedMetricsCalculator`, `GameCalculatedMetricsCalculator`, the stretch review pair, answers, evidence, and fingerprint, the game summary evidence, writer, change list, and verification-against-revision, and the competition feed identifier rules | Unit - pure domain logic, no fakes needed |
| `CoachHoopsAI.Application.Tests` | `GameAnalysisService` orchestration, `GameDiagnosticsCalculator`, and the game-session, checkpoint (M4B), game-review (M4C), staff review, stretch review save/resume, game summary, and competition feed mapping services | Unit - rules engine, LLM client, and profile provider replaced with hand-written fakes |
| `CoachHoopsAI.Api.Tests` | Request/response mapping (`AnalyzeGameMappings`, game-session, checkpoint, and review mappings), FluentValidation validators, and (M4B/M4C, staff review, stretch reviews, game summary, competition feeds) how the controllers map service outcomes to status codes and conflict bodies, plus owner access (the owner-key check, the authentication handler on a bare `HttpContext`, and which controllers require the owner policy) | Unit - validators, mappings, and controller actions called directly with hand-written fake services; no HTTP server, except one host test that starts the built API as a child process (owner-route error responses) |
| `CoachHoopsAI.Infrastructure.Tests` | The internal-identifier leak filter in `OpenAiSuggestionClientHttp`, the competition feed provider catalog and its configuration validator, and `BallDontLieClient` | Boundary - exercises the real clients' public methods against a fake `HttpMessageHandler`; **does not call the real OpenAI or BALLDONTLIE API** |
| `CoachHoopsAI.Persistence.Tests` | `GameSessionRepository`, `GameCheckpointRepository`, and their EF Core mapping (M4A/M4B), observations, stretch review drafts, game summaries, and competition feed mappings; opt-in SQL Server tests for checkpoint, verification, draft-save, and summary-save concurrency and the migrations on existing data | Persistence-boundary - the real `CoachHoopsAIDbContext` against an **in-memory SQLite** database (no migrations executed); the opt-in `SqlServer/` tests run the real migrations on a throwaway SQL Server database |

Each project's own README documents what it currently covers in more detail.

## Current total

739 test cases across the five projects (Domain 255 + Application 117 + Api 253 +
Infrastructure 15 + Persistence 99), all passing as of 2026-12-02 (stretch review
save boundary) with SQL Server enabled.

Without `COACHHOOPSAI_TEST_SQLSERVER`, the runner reports **689 passed and 19
skipped** (Persistence: 49 passed, 19 skipped, total 68). That is the same set of
tests counted differently, not a smaller set. The 19 skipped entries are the 19
opt-in SQL Server test *methods*: 4 `[SqlServerFact]`s, 13 `[SqlServerTheory]`s
with 2 data rows each, and 2 with 10 rows each (the stretch review save-boundary
tests). When a theory is skipped, xUnit reports it once and never expands its rows,
but when it runs, each row is its own test case. So the SQL Server tests are
4 + 13 x 2 + 2 x 10 = 50 cases, and 689 + 50 = 739. The skipped run's total (708)
is 31 lower only because of the collapsed theory rows. The other four projects report the same counts either way. This number will drift as tests are added - treat it as a snapshot,
not a target.

### Post-game summary (2026-12-04): observed results and projected totals

The post-game summary added 86 test cases: Domain 31, Application 14, Api 13, and
Persistence 28. The Persistence cases are 6 SQLite cases plus 22 SQL Server cases
from 7 methods (2 theories with 6 rows, 5 with 2 rows). The solution was **not** run
for this change, so the two kinds of numbers below must not be mixed.

**Observed** (these runs, all passing, 0 failed):

| Run | Result |
|---|---|
| `CoachHoopsAI.Domain.Tests --filter FullyQualifiedName~GameSummaries` | 31 passed |
| `CoachHoopsAI.Application.Tests --filter FullyQualifiedName~GameSummaryService` | 14 passed |
| `CoachHoopsAI.Api.Tests --filter FullyQualifiedName~GameSummaries` | 13 passed |
| `CoachHoopsAI.Persistence.Tests --filter FullyQualifiedName~GameSummary`, SQL Server enabled | 28 passed |
| `CoachHoopsAI.Persistence.Tests` (whole project), SQL Server **not** enabled | 55 passed, 26 skipped |

**Projected** (arithmetic only, not run): the 2026-12-02 totals above plus the new
cases.

| Run | Projected result |
|---|---|
| Solution with SQL Server | 825 (Domain 286, Application 131, Api 266, Infrastructure 15, Persistence 127) |
| Solution without SQL Server | 753 passed + 26 skipped |
| Whole Domain, Application, Api projects | not run since 2026-12-02 |

The 26 skipped Persistence entries are 26 SQL Server methods: the previous 19 plus
the 7 new ones. Run `dotnet test CoachHoopsAI.sln` to replace the projected figures
with observed ones.

### Competition feeds (2026-12-04): observed results and projected totals

The first Competition Feeds slice (ADR-0012) added 98 test cases: Domain 21,
Application 18, Api 44 (45 with the review's regression test, below), Infrastructure 9, and Persistence 6 (SQLite only, no SQL Server
tests). The solution was **not** run for this change either.

**Observed** (these runs, all passing, 0 failed):

| Run | Result |
|---|---|
| `CoachHoopsAI.Domain.Tests --filter FullyQualifiedName~CompetitionFeedRulesTests` | 21 passed |
| `CoachHoopsAI.Application.Tests --filter FullyQualifiedName~CompetitionFeed` | 18 passed |
| `CoachHoopsAI.Api.Tests --filter "FullyQualifiedName~OwnerAccessTests\|FullyQualifiedName~OwnerCompetitionFeedsControllerTests\|FullyQualifiedName~CompetitionFeedValidatorTests"` | 44 passed |
| `CoachHoopsAI.Infrastructure.Tests --filter FullyQualifiedName~ConfiguredFeedProviderCatalogTests` | 9 passed |
| `CoachHoopsAI.Persistence.Tests --filter FullyQualifiedName~CompetitionFeedMappingRepositoryTests` | 6 passed |

**Projected** (arithmetic only, not run): the post-game summary projection above plus
the new cases.

| Run | Projected result |
|---|---|
| Solution with SQL Server | 924 (Domain 307, Application 149, Api 311, Infrastructure 24, Persistence 133) |
| Solution without SQL Server | 852 passed + 26 skipped |

The owner page was checked in a browser against a throwaway SQL Server database. That
check is not part of these counts.

**Review regression test (2026-12-04).** `CoachHoopsAI.Api.Tests/Host/OwnerRouteErrorResponseTests`
is the only Api test that starts the API. It runs the built API as a child process in
Development, needs no database, and takes about 10 seconds; see the Api.Tests README.

| Run | Result |
|---|---|
| `CoachHoopsAI.Api.Tests --filter FullyQualifiedName~OwnerRouteErrorResponseTests` | 1 passed. With the owner exception handler removed from `Program.cs` (negative control): 1 failed |
| `CoachHoopsAI.Api.Tests --filter "FullyQualifiedName~OwnerRouteErrorResponseTests\|FullyQualifiedName~OwnerAccessTests\|FullyQualifiedName~OwnerCompetitionFeedsControllerTests"` | 25 passed |

### BALLDONTLIE fixture preview (2026-12-04): observed results and projected totals

The fixture preview (ADR-0013) added 64 test cases: Domain 6, Application 8, Api 19, and
Infrastructure 31 (`BallDontLieClientTests` plus new catalog and validator cases). No
Persistence change. The solution was **not** run for this change.

**Observed** (these runs, all passing, 0 failed):

| Run | Result |
|---|---|
| `CoachHoopsAI.Domain.Tests --filter FullyQualifiedName~CompetitionFeedRulesTests` | 27 passed |
| `CoachHoopsAI.Application.Tests --filter FullyQualifiedName~CompetitionFeed` | 26 passed |
| `CoachHoopsAI.Api.Tests --filter "FullyQualifiedName~OwnerCompetitionFeedsControllerTests\|FullyQualifiedName~OwnerAccessTests\|FullyQualifiedName~CompetitionFeedValidatorTests\|FullyQualifiedName~OwnerRouteErrorResponseTests"` | 64 passed |
| `CoachHoopsAI.Infrastructure.Tests --filter "FullyQualifiedName~BallDontLieClientTests\|FullyQualifiedName~ConfiguredFeedProviderCatalogTests"` | 40 passed |

**Projected** (arithmetic only, not run): the Competition Feeds projection above, plus
the review's regression test and these 64 cases.

| Run | Projected result |
|---|---|
| Solution with SQL Server | 989 (Domain 313, Application 157, Api 331, Infrastructure 55, Persistence 133) |
| Solution without SQL Server | 917 passed + 26 skipped |

No test calls the real BALLDONTLIE API. The preview was checked in a browser against a
loopback stand-in for BALLDONTLIE and a throwaway SQL Server database. It confirmed:

- requests 20 s apart, and a 30 s pause after a `429` with `Retry-After: 30`;
- no request after Final, or after **Stop following**;
- the last refresh time kept during the `429`;
- no key in the page, browser storage, cookies, or logs.

That check is not part of these counts.

## Unit vs. API-boundary vs. infrastructure-boundary

- **Unit** (`Domain.Tests`, `Application.Tests`, most of `Api.Tests`): exercises
  a class or method directly, with any collaborators replaced by hand-written
  fakes where needed. No process boundary is crossed.
- **Infrastructure-boundary** (`Infrastructure.Tests`): exercises a real class
  (`OpenAiSuggestionClientHttp`) through its actual HTTP call path, but with the
  transport (`HttpMessageHandler`) faked out, so the test verifies the client's
  real request-building and response-parsing logic without depending on network
  access or a real API key.
- **Persistence-boundary** (`Persistence.Tests`): exercises the real EF Core
  model and repository against an in-memory SQLite database created with
  `EnsureCreated` from the model. This checks the mapping (string-stored enums,
  `DateOnly`, the officials JSON column, update semantics) without SQL Server.
  It does **not** run the SQL Server migrations - those are generated and
  applied with `dotnet ef` (see `CoachHoopsAI.Persistence/README.md`).
- **SQL Server (opt-in, `Persistence.Tests/SqlServer/`)**: each test creates its
  own throwaway database (`CoachHoopsAI_Test_<guid>`), applies the real
  migrations, and drops it afterwards. These tests check what SQLite cannot:
  - the race between a game's first checkpoint and a format edit, with each
    interleaving forced by pausing a real repository command (`PauseInterceptor`)
    and 25 unforced races, all run with `READ_COMMITTED_SNAPSHOT` both off and on;
  - concurrent saves of one moment, decided by the unique index;
  - the `AddGameCheckpoints` migration on a database with existing M4A games;
  - *(staff review)* a checkpoint verification racing a correction of the same
    row - forced both ways and 20 unforced races, under both RCSI settings - so
    a correction can never leave a stale verification looking current;
  - the `AddStaffReview` migration on a database with existing M4C checkpoints
    (revision 1, not verified, and still reviewable and comparable).

  They run only when `COACHHOOPSAI_TEST_SQLSERVER` holds a server connection
  string, and are skipped otherwise. The harness uses a 60-second connect timeout and
  `PoolBlockingPeriod.NeverBlock` (see `CoachHoopsAI.Persistence.Tests/README.md`),
  so one slow login on a busy development server cannot fail the whole class.
  The SQL Server test classes share one xUnit collection (`SqlServerCollection`)
  and run one class at a time. In parallel, about half of the full runs hit a
  30-second timeout in one test. Parallel classes are the observed trigger; the
  underlying cause is still unknown. Each race test still runs its requests
  concurrently. See the project README for what was observed.
- There is currently no true API-boundary layer (no `WebApplicationFactory` /
  in-memory server tests exercising controllers over HTTP).

## Regression JSON samples vs. automated tests

`Docs/samples/` predates the automated test projects and serves a different
purpose: manually POSTing a sample payload to a running `CoachHoopsAI.Api` and
comparing the response against documented expectations (see
`Docs/samples/README.md`). It is not run by `dotnet test` and is not a
substitute for the automated suites above - it remains useful for exercising
the full stack (validation, rules engine, persistence, real or fake AI client)
end-to-end in a way the current unit tests don't.

## Running tests

All projects:

```
dotnet test CoachHoopsAI.sln
```

A single project:

```
dotnet test CoachHoopsAI.Domain.Tests
dotnet test CoachHoopsAI.Application.Tests
dotnet test CoachHoopsAI.Api.Tests
dotnet test CoachHoopsAI.Infrastructure.Tests
dotnet test CoachHoopsAI.Persistence.Tests
```

With the opt-in SQL Server tests (PowerShell; never point it at a database you
care about - the tests create and drop their own):

```
$env:COACHHOOPSAI_TEST_SQLSERVER = "Server=localhost;Trusted_Connection=True;TrustServerCertificate=True"
dotnet test CoachHoopsAI.Persistence.Tests
```
