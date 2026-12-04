# CoachHoopsAI.Infrastructure

## Purpose

This project contains infrastructure implementations for interfaces defined in the Application layer.

It allows CoachHoopsAI to integrate with external systems without affecting core logic.

---

## Current State (V2.0)

- Provides a real OpenAI-backed LLM client using the Responses API
- Enforces structured outputs via JSON Schema
- Uses diagnostics and rule signals as AI grounding
- Filters generated suggestions to prevent internal identifiers (ProblemTag names, rules-profile keys) from leaking into their text - see `Docs/08-ai-integration.md`
- Substitutes a neutral description for `ProblemTag.TooManyThreePointAttempts` specifically before it reaches the prompt, since that bare enum name reads as a resolved verdict ("too many") rather than the coaching-judgment observation it actually is - see `Docs/03-domain-and-rules.md`
- Includes a `FakeSuggestionClient` fallback (used when `Ai:Provider` isn't `OpenAI`) that always returns zero suggestions, so the system can run without a real API key

---

## Competition feeds

`CompetitionFeeds/` holds the provider configuration for owner-managed competition feed
mappings (`Docs/ADR-0012-competition-feed-mappings.md`) and the first provider integration,
a read-only BALLDONTLIE fixture preview (`Docs/ADR-0013-balldontlie-fixture-preview.md`).

- `CompetitionFeedsOptions` binds the `CompetitionFeeds:Providers` section, keyed by
  provider id: `DisplayName`, optional `BaseUrl`, optional `Integration` (one of
  `FeedIntegrations.Names`: `BallDontLie`), and optional `ApiKey` (user secrets or the
  environment only).
- `CompetitionFeedsOptionsValidator` runs at startup. It refuses an invalid provider id,
  a missing display name, a `BaseUrl` that is not `https` (or `http` on loopback) or has
  user info, a query or a fragment, an unknown integration, and an integration without a
  `BaseUrl`.
- `ConfiguredFeedProviderCatalog` implements `ICompetitionFeedProviderCatalog`.
  - It re-reads the configuration on every call (`IOptionsMonitor`), so a new provider
    needs no release.
  - It exposes each provider's id, display name, connection status (`NoIntegration`,
    `CredentialsMissing` or `Ready`, from the configuration), and integration name, never
    the endpoint or the key.
- `BallDontLie/BallDontLieClient` implements `IFeedFixtureClient` (typed `HttpClient`).
  - `GET {BaseUrl}/v1/games?dates[]=...&per_page=100` and `GET {BaseUrl}/v1/games/{id}`,
    for the external competition id `nba` only. Game ids must be numeric; otherwise
    nothing is sent.
  - Sends the key as `Authorization: <key>`, only to the configured host. It never logs
    the key; a network failure logs only the exception type.
  - Maps `404`, `429`, `401`/`403`, and any other failure to `FeedFetchStatus`. Scores are
    `null` before play, and the clock only while in progress in `m:ss` form.
- `FeedRateLimitGate` (singleton) blocks a provider after a `429` for `Retry-After`, or
  60 s, capped at 5 minutes. No request is sent while it is blocked.

---

## Responsibilities

- Implement AI clients
- Integrate with external services

---

## What This Project Does NOT Do

- No business rules
- No validation
- No HTTP handling

---

## Dependencies

- CoachHoopsAI.Application
- CoachHoopsAI.Domain

---

## Notes

Real AI integration was introduced in V2.0 and persistence (in a dedicated `CoachHoopsAI.Persistence` project) in V2.1. This project remains the home for outbound integrations (AI today, messaging/other external services later).

---

## AI Design Principles (v2.0)

- AI does not make decisions; it provides suggestions
- Deterministic rules remain the source of truth
- Diagnostics are passed explicitly to avoid hallucination
- All AI output must conform to a strict schema
