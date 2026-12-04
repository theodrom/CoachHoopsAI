# CoachHoopsAI.Application

## Purpose

This project contains application-level orchestration and use cases.

It coordinates rule evaluation, diagnostics calculation, rules profile resolution, and AI suggestion generation without depending on HTTP or infrastructure details.

---

## Responsibilities

- Define application use cases
- Resolve rules profiles based on level and overrides
- Orchestrate rule evaluation
- Calculate diagnostics
- Define application models
- Expose interfaces for infrastructure implementations
- Orchestrate persistence of analysis history (V2.1)

---

## Key Components

### Services

- GameAnalysisService
- AnalysisHistoryService *(V2.1)* — runs analysis then persists an immutable `AnalysisRecord`, stamping `RulesetVersion`/`PromptVersion`, copying `Season`/`Location` from the request metadata (`null` when not supplied), and setting `AiModel` from the model identifier reported by the `ILlmSuggestionClient` that produced the suggestions

- GameSessionService *(M4A)* - creates game sessions (a new `Guid` on every create, even for the same teams and date), gets and lists them, and updates them by replacing the details while keeping `Id`/`CreatedUtc` and stamping `UpdatedUtc`. Validation happens at the API boundary. *(M4B)* It enforces the format lock: an update that changes the time structure of a locked game returns `FormatLocked`. When the repository reports a `Conflict` (a first checkpoint locked the game in between), it re-reads and re-checks the rule.

- GameReviewService *(M4C)* - read-only. It loads a game and its checkpoints and hands them to the Domain `GameReviewCalculator` for the timeline and the comparison of two checkpoints. It rejects the same checkpoint twice and treats a checkpoint of another game as not found. It writes nothing.

- GameCheckpointService *(M4B)* - lists checkpoints in game order, saves new ones, and corrects existing ones.
  - It validates the period and clock against the session's stored `GameFormat` (`CheckpointRules.ValidateTiming`).
  - It applies the period-end rules: capture must be enabled and the clock at 0:00.
  - An equal entry at an occupied moment is `AlreadySaved`, a different one `MomentOccupied`.
  - It passes the validated format to the repository and re-validates when the repository reports `FormatChanged`.
  - *(Staff review)* A correction that changes the entry becomes the next revision (`GameCheckpoint.Corrected`), so an earlier verification is no longer current. `CorrectAsync(session, checkpoint, revision, entry)` corrects only from the revision the coach opened: if the checkpoint is at another revision it writes nothing and returns `RevisionConflict` with the current checkpoint (or `Unchanged` when the current data already equals the entry). A `RevisionChanged` write (another correction committed first) is re-read and reported the same way - a stale correction is never replayed. `VerifyAsync(session, checkpoint, revision)` verifies only that revision while it is current: `Verified`, `AlreadyVerified`, or `RevisionChanged` with the current checkpoint. Separate from period-end confirmation.

- GameObservationService *(staff review)* - lists a game's observations oldest first and appends new ones (trimmed author and text, new `Id`, `CreatedUtc`). Never edits existing ones. `AddAsync(session, operationId, author, text)` is retry-safe: `Added`; `AlreadyAdded` with the original when the `operationId` is already stored with the same content (also when a concurrent attempt wins the unique index); `OperationIdReused` with the existing one for different content; `SessionNotFound`.

- StretchReviewService *(guided stretch review, save and resume)* - one shared draft per game and pair (`StretchPair` normalizes the order). It derives the evidence itself, from the stored game, the two checkpoints (via `GameReviewCalculator.Compare`) and the game's observations (`StretchEvidence.Create`); the client only names the evidence it reviewed, by fingerprint. `GetPairAsync` returns the saved draft (also when a checkpoint is gone) and the current evidence; `ListAsync` gives each draft's `StretchEvidenceStatus` (`Current`/`Changed`/`CheckpointMissing`). `SaveAsync` writes nothing unless all checks pass, in order: a retry (same `OperationId` as the stored version: `AlreadySaved`, or `OperationIdReused` for other content), the version (`DraftConflict` with the stored draft), the checkpoints (`CheckpointMissing`), and the evidence fingerprint (`EvidenceChanged` with the current evidence). Then `Created` (version 1) or `Updated` (version + 1). The repository write makes the evidence check again while it holds the rows the evidence comes from (see `IStretchReviewRepository`); if it reports `EvidenceChanged`/`CheckpointMissing`, the service re-reads and reports in the same order as its own checks (a draft saved meanwhile first, then `EvidenceChanged`/`CheckpointMissing` with the current evidence). A lost write race (`PairExists`/`VersionChanged`) is re-read: a retry of the same save, or a `DraftConflict` - never an overwrite.

- GameSummaryService *(post-game summary)* - one saved summary per game, written from the stored checkpoints (`GameSummaryEvidence.For`, `GameSummaryWriter.Write`); nothing but the operation id and expected version comes from the client. `GetAsync` returns the saved summary, its status (`None`/`UpToDate`/`DataChanged`), the changes since it was saved, and the current verification against the revisions it used. `SaveAsync(game, operationId, expectedVersion)` checks, in order: a retry (`AlreadySaved`), the version (`SummaryConflict`), a checkpoint exists (`NoCheckpoints`), and the fingerprint (`Unchanged` - nothing written, the version and its change note stay). Then `Created` or `Updated` (with a change note). If the repository's in-transaction re-check reports `EvidenceChanged`, it starts again from the new data, up to `MaxSaveAttempts` (3) times, then `EvidenceKeptChanging`. A lost write race is re-read: a retry of the same save, or a `SummaryConflict`.

- CompetitionFeedMappingService *(Competition feeds, owner back office; ADR-0012)* manages competition feed mappings. Owner access is enforced by the API before it is called. The service never contacts a provider.
  - It trims the input and checks the provider against the server's configuration (`ICompetitionFeedProviderCatalog`). An unconfigured provider is `ProviderNotConfigured`.
  - `CreateAsync` returns `Created` (version 1). An identical repeat of an existing mapping is `Unchanged` (a retry). The same provider, external id and season with other content is `DuplicateMapping`, naming the stored mapping; this also covers a lost race.
  - `UpdateAsync` and `SetEnabledAsync` write only from the version the owner opened. Otherwise they return `VersionConflict` with the stored mapping, and a lost write race is re-read and reported the same way, never replayed.
  - A change that changes nothing is `Unchanged`. Disabling is always allowed; enabling needs a configured provider.
  - `ConnectionStatusOf` gives the provider's side, separately from a mapping's `Enabled`.

- CompetitionFeedPreviewService *(fixture preview; ADR-0013)* reads fixtures through a mapping's provider, read-only. It resolves the mapping, then the provider in the catalog, then the `IFeedFixtureClient` for the provider's integration. `MappingNotFound`, `ProviderNotConfigured`, `NoIntegration` and `CredentialsMissing` are returned before any provider request. The client's answer becomes `Ok` (stamped with `RetrievedUtc`), `CompetitionNotSupported`, `FixtureNotFound`, `RateLimited` (with the wait), `ProviderRejectedKey` or `ProviderUnavailable`. The mapping need not be enabled. Nothing is stored.

### Rules

- IRulesProfileProvider
- RulesProfileProvider
- RulesProfilesOptions

### Models

- GameAnalysisInput - also carries `GameFormat`/`GameTiming` as pass-through facts (not yet consumed by rule evaluation, diagnostics, or the AI prompt)
- GameAnalysisResult
- GameDiagnostics
- GameMetadata
- AnalysisRecord *(V2.1)*
- AnalysisRecordListItem *(V2.1)*
- AnalysisSearchQuery *(V2.1)*
- PagedResult&lt;T&gt; *(V2.1)*

### Interfaces

- IGameAnalysisService
- ILlmSuggestionClient
- IAnalysisHistoryService *(V2.1)*
- IAnalysisRepository *(V2.1)* — implemented by `CoachHoopsAI.Persistence`
- IGameSessionService *(M4A)*
- IGameSessionRepository *(M4A)* - implemented by `CoachHoopsAI.Persistence` (`GameSessionRepository`). *(M4B)* `UpdateAsync` returns `GameSessionWriteStatus` and writes only while `FormatLocked` still matches the caller's value.
- IGameCheckpointService *(M4B)*
- IGameCheckpointRepository *(M4B)* - implemented by `CoachHoopsAI.Persistence` (`GameCheckpointRepository`). Writes commit only under the format the caller validated against, and lock it.
- Result types *(M4B)*: `GameSessionUpdateResult`/`GameSessionUpdateStatus`/`GameSessionWriteStatus` and `CheckpointSaveResult`/`CheckpointSaveStatus`/`CheckpointWriteStatus`
- IGameReviewService *(M4C)* and its result types `GameReviewResult` and `CheckpointComparisonResult`/`CheckpointComparisonStatus`. *(Staff review)* `GameReviewResult.Verification` is the game's `CheckpointVerificationSummary`.
- *(Staff review)* `IGameCheckpointService.VerifyAsync` / `IGameCheckpointRepository.VerifyAsync` with `CheckpointVerifyResult`/`CheckpointVerifyStatus`/`CheckpointVerifyWriteStatus`; `CheckpointWriteStatus.RevisionChanged`; `CheckpointSaveStatus.RevisionConflict`; `ObservationAddResult`/`ObservationAddStatus`/`ObservationWriteStatus`; `IGameObservationService` and `IGameObservationRepository` (implemented by `GameObservationRepository`)
- *(Guided stretch review)* `IStretchReviewService` and `IStretchReviewRepository` (implemented by `StretchReviewRepository`; `UpdateAsync` writes only from the expected version) with `StretchReviewResults.cs`: `StretchReviewSave`, `StretchReviewSaveResult`/`StretchReviewSaveStatus`, `StretchReviewPairResult`/`StretchReviewPairStatus`, `StretchCurrentEvidence`, `StretchEvidenceStatus`, `StretchReviewListItem`, `StretchReviewWriteStatus`

- *(Post-game summary)* `IGameSummaryService` and `IGameSummaryRepository` (implemented by `GameSummaryRepository`) with `GameSummaryResults.cs`: `GameSummaryState`, `GameSummaryStatus`, `GameSummarySaveResult`/`GameSummarySaveStatus`, `GameSummaryWriteStatus`
- *(Competition feeds)* `ICompetitionFeedMappingService`, `ICompetitionFeedMappingRepository` (implemented by `CompetitionFeedMappingRepository`; `UpdateAsync` writes only from the expected version), and `ICompetitionFeedProviderCatalog` (implemented by Infrastructure's `ConfiguredFeedProviderCatalog`), with `CompetitionFeedResults.cs`: `FeedProvider` (with its `Integration` name), `CompetitionFeedSaveResult`/`CompetitionFeedSaveStatus`, `CompetitionFeedWriteStatus`
- *(Fixture preview)* `ICompetitionFeedPreviewService`, `IFeedFixtureClient` (implemented by Infrastructure's `BallDontLieClient`), with `FeedFixtures.cs`: `FeedFixture` (scores, period and clock `null` when unknown), `FeedTeam`, `FeedFixtureState`, `FeedFetch<T>`/`FeedFetchStatus`, `FixturePreviewResult<T>`/`FixturePreviewStatus`
---

## Design Principles

- No dependency on ASP.NET
- No DTOs
- No configuration binding in Domain
- Fully testable with mocks/fakes

---

## Dependencies

- Depends on CoachHoopsAI.Domain
