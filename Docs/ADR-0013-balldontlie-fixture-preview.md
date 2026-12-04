# ADR-0013: BALLDONTLIE fixture preview (read-only)

## Context

ADR-0012 added owner-managed competition feed mappings with no provider integration, and
listed what was needed to connect a first provider. For a first live test the owners chose
**BALLDONTLIE** (NBA data, `https://docs.balldontlie.io`). The test: follow one game
(Phoenix Suns at Houston Rockets, 2026-12-06) in a read-only preview, compare it with the TV
broadcast, record checkpoints and observations **by hand** as usual, and then write the
post-game summary.

What BALLDONTLIE documents, and this slice relies on:

- Authentication: the API key in the `Authorization` header, as is (no `Bearer`).
- `GET /v1/games?dates[]=YYYY-MM-DD` lists a day's games; `GET /v1/games/{id}` returns one.
  Both are in the free tier. Answers are `{ "data": [...] }` and `{ "data": {...} }`.
- Game fields: `status` (free text: a start time before play, then e.g. "1st Qtr",
  "Halftime", "Final"), `status_state` (`scheduled`, `in_progress`, `final`, `postponed`,
  `canceled`, ...), `period` (0 before play, 5 and up for overtime), `time` (the game clock,
  or another text), `home_team_score`, `visitor_team_score`, and both teams.
- Rate limit: 5 requests per minute on the free tier. Exceeding it is HTTP `429`. A
  `Retry-After` header is not documented.

**Not verified against the real API.** No BALLDONTLIE key was configured where this slice
was built, so the behavior was checked against unit tests and a loopback stand-in that
serves documented-shape answers (see Testing). The first real run is Theo's test.

## Decision

### Configuration and connection status

A provider entry (`CompetitionFeeds:Providers:<id>`) can now name an **`Integration`**
(today only `BallDontLie`) and hold an **`ApiKey`**:

- The key goes in the API's user secrets or environment, never in `appsettings.json`:
  `dotnet user-secrets set "CompetitionFeeds:Providers:balldontlie:ApiKey" "<key>" --project CoachHoopsAI.Api`.
- `appsettings.json` ships the `balldontlie` entry (display name, `https://api.balldontlie.io`,
  integration) without a key.
- An integration requires a `BaseUrl`. `BaseUrl` must be `https`, except `http` on a
  loopback host (for a local stand-in), and has no user info, query or fragment. An unknown
  integration name stops the API from starting.

`ProviderConnectionStatus` gains two values, appended: `CredentialsMissing` (integration
configured, no key) and `Ready` (integration and key configured). They describe the
**configuration**, not a live check: no request is sent to decide the status, and a wrong
key shows up only when a preview is asked for (`502 ProviderRejectedKey`). `NoIntegration`
and `NotConfigured` are unchanged. A mapping's `Enabled` is still a separate fact.

### Read-only preview, nothing stored

Two owner routes read fixtures through the mapping's provider:

- `GET /api/owner/competition-feeds/{id}/fixtures?date=yyyy-MM-dd`: that day's games.
- `GET /api/owner/competition-feeds/{id}/fixtures/{fixtureId}`: one game.

Nothing is stored, imported, or linked to a game, checkpoint, or summary. The preview does
**not** require the mapping to be enabled: `Enabled` governs imports, and a preview imports
nothing. The mapping's external competition id selects the API: `nba` maps to BALLDONTLIE's
`v1/`; any other id is `409 CompetitionNotSupported`.

Unknown stays unknown:

- **Scores** are `null` until the game has started (a period above 0, or in progress or
  final). BALLDONTLIE reports 0-0 before play, which would read as a score.
- **Clock** is shown only while the game is in progress and `time` looks like a clock
  (`m:ss`, optional tenths). Halftime, end of period, and final show "not available".
- **Period** is `null` before play. The label is `Q1`-`Q4`, then `OT1`, `OT2`... (NBA:
  four quarters).
- **State** comes from `status_state`, or, for an answer without it, from `postponed`,
  `status` "Final", and `period`. `IsSettled` is true for `Final`, `Postponed`, `Canceled`,
  and `Abandoned`.
- The provider's `status` text is passed on as `providerStatus`. Admin shows a scheduled
  game as "Scheduled, starts" and its start time in UTC, because BALLDONTLIE puts the start time there.

Each successful answer carries `retrievedUtc`, the time the API read it from the provider.
Admin shows it as **Last successful refresh**. A failed refresh keeps the last good data
and that time on screen.

### Keeping the key on the server

- The key is read only by `BallDontLieClient`, sent only to the configured `BaseUrl`, and
  never put in a URL, a log, a result, or a response.
- The typed `HttpClient` does not follow redirects, so the key cannot be forwarded to
  another host. Its default HTTP logging is removed. A network failure logs only the
  exception type.
- The request path is built from validated parts only: the competition's prefix, a
  `yyyy-MM-dd` date, or a numeric game id (`^\d{1,18}$`; anything else is answered as not
  found without a request). The API also refuses a fixture id that breaks the identifier
  rule (`400`).
- A key the provider refuses (`401`/`403`) is `502 ProviderRejectedKey`. Any other
  provider failure, an unreadable answer, or a timeout (10 s) is `502 ProviderUnavailable`.
  Neither includes anything the provider sent.

### Polling and the rate limit

- **Admin polls once every 20 seconds** while a fixture is followed: about 3 requests per
  minute, inside the free tier's 5.
- It stops when the fixture is settled (final), when the owner stops following or closes
  the preview, on sign-out, when the page goes away, and after an error that a retry cannot
  fix (fixture or mapping gone, provider not usable, key refused).
- **HTTP 429.** `FeedRateLimitGate` (one per API process, per provider) blocks the provider
  for `Retry-After` when sent, else 60 seconds, capped at 5 minutes. **No request is sent to
  the provider while it is blocked**; the API answers `429 ProviderRateLimited` with a
  `Retry-After` header and `retryAfterSeconds`. Admin waits at least that long before its
  next request and keeps the last good data on screen.
- Two owners following at once share the 5 requests a minute. The gate then turns the
  provider's `429` into a pause for both, instead of repeated refusals.

### Checkpoints stay manual

The preview never creates or changes a checkpoint, and it is not linked to a game. Coaches
record checkpoints, observations, and the post-game summary as before, comparing with the
preview if they want. Automatic imports remain out of scope.

## Testing

- `Infrastructure.Tests/CompetitionFeeds/BallDontLieClientTests`: request URL and host, the
  raw key header, state and score mapping, halftime and final clock, `429` blocking with
  and without `Retry-After` (and the cap), refused key, provider errors, unreadable answers,
  network errors, a missing key, an unsupported competition, an invalid game id (no
  request), and the key never logged.
- Catalog, service, and controller tests for the statuses, the refusals, `Retry-After`, and
  the period labels.
- Browser check (2026-12-04) against a loopback stand-in on a throwaway database. It
  confirmed the requests are 20 s apart, a 30 s wait after a `429`, no request after Final,
  the last refresh time kept during the `429`, and no key in the page, browser storage,
  cookies, or logs.

## Consequences

- Owners can follow an NBA game read-only once the key is set. Other BALLDONTLIE
  competitions, and other providers, need their own integration code.
- The fixture response is generic (`FeedFixtureResponse`), but its period label assumes four
  quarters, as the NBA plays. A provider with another format needs its own labelling.
- The rate-limit gate is in memory and per process. A restart forgets a pause, and several
  API instances would not share it.
- No box score is shown. The test did not need one, and which BALLDONTLIE plan includes
  box scores was not checked.
