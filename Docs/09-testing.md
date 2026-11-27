# Testing

## Test projects

| Project | Tests what | Boundary |
|---|---|---|
| `CoachHoopsAI.Domain.Tests` | `StatRulesEngine` rules and boundaries, `GameFormat`/`GameTiming`, `CalculatedMetricsCalculator`, `GameCalculatedMetricsCalculator` | Unit - pure domain logic, no fakes needed |
| `CoachHoopsAI.Application.Tests` | `GameAnalysisService` orchestration, `GameDiagnosticsCalculator`, and the game-session, checkpoint (M4B), and game-review (M4C) services | Unit - rules engine, LLM client, and profile provider replaced with hand-written fakes |
| `CoachHoopsAI.Api.Tests` | Request/response mapping (`AnalyzeGameMappings`, game-session, checkpoint, and review mappings), FluentValidation validators, and (M4B/M4C) how the game-session, checkpoint, and review controllers map service outcomes to status codes | Unit - validators, mappings, and controller actions called directly with hand-written fake services; no HTTP server |
| `CoachHoopsAI.Infrastructure.Tests` | The internal-identifier leak filter in `OpenAiSuggestionClientHttp` | Boundary - exercises the real client's public method against a fake `HttpMessageHandler`; **does not call the real OpenAI API** |
| `CoachHoopsAI.Persistence.Tests` | `GameSessionRepository`, `GameCheckpointRepository`, and their EF Core mapping (M4A/M4B); opt-in SQL Server tests for checkpoint concurrency and the M4B migration | Persistence-boundary - the real `CoachHoopsAIDbContext` against an **in-memory SQLite** database (no migrations executed); the opt-in `SqlServer/` tests run the real migrations on a throwaway SQL Server database |

Each project's own README documents what it currently covers in more detail.

## Current total

549 test cases across the five projects (Domain 229 + Application 65 + Api 200 +
Infrastructure 15 + Persistence 40), all passing as of 2026-11-27 (M4C) with
SQL Server enabled.

Without `COACHHOOPSAI_TEST_SQLSERVER`, the runner reports **537 passed and 7
skipped** (Persistence: 28 passed, 7 skipped, total 35). That is the same set of
tests counted differently, not a smaller set. The 7 skipped entries are the 7
opt-in SQL Server test *methods*: 2 `[SqlServerFact]`s and 5
`[SqlServerTheory]`s with 2 data rows each. When a theory is skipped, xUnit
reports it once and never expands its rows, but when it runs, each row is its own
test case. So the SQL Server tests are 2 + 5 x 2 = 12 cases, and 537 + 12 = 549.
The skipped run's total (544) is 5 lower only because of the 5 collapsed
theories. The other four projects report the same counts either way. This number will drift as tests are added - treat it as a snapshot,
not a target.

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
  - the `AddGameCheckpoints` migration on a database with existing M4A games.

  They run only when `COACHHOOPSAI_TEST_SQLSERVER` holds a server connection
  string, and are skipped otherwise. The harness uses a 60-second connect timeout and
  `PoolBlockingPeriod.NeverBlock` (see `CoachHoopsAI.Persistence.Tests/README.md`),
  so one slow login on a busy development server cannot fail the whole class.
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
