# CoachHoopsAI Documentation

Index of the documentation in this folder. This page only links to and briefly
describes each document — see the linked pages themselves for actual content.

## Reading order

1. [00-overview.md](00-overview.md)
2. [01-architecture.md](01-architecture.md)
3. [02-api-contracts.md](02-api-contracts.md)
4. [03-domain-and-rules.md](03-domain-and-rules.md)
5. [04-rules-profiles.md](04-rules-profiles.md)
6. [05-diagnostics.md](05-diagnostics.md)
7. [06-validation.md](06-validation.md)
8. [08-ai-integration.md](08-ai-integration.md)
9. [09-testing.md](09-testing.md)
10. [samples/README.md](samples/README.md)
11. ADRs: [0001](ADR-0001-layered-architecture.md), [0002](ADR-0002-deterministic-rules-first.md), [0003](ADR-0003-configurable-rules-profiles.md), [0004](ADR-0004-game-format-timing-and-raw-stats.md), [0005](ADR-0005-game-sessions.md), [0006](ADR-0006-game-checkpoints.md), [0007](ADR-0007-game-review.md), [0008](ADR-0008-staff-review.md), [0009](ADR-0009-guided-stretch-review.md), [0010](ADR-0010-stretch-review-save-resume.md), [0011](ADR-0011-post-game-summary.md), [0012](ADR-0012-competition-feed-mappings.md)
12. Historical version snapshots: [v1-app-basics.md](v1-app-basics.md), [v2-ai-integration(current).md](v2-ai-integration(current).md), [v3-admin-ui.md](v3-admin-ui.md)

## Every document

| Document | Description |
|---|---|
| [00-overview.md](00-overview.md) | Project pitch and phase list |
| [01-architecture.md](01-architecture.md) | Layer-by-layer responsibility summary |
| [02-api-contracts.md](02-api-contracts.md) | `POST /api/game-analysis` request/response fields, analysis history, `/api/game-sessions`, game checkpoints, game review, staff review (verification, observations), saved stretch reviews, the game summary, and the owner competition feeds |
| [03-domain-and-rules.md](03-domain-and-rules.md) | Domain concepts and the rules engine |
| [04-rules-profiles.md](04-rules-profiles.md) | Rules Profiles rationale and mechanics |
| [05-diagnostics.md](05-diagnostics.md) | `GameDiagnostics` fields and purpose |
| [06-validation.md](06-validation.md) | Validation approach and technology |
| [08-ai-integration.md](08-ai-integration.md) | LLM architecture, prompt inputs/outputs, reliability |
| [09-testing.md](09-testing.md) | Test projects, current total, unit/boundary distinction, how to run |
| [samples/README.md](samples/README.md) | Regression sample payloads: purpose and per-file expectations |
| [ADR-0001-layered-architecture.md](ADR-0001-layered-architecture.md) | Decision record: layered architecture |
| [ADR-0002-deterministic-rules-first.md](ADR-0002-deterministic-rules-first.md) | Decision record: rules before AI |
| [ADR-0003-configurable-rules-profiles.md](ADR-0003-configurable-rules-profiles.md) | Decision record: externalized thresholds |
| [ADR-0004-game-format-timing-and-raw-stats.md](ADR-0004-game-format-timing-and-raw-stats.md) | Decision record: GameFormat/GameTiming, raw TeamStats, LegacyPercentageBridge |
| [ADR-0005-game-sessions.md](ADR-0005-game-sessions.md) | Decision record: game sessions (M4A) - stable Id, explicit My-team side, three-state neutral site |
| [ADR-0006-game-checkpoints.md](ADR-0006-game-checkpoints.md) | Decision record: game checkpoints (M4B) - one per moment, safe retries, period-end capture, race-safe format lock |
| [ADR-0007-game-review.md](ADR-0007-game-review.md) | Decision record: game review (M4C) - Domain-computed timeline and checkpoint comparison, decreasing-score review, interval box score with unknowns kept unknown |
| [ADR-0008-staff-review.md](ADR-0008-staff-review.md) | Decision record: staff review (after M4C) - per-revision checkpoint verification that corrections cannot leave looking current, append-only self-attributed observations, and the open staff-identity decision |
| [ADR-0009-guided-stretch-review.md](ADR-0009-guided-stretch-review.md) | Decision record: the first guided post-game review - predefined questions about one compared stretch and a deterministic draft that is withdrawn when the stretch's data changes (saving: ADR-0010) |
| [ADR-0010-stretch-review-save-resume.md](ADR-0010-stretch-review-save-resume.md) | Decision record: saving and resuming a guided stretch review - one shared draft per game and pair, server-derived evidence kept with it, explicit refresh, and saves checked against both the reviewed evidence and the saved version (retry-safe) |
| [ADR-0011-post-game-summary.md](ADR-0011-post-game-summary.md) | Decision record: the first post-game summary - written on the server with fixed rules from the review calculations, one saved summary per game, revision-exact staleness with a change note, verification shown against the revision used and kept out of the text, and the session-row save boundary |
| [ADR-0012-competition-feed-mappings.md](ADR-0012-competition-feed-mappings.md) | Decision record: the first Competition Feeds slice - owner-managed mappings holding identifiers only, providers and endpoints kept in server configuration, Enabled kept apart from provider connection status, interim owner-key access, and what is needed to connect the first provider |
| [ADR-0013-balldontlie-fixture-preview.md](ADR-0013-balldontlie-fixture-preview.md) | Decision record: the first provider integration - a read-only BALLDONTLIE fixture preview for owners, the key kept on the server, configuration-derived connection status, 20-second polling that stops at final, 429 handled by a per-provider pause, and checkpoints kept manual |
| [v1-app-basics.md](v1-app-basics.md) | Historical snapshot: V1 feature checklist |
| [v2-ai-integration(current).md](v2-ai-integration(current).md) | Historical snapshot: V2 feature checklist |
| [v3-admin-ui.md](v3-admin-ui.md) | Historical snapshot: V3 Admin UI feature checklist |

## Project READMEs

| Project | README |
|---|---|
| CoachHoopsAI.Api | [../CoachHoopsAI.Api/README.md](../CoachHoopsAI.Api/README.md) |
| CoachHoopsAI.Application | [../CoachHoopsAI.Application/README.md](../CoachHoopsAI.Application/README.md) |
| CoachHoopsAI.Domain | [../CoachHoopsAI.Domain/README.md](../CoachHoopsAI.Domain/README.md) |
| CoachHoopsAI.Infrastructure | [../CoachHoopsAI.Infrastructure/README.md](../CoachHoopsAI.Infrastructure/README.md) |
| CoachHoopsAI.Persistence | [../CoachHoopsAI.Persistence/README.md](../CoachHoopsAI.Persistence/README.md) |
| CoachHoopsAI.Admin | [../CoachHoopsAI.Admin/README.md](../CoachHoopsAI.Admin/README.md) |

## Test project READMEs

See [09-testing.md](09-testing.md) for the testing overview.

| Project | README |
|---|---|
| CoachHoopsAI.Domain.Tests | [../CoachHoopsAI.Domain.Tests/README.md](../CoachHoopsAI.Domain.Tests/README.md) |
| CoachHoopsAI.Application.Tests | [../CoachHoopsAI.Application.Tests/README.md](../CoachHoopsAI.Application.Tests/README.md) |
| CoachHoopsAI.Api.Tests | [../CoachHoopsAI.Api.Tests/README.md](../CoachHoopsAI.Api.Tests/README.md) |
| CoachHoopsAI.Infrastructure.Tests | [../CoachHoopsAI.Infrastructure.Tests/README.md](../CoachHoopsAI.Infrastructure.Tests/README.md) |
| CoachHoopsAI.Persistence.Tests | [../CoachHoopsAI.Persistence.Tests/README.md](../CoachHoopsAI.Persistence.Tests/README.md) |
