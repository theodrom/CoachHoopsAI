# ADR-0012: Competition feed mappings (first Competition Feeds slice)

## Context

CoachHoopsAI will import game data from competition feed providers. Before any import,
the app owners need a back office where they record which competitions to follow and
where each provider knows them. A new competition from a provider the server already
supports must be configurable without a release.

When this slice started, the repository had:

- **No owner authorization.** The API called `UseAuthorization()`, but no endpoint was
  authorized and no authentication was configured. Staff identity is still an open
  decision (ADR-0008).
- **No provider integration.** The only external integration was OpenAI. No feed provider
  code, endpoint, or credential existed.

## Decision

### Mappings hold identifiers only

A mapping (`Domain.CompetitionFeeds.CompetitionFeedMapping`) stores:

- the competition name and country;
- an optional season, used when the provider's id is per season;
- the **provider id**, which must be a provider configured on the server;
- the **provider's external competition id**.

It also has an `Enabled` switch and a `Version` that starts at 1 and increases with
every write.

The external id must start with a letter or digit, and may contain only letters, digits
and `. _ : -`. A slash, space, `?`, `#`, `%` or `@` is refused, so an id can never change
the path, query or host of a request a future integration builds from it. That
integration must still escape it. No form field is ever used as a URL.

Rules:

- **One mapping per provider competition and season.** This is a unique index on
  (`ProviderId`, `ExternalCompetitionId`, `Season`), where "no season" is stored as `""`
  so it counts as one value on every database.
  - An add repeated with the same content returns the stored mapping (`200`, a safe
    retry).
  - Different content for the same key is `409 DuplicateMapping`, naming the stored
    mapping.
  - An edit onto another mapping's key gets the same `409`.
- **Edits and switches name the version the owner opened** (`expectedVersion`). The
  write is one conditional `UPDATE ... WHERE Version = @expected`. From an older
  version it is `409 MappingConflict` with the current mapping, and nothing is
  written. A stale change is never replayed.
  - A request that changes nothing returns `200` without a write.
  - Admin keeps the owner's input, shows the stored mapping, and lets the owner save
    again against the version shown. Saving again is the owner's explicit choice.
- **Disabling is always allowed.** Enabling requires a provider that is configured now
  (`409 ProviderNotConfigured`). Creating a mapping, or editing one to a provider that
  is not configured, is a `400` on `ProviderId`.
- There is no delete in this slice.

### Providers are server configuration

Providers are defined in the API's `CompetitionFeeds:Providers` section, keyed by
provider id:

- `DisplayName` (required).
- `BaseUrl` (optional until an integration exists). It must be an absolute `https` URL
  with no user info. The host checks this at startup (`ValidateOnStart`) and refuses
  to start otherwise.
- Credentials go in user secrets or environment variables, never in `appsettings.json`.
  Only that provider's integration will read them. No credential is read today.

`ConfiguredFeedProviderCatalog` (Infrastructure) reads the configuration on every call
(`IOptionsMonitor`). The API returns only each provider's id, display name, and
connection status, never `BaseUrl` or a credential. Owners pick from that list and
cannot add a provider or an endpoint from a form.

Adding a provider entry or a new mapping needs no release. When `appsettings.json` is
saved it is re-read; environment variables need a restart. A reloaded entry that fails
validation makes the provider endpoints fail with a server error until it is fixed, so
nothing is ever served from an invalid entry.

### Enabled and provider connection are different facts

- **`Enabled`** belongs to the mapping: it is the owner's switch for that competition.
- **Connection status** belongs to the provider. It is derived on every read from the
  configuration and the integration code, and is never stored on a mapping. It has two
  values:
  - `NoIntegration`: configured, but this server has no integration for the provider.
    Today this is every configured provider.
  - `NotConfigured`: the mapping names a provider that is no longer in the
    configuration.

The API returns them as separate fields (`enabled`, `provider.connectionStatus`). Admin
shows them as separate columns ("Enabled (this mapping)" and "Provider connection
(server)"), with a note that an enabled mapping imports nothing while its provider is
not connected.

### Owner access (temporary, server-side)

**The owner key is temporary.** It stands in for staff sign-in, which is still
undecided, and is meant to be removed when that decision is made.

Owner endpoints (`/api/owner/...`) use the `Owner` policy and the `OwnerKey`
authentication scheme. **Every other endpoint is unchanged and still open.** The
existing coach endpoints (games, checkpoints, review, observations, stretch reviews,
summaries, analyses) need no key, as before this slice. Protecting them is part of the
staff-identity decision, not this slice.

**Owners and keys**

- Owners are listed in the API's configuration (`OwnerAccess:Owners`), each with a name
  and the SHA-256 hash of a random owner key that only that owner holds.
- A request authenticates with `Authorization: OwnerKey <key>`.
  - The key is hashed and compared in constant time against every configured owner.
  - A key shorter than 32 characters is refused before hashing.
- With no owners configured, every owner endpoint answers `401`: it fails closed.
- Keys are never stored, only their hashes. Revoking a key means removing its entry.
- **The key never appears in a response.**
  - A `401` has no body.
  - An unhandled exception on an owner route returns a plain `500` ProblemDetails from a
    dedicated exception handler, in every environment. Without it, the Development
    exception page would list the request headers, including the `Authorization`
    header and its key. The review before the first commit found exactly that, and
    the handler was added to fix it.
  - The exception is still logged, without headers.
  - `Api.Tests/Host/OwnerRouteErrorResponseTests` guards this through the real
    pipeline. It starts the built API in Development with a synthetic key and a database
    that cannot be reached. It asserts the generic `500`, with no key and no request
    headers in the body. A negative control without the handler fails it.

**Admin**

- **The owner page shows nothing until the API recognises the key.**
  - The owner enters the key on the page, and Admin checks it with `GET api/owner/me`.
  - The key is held in the server's memory for that Blazor circuit only (`OwnerSession`).
    It is never rendered, and never put in a cookie or browser storage. A reload asks
    for it again.
- **Every owner request is authorized again by the API.** A `401` signs the circuit out.
- Admin's error messages never include an API response body. They show the status code
  only.

**Generating a key** (PowerShell; keep the key in a password manager, store only the
hash):

```powershell
$key  = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant()
$hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($key)))
dotnet user-secrets set "OwnerAccess:Owners:0:Name" "<owner name>" --project CoachHoopsAI.Api
dotnet user-secrets set "OwnerAccess:Owners:0:KeySha256" $hash --project CoachHoopsAI.Api
```

This is a temporary stand-in until staff sign-in exists, not an identity system:

- Mappings record **no author**.
- The owner's name comes from configuration, not from a sign-in.
- The key travels from Admin to the API. Outside local development that link must be
  HTTPS.

When staff identity is decided, this policy should switch to it and the key scheme
should be retired.

## What is needed to connect the first provider

*Update (2026-12-04):* the first provider, BALLDONTLIE, is connected for a read-only
fixture preview. Its configuration (`Integration`, `ApiKey`), the `CredentialsMissing` and
`Ready` connection statuses, and the preview are in ADR-0013. The list below is kept as
written for this slice.

None of the following exists in the repository, so this slice adds no integration and
no fixture preview. The page says so. To connect a first provider we need:

1. **Which provider, and permission to use its data.** A contract or terms that allow
   using its live game data in CoachHoopsAI.
2. **Its API documentation.**
   - The production host, the authentication method (API key header, OAuth client
     credentials, or another), and the rate limits.
   - Endpoints for:
     - listing competitions, to confirm external competition ids and whether they are
       per season;
     - fixtures by competition (and season);
     - a fixture's live state: score, period, game clock, game status, last update time;
     - team box-score stats.
   - Field definitions, especially:
     - **how a stat the provider does not track is represented** (absent or null versus
       0), so missing stays distinguishable from zero;
     - the clock format, period numbering, and overtime;
     - how a final result is marked.
3. **Sandbox or test credentials.** These go in the API's user secrets, never in the
   repository.
4. **Test data.** One known competition id and a fixture to test against (live or
   recorded), ideally with sample JSON responses for automated tests.
5. **Polling or push.** Whether the provider is polled or pushes updates (webhook or
   socket), and an acceptable refresh interval.

With those, the next slice adds:

- an Infrastructure integration: a typed `HttpClient` pinned to the configured
  `BaseUrl`, with the external id escaped as a path segment;
- a real connection status (for example connected, failing, or credentials missing);
- the read-only fixture preview: score, clock or game status, last update time, and
  available stats, with missing stats kept apart from zero.

Automatic checkpoint imports and any change to post-game summaries stay out of scope
until then.

## Consequences

- Owners can manage mappings for any configured provider now, and the mappings are ready
  when an integration lands. Mapping management has its own tests and does not depend on
  any provider.
- `CompetitionFeedMappings` table (migration `20261204181537_AddCompetitionFeedMappings`).
  It is not linked to games, sessions, or checkpoints.
- Uniqueness follows the database collation. SQL Server's default collation is
  case-insensitive, so `abc` and `ABC` are the same external id. The SQLite tests are
  case-sensitive.
- The first owner endpoints exist. Existing coach-facing endpoints are still open
  (unauthenticated), as before; protecting them is part of the staff-identity decision.
- The temporary owner key has to be removed, and these endpoints moved to staff sign-in,
  once staff identity is decided.
