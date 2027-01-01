# Admin API contract (control plane)

Base path: same origin as the admin UI (BFF pattern). JSON uses **camelCase**, enums are serialised as
**strings** (e.g. `"RevokeImmediately"`), timestamps are ISO-8601 with offset, money is in USD (field names end
in `Usd`). Errors use RFC 9457 `application/problem+json`:
`{ "type", "title", "status", "detail", "errors": { "field": ["message"] } }` (English messages).
A malformed request (unreadable body) → 400; an unexpected failure → 500 with the detail "An internal error occurred."
(the exception is only logged, by type). Every response, error responses included, carries `X-Content-Type-Options: nosniff`,
`X-Frame-Options: DENY` and `Referrer-Policy: no-referrer`.
A change is saved before the gateways are told to reload. If they cannot be told within a second (Redis unavailable), the request still
succeeds, the admin API logs a warning, and the response carries `Fors-Change-Propagation: delayed`: the admin API goes
on trying every second until they are told, and the gateways apply the change at the latest when their cache expires
(`Gateway:KeyCacheSeconds` / `Gateway:CatalogCacheSeconds`, 30 s by default; a gateway that has lost Redis itself asks the
database about a key every 5 seconds). An admin API that is restarted meanwhile forgets what it had left to announce. The admin UI shows this as a notice.

## Simultaneous changes

Two people who change the same thing at the same time do not overwrite each other. Everything a form edits has a `version`, a number that
every save raises: providers, models, routes, routing rules, keys, budgets, departments and their email settings, teams, integrations,
Data API keys, and each form under *Settings* (`network`, `retention`, `personal-data`, `email`).

- Send the `version` you read with the `PUT`. If the item has been changed since, nothing is saved and the answer is 409
  `{ code: "changed_meanwhile", version, changedBy?, changedAt? }`: read the item again and make the change to that. `version` is the current one.
  `changedBy` and `changedAt` come from the audit log, so only gateway admins get them, and only when the log says who it was.
- Without `version`, a `PUT` replaces what is there, as before. Two saves at the very same instant are the exception: one of them gets the 409.
- Draining a provider, and what the daily jobs observe about a provider or model, does not raise the version: no form holds those values. Switching a
  routing rule on or off does, since its form has the switch.
- Changing what a name stands for (providers, models, routes, and the routing rules that name them) happens one at a time. Of two simultaneous
  requests to create the same name, one succeeds and the other gets the usual error.

## Authentication (BFF)
- `GET /bff/login?returnUrl=/path` → 302 to OIDC provider (Keycloak in dev, Entra ID/AD FS in prod). Every sign-in starts
  here: a challenge from any other page outside `/api` is redirected to it. While the admin API has no usable identity
  provider (no effective authority, one that is not an absolute https URL, or a stored client secret the key ring cannot
  read) it answers `409` with `code: "sign_in_not_configured"`. A callback to `/signin-oidc` that cannot be completed (a
  sign-in started before the sign-in values changed, an expired, forged or replayed callback, the provider's error) gives no
  session and redirects to `/?signin=failed` (security event `admin.signin.failed`).
- `POST /bff/logout` → signs out (cookie + OIDC end-session).
- Logout returns `{ redirectUrl }`; navigate to this URL to complete OIDC provider signout.
  The end-session request includes `client_id` and protected state for the local return to `/`.
  Register `/signout-callback-oidc` as an allowed post-logout redirect at the identity provider.
  Tokens are not saved; providers such as Keycloak may therefore require logout confirmation.
- `POST /bff/session/extend` → `{ sessionExpiresAt, sessionLimitAt }`, renews an authenticated session for eight
  hours (but not past `sessionLimitAt`) without losing unsaved forms. At the limit it answers `409`: sign in again.
  Requires the same CSRF headers as other mutations.
- `GET /bff/user` → `{ isAuthenticated, name, email, roles: string[], departmentCodes: string[], teamCodes: string[], departmentSources: [{ code, source: "claim" | "group" }], sessionExpiresAt, sessionLimitAt, signIn: { configured }, setup: { open } }`
  (`signIn.configured`: false while a sign-in would be refused with `sign_in_not_configured`; `setup.open`: true while
  [setup mode](#setup-mode-bffsetup) is open, so the UI goes to `/setup`; both read again at most every 10 seconds)
  (`group`: the code came from a [member group](identity-and-roles.md#department-scope) of the department)
  (always 200; `isAuthenticated=false` when not signed in). `sessionLimitAt` is the absolute end of the session.
- Session cookie: `__Host-fors-admin`, HttpOnly, Secure, SameSite=Lax (compatible with OIDC redirects).
  No tokens reach the browser. The cookie only holds a session id; the session itself is stored encrypted in Redis
  (`fors:admin-session:*`), so signing out ends it for every copy of the cookie. A sign-in lasts eight hours, a session at
  most `Admin:MaxSessionHours` (12, 1–24) from sign-in; the UI warns before expiry and can start a new login.
- **CSRF**: every non-GET request must send header `X-XSRF-TOKEN` with the value of the readable cookie
  `XSRF-TOKEN` (set on `GET /bff/user`). Also send `X-Requested-With: XMLHttpRequest`.
- Unauthenticated API calls → 401 (no redirect). Missing role → 403.
- Local configuration: `Oidc:Authority`, `Oidc:ClientId` (default `fors-admin`), optional
  `Oidc:ClientSecret`, `ConnectionStrings:gatewaydb`, `Security:KeyPepper`, optional Redis and
  Data Protection certificate settings shared with the gateway. Production OIDC metadata requires HTTPS.
  The sign-in values may instead be stored in the database (see `GET /api/settings/sign-in`); a value the configuration
  sets wins, and an empty one counts as unset. A change, stored or configured, applies at the next sign-in without a restart.
  Optional for [setup mode](#setup-mode-bffsetup): `Setup:Secret` (the file `Setup__Secret` in `Security:SecretsDirectory`,
  or the variable; at least 32 characters, generated by the deployment; without it there is no setup mode) and
  `Setup:Reopen` (at most 200 characters; a value not used before opens setup once more). A deployment that sets
  `Oidc:Authority` needs neither.
  Settings are validated at startup: the API starts without an authority (sign-in is then not configured), but not with an
  `Oidc:Authority` that is not an absolute https URL (http in Development only), with `Admin:RequestsPerMinute`
  out of range, or with a `Gateway:BaseUrl` / `Gateway:OperationsUrl` that is not an absolute http(s) URL.
  `Gateway:BaseUrl` is the public gateway address shown in the catalogue (default `https://localhost:5140`).
- API rate limit: 120 requests/minute per authenticated subject (`Admin:RequestsPerMinute`, 1–10000), and for the setup pages, which need no sign-in, per client address (IPv6: per /64), as resolved through the trusted proxies. Before the first sign-in no trusted proxies are set, so behind a proxy everyone shares its address. A request to `/api` without a session is answered 401 and not counted.
  Exceeded → 429 ProblemDetails with `Retry-After`.
- Suggested Azure AI Foundry prices come from the Azure retail price list of `Admin:AzurePriceRegion` (default `swedencentral`).
- Model list prices come from models.dev (`Admin:PriceListUrl`, default `https://models.dev/api.json`, no key; the admin API
  needs outbound HTTPS to `models.dev`, or point it at a copy of the file). Once a day they are added to the price history of
  models that follow the list, and empty model details are filled (`Admin:AutoUpdatePrices`, default `true`). An empty
  `Admin:PriceListUrl` turns the list off. See *List prices* in [providers and models](providers-and-models.md#list-prices).
- Once a day the admin API reads every enabled provider's model list and flags the models it no longer holds
  (`Admin:CheckModelAvailability`, default `true`; [model availability](model-availability.md)).
- GDM's model types, context windows and SEK list prices come from its public catalogue (`Admin:GdmCatalogUrl`, default
  `https://ai.gdm.se/api/model-status`, no key; the admin API needs outbound HTTPS to that host). `Admin:GdmSekPerUsd` sets the rate used
  to convert those prices to USD; unset means GDM prices are manual. A GDM provider with `riksbankExchangeRate` uses
  Riksbanken's latest rate instead (`Admin:RiksbankRateUrl`, default
  `https://api.riksbank.se/swea/v1/Observations/Latest/SEKUSDPMI`, no key). See *GDM AI* in
  [providers and models](providers-and-models.md#gdm-ai).
- The newest release is read from GitHub (`https://api.github.com/repos/<Admin:ReleaseRepository>/releases/latest`, default
  `thekim1/fors`, no key; the admin API needs outbound HTTPS to `api.github.com`). Set `Admin:CheckForReleases=false`
  (`Admin__CheckForReleases`) where it has no internet access; the running version is still shown.

Roles (OIDC `roles` claim):
| Role | Can |
|---|---|
| `gateway-admin` | everything |
| `department-admin` | manage teams, keys and budgets in own förvaltning(ar) (`departmentCodes` claim = ansvarskod), read usage for them |
| `viewer` | read-only: catalogue, own department usage |
| `team-admin` | `/api/keys` for the teams whose team code is in the `teamCodes` claim (create, update, rotate, revoke; not reveal), `GET /api/teams` for those teams, the catalogue; everything else 403. See [identity-and-roles.md](identity-and-roles.md#team-scope) |

## Setup mode (`/bff/setup`)

The admin console's sign-in (authority, client id, client secret, claim names, extra scopes) can be set in a browser wizard
instead of the deployment (thekim1/fors#100; rules in [identity and roles](identity-and-roles.md#setup-mode)). The
API is anonymous, not in the API reference, has the per-address rate limit of `/api`, and every `POST` needs the CSRF headers
above (the `XSRF-TOKEN` cookie from `GET /bff/user`). **Every route under `/bff/setup` answers `404` while setup mode is
closed**, whatever the method, body or cookie. Problems carry `code` and, for a test, `reason`.

- `POST /bff/setup/session` `{ code }` (the setup code from the admin API's standard output; case, spaces and dashes do not
  matter, at most 64 characters) → `200 { expiresAt, setupEndsAt }` and the cookie `__Secure-fors-setup` (`HttpOnly`,
  `Secure`, `SameSite=Strict`, path `/bff/setup`, 30 minutes, valid only in the opening it was given in). A wrong code →
  `400` `code: "setup_code_invalid"`; it voids nothing. After 20 wrong codes in a minute on one instance, further wrong ones → `429`
  `code: "setup_attempts_exhausted"` with `Retry-After` (seconds to the minute's end). The right code is never refused: it
  is compared first, so nothing a guesser does keeps the deployer out.
- The routes below need the setup session: without it (none, expired, or of an earlier opening) → `401`
  `code: "setup_session_required"` (the UI asks for the code again).
- `GET /bff/setup/state` → `{ kind: "first_run" | "reopen", endsAt, sessionExpiresAt, signIn, redirectUris: { signIn,
  signOutCallback }, gatewayAdminGroups: string[], latestTest }`. `signIn` is the effective sign-in values exactly as
  `GET /api/settings/sign-in` gives them (each with `source` and `locked`; never a secret). `redirectUris` are the addresses to
  register at the provider, built from this request's host as the sign-in builds them (`https://<admin host>/signin-oidc`
  and `/signout-callback-oidc`); the test sign-in uses the same callback, so nothing extra is registered.
  `gatewayAdminGroups`: the groups the deployment maps to `gateway-admin` (`Oidc:RoleGroups:gateway-admin`), to explain who
  passes. `latestTest`: null, or the session's newest test `{ testId, status: "pending" | "passed" | "failed" | "incomplete",
  reason, startedAt, expiresAt, values, clientSecret, result }` (`values`: the tested values without the secret, as sent;
  `clientSecret`: where the test's secret came from, `deployment`, `typed`, `stored`, `removed` or `none`; `result`: null, or
  `{ subject, name, roles, groups, groupCount, departmentCodes, teamCodes, isGatewayAdmin, claimsRead: { role, group,
  department, team } }` after the callback; lists hold at most 100 entries).
- `POST /bff/setup/test` `{ authority?, clientId?, clientSecret?, roleClaim?, departmentClaim?, teamClaim?, groupClaim?,
  extraScopes?: string[], clientSecretExpiresOn?: "yyyy-MM-dd" }` → `200 { testId, authorizeUrl, expiresAt }` and the cookie
  `__Secure-fors-setup-test` (`HttpOnly`, `Secure`, `SameSite=None`, path `/signin-oidc`, 10 minutes). Open `authorizeUrl` in
  the **same browser** (a new window or this one): the person signs in at the provider, which posts back to `/signin-oidc`;
  the admin API finishes the test there and redirects to `/setup?test=done` whatever happened (the result is never in the
  address; read it from `GET /bff/setup/state`). A value the deployment sets wins over the candidate's. `clientSecret`:
  omitted or null tests with the stored secret, which goes only to the provider and client it was stored for; `""` tests
  without one (a public client, PKCE); a value tests with it. A deployment secret goes only to the deployment's own authority.
  Lengths: `authority` 500, the other texts 200, at most 20 scopes of one word each; no control characters (`400`
  validation problem). The admin API fetches the provider's discovery document and keys first (`https` only outside
  Development, no redirect followed, 10 seconds, 256 KB, nothing of the answer returned). It cannot start → `400`
  `code: "setup_test_refused"` with `reason`: `host_not_allowed` (`Admin:SignInHosts` does not name this host), `authority_invalid` (not an absolute https URL, or with a query or fragment),
  `authority_unreachable`, `tls`, `redirected`, `not_discovery`, `issuer_mismatch`, `insecure_endpoint`, `par_required`,
  `keys_unavailable`, `stored_secret_unreadable`, `secret_required` (type the secret: the candidate's authority or client id is
  not the one the stored secret belongs to) or `deployment_secret_without_authority`. A test that ran but failed is
  `status: "failed"` with `reason` in the state: `browser_mismatch` (the callback came from another browser), `session_expired`,
  `provider_error` (the provider sent an error instead of a code), `token_refused`, `token_endpoint_unreachable`, `tls`,
  `redirected`, `insecure_endpoint`, `id_token_missing`, `id_token_invalid`, `nonce_mismatch`, `keys_unavailable`,
  `secret_required`, `deployment_secret_without_authority` (the secret rules are checked again before the token request) or
  `unknown_test`. A test that passed says in `result.isGatewayAdmin` whether the person comes out with `gateway-admin` through
  the same claim mapping as a real sign-in (the candidate's claim names, the deployment's role groups, departments' member
  groups). A test expires after 10 minutes without a callback (`incomplete`) and is single use.
- `POST /bff/setup/complete` `{ ...the same values as the test (the secret is not needed: the test's is used), testId }` →
  `200 { signInUrl: "/bff/login" }`, the setup cookie deleted. Saves only when `testId` is the session's latest test, it
  passed, its person came out as a gateway admin and the values are exactly the tested ones; else `409`
  `code: "setup_test_required"` with `reason` `unknown_test`, `not_latest`, `not_passed`, `not_gateway_admin` or
  `values_changed`. Values the deployment sets are not stored. A typed secret is stored encrypted (`removed`: the stored one is
  deleted; `stored`, `deployment`, `none`: nothing changes). Setup is then completed and closed for every instance: all setup
  sessions and tests are deleted, and the audit entry (`Settings`, entity id `sign-in`) names the tested person as the
  actor, with the setup session's id (`setup-…`). A completion that loses the race to another one → `404`.

## Enums
- `DataResidency`: `OnPrem`, `Eu`, `External`
- `ProviderType`: `OpenAI`, `AzureOpenAI`, `AzureAIFoundry`, `Anthropic`, `Ollama`, `OllamaCloud`, `OpenAICompatible`, `Gdm`, and from 0.17.0 `Gemini`, `VertexAI`, `AmazonBedrock`
- `ProviderAuthMode`: `None`, `Bearer`, `ApiKeyHeader`, `XApiKeyHeader`, and from 0.17.0 `AwsAccessKey` (only `AmazonBedrock`, which takes this or `Bearer`) and `GoogleServiceAccount`
  (only `VertexAI`, which takes nothing else); `Gemini` takes `Bearer`
- `ProviderCapabilities` (array of): `ChatCompletions`, `Embeddings`, `Responses`, `AnthropicMessages`, `Streaming`, `AudioTranscriptions`, `AudioTranslations`, `AudioSpeech`, `Realtime`, `Images`, `Rerank`, `DocumentConversion`, `Decision`, `Forecast`
- `ModelKind`: `Chat`, `Embedding`, `Transcription`, `Realtime`, `SpeechTranslation`, `Image`, `Rerank`, `SpeechSynthesis`, `DocumentConversion`, `Decision`, `Forecast`; `ParameterProfile`: `Standard`, `OpenAIReasoning`
- `PiiPolicy`: `Off`, `Allow`, `Redact`, `Block`, `RerouteToOnPrem`
- `AttachmentPolicy`: `Allowed` (default), `ImagesOnly`, `None` (text only)
- `BudgetScope`: `Department`, `Team`, `VirtualKey`; `BudgetPeriod`: `Daily`, `Weekly`, `Monthly`, `Quarterly`, `Yearly`
- `KeyRotationMode`: `RevokeImmediately` (default), `Grace24Hours`, `Grace7Days`
- `KeyStatus`: `Active`, `InGracePeriod`, `Expired`, `Revoked`, `Disabled`
- `RequestOutcome`: `Success`, `ProviderError`, `BudgetExceeded`, `RateLimited`, `PiiBlocked`, `Rejected`, `ClientCancelled`
- `CircuitState`: `Closed`, `Open`

## Organisation
- `GET /api/departments` → `Department[]` where `Department = { id, name, costCenterCode, isActive, teamCount, createdAt, memberGroups: string[] }`
- `POST /api/departments` `{ name, costCenterCode, memberGroups? }` → 201 `Department` *(gateway-admin)*
- `PUT /api/departments/{id}` `{ name, costCenterCode, isActive, memberGroups? }` → `Department` *(gateway-admin)*
  - `memberGroups`: values of the identity provider's group claim whose members get the department's scope at sign-in
    ([Department scope](identity-and-roles.md#department-scope)). Omitted = unchanged, `[]` clears. At most 50, each 1 to
    256 characters without control characters; trimmed, duplicates removed ignoring case.
- `DELETE /api/departments/{id}` → 204 (409 if it has teams)
- `GET /api/departments/{id}/email` *(gateway-admin; department-admin for their own, else 404)* → `{ enabled, addresses: string[], serverReady, updatedAt, lastSentAt,
  lastFailure: EmailFailure|null, lastFailureAt }`; `serverReady`: a gateway admin has turned email notifications on. · `PUT` the same with `{ enabled, addresses }`: at most
  20, at least one when enabled. Audited on the department by number of addresses and domains. See [Email notifications](email-notifications.md#departments).
- `GET /api/teams?departmentId=` → `Team[]` where `Team = { id, departmentId, departmentName, name, description, isActive, keyCount, createdAt, requestPolicy: RequestPolicy|null, code: string|null }`
  (team admins get their own teams; every other role the teams of its departments)
- `POST /api/teams` `{ departmentId, name, description?, requestPolicy?, code? }` → 201 `Team`
- `PUT /api/teams/{id}` `{ name, description?, isActive, requestPolicy?, code? }` → `Team` (`requestPolicy` omitted = unchanged, `{}` clears it;
  `code` is the team code matched against team admins' `teamCodes` claim, trimmed, at most 100 characters, omitted = unchanged,
  `""` clears it, 409 when another team has it)
- `RequestPolicy = { maxOutputTokens?, systemPrompt?, defaults?: object, overrides?: object }`: applied by the gateway to
  every request of the team's keys, after the PII policy and routing rules. `maxOutputTokens` (1–1 000 000) lowers
  `max_tokens` / `max_completion_tokens` / `max_output_tokens` to it, or sets it when the request has none; `systemPrompt`
  (at most 8 000 characters) goes before the request's own system message, `instructions` or `system`; `defaults` are
  request parameters set when the request leaves them out, `overrides` always (at most 20 each). They may not set `model`,
  `messages`, `input`, `prompt`, `system`, `instructions`, `stream`, `stream_options`, `file`, `image`, `mask`, the
  `max_*` token parameters, or the provider tool and storage fields (`tools`, `tool_choice`, `web_search_options`,
  `mcp_servers`, `container`, `store`, `background`, `conversation`, `previous_response_id`), which need the key's own
  *Allow provider tools* / *Allow provider storage* (400). A key's own policy wins over its team's field by field (parameters by name).
  One policy can serve a key with several models that is used for more than chat (*from 0.17.1*):
  - A parameter goes only to the kinds of request that have it: `temperature` to chat and not to embeddings, `dimensions` to embeddings and not to chat. A name that the gateway
    does not know goes to every request.
  - It goes where the API has it. On `/v1/responses`, `reasoning_effort`, `verbosity` and `response_format` become `reasoning.effort`, `text.verbosity` and `text.format`. On
    `/v1/messages`, `reasoning_effort` becomes `output_config.effort`.
  - What the model does not have is left out: for Claude, Gemini and models through Amazon Bedrock's Converse
    ([what each model takes](calling-the-gateway.md#claude-models-through-chat-completions)), on OpenAI's `/v1/responses`, in embeddings on Amazon Bedrock and Google, and in
    pictures with the Gemini API. `quality: advanced` is left out for GDM's plain `docling`, since GDM bills it as
    [another model](providers-and-models.md#gdm-ai) (*from 0.17.2*).
- `DELETE /api/teams/{id}` → 204 (409 if it has keys, owns an integration, or owns routing rules and `rules` is not given; [routing rules](#routing-rules))

## Virtual keys
`VirtualKey = { id, teamId, teamName, departmentId, departmentName, name, description, prefix, status: KeyStatus,
isEnabled, createdAt, createdBy, createdByName, expiresAt, revokedAt, graceUntil, lastUsedAt, allowedModels: string[],
allowedResidencies: DataResidency[], allowedProviders: string[] (provider names, empty = all; omitted on update = unchanged; only gateway admins change them on an existing key, 403 for others. The limit is per key: a department or team admin may create another key without it), canReveal, piiPolicy, attachmentPolicy: AttachmentPolicy, requestsPerMinute, tokensPerMinute, rotatedToKeyId,
allowedIpRanges: string[], allowProviderTools: boolean, allowProviderStorage: boolean, maxConcurrentRequests: number|null,
requestPolicy: RequestPolicy|null, requireMaxResidency: boolean, integrationId: string|null, integrationName: string|null,
integrationRole: "None"|"Credential"|"Assigned", integrationScopes: string[] }`
(`createdBy`: the creator's id at the sign-in provider; `createdByName`: their name or e-mail when the key was made, null when it was not known.)
(`contentGuardPolicy`: `Off` (default), `Record` or `Block`, see [content guard](content-guard.md); omitted on update = unchanged.
`maxConcurrentRequests`, 1–100 000 or null: requests of the key in progress at once across all gateway instances; more
get 429 `rate_limited`. Live audio sessions have their own limit. `requestPolicy`: see *Organisation*; omitted on update =
unchanged, `{}` clears it. Both are copied to the replacement key on rotation.)
(`allowedIpRanges`: client addresses the key may be used from, single IPs or CIDR networks such as `203.0.113.0/24`, at most
100; empty = any address; omitted on update = unchanged; returned in canonical form, a network with host bits set such as
`10.20.1.5/16` is refused with 400; copied to the replacement key on rotation. Behind a reverse proxy it needs the proxy in
[trusted proxies](#settings). Any key manager may set it.
An assigned key takes no list (400), since its requests come from the integration: leave the field out to keep what an earlier version
saved, or send `[]` to clear it.)
(empty `allowedModels` / `allowedResidencies` = all allowed)
(`attachmentPolicy` omitted = `Allowed` on create, unchanged on update; it is copied to the replacement key on rotation)
(`allowProviderTools` / `allowProviderStorage` omitted = `false` on create, unchanged on update; copied on rotation; see
[provider tools and storage](#gateway-data-plane--for-the-developer-portal-snippets))
(`requireMaxResidency`: every request must send `x-fors-max-residency`, see [residency ceiling](#residency-ceiling-per-request);
omitted = `false` on create, unchanged on update; copied on rotation)
(`lastUsedAt` has minute resolution: each gateway instance writes it at most once per key and minute)
(`integrationId`, `integrationRole`: the [integration](integrations.md) the key belongs to, set on create only; an update
must leave them out or repeat them (400 otherwise). With an integration the role defaults to `Assigned`: any key manager
of the team may create one, its `secret` in the create response is `null` and nothing is kept to reveal (`canReveal`
false), it cannot be rotated (409) or used directly (`403 integration_only`), only through the integration's credential
keys. `Credential` keys are created only by gateway admins, in the integration's owner team (400 on `teamId` otherwise),
and only gateway admins change or rotate them (403); their managers may still revoke them. `integrationScopes`
(`usage.read`, `organisation.read`): gateway admins only, credential keys only; omitted = none on create, unchanged on update; copied on
rotation with the integration and role. The integration must be active to add a key to it, 409 otherwise.)

- `GET /api/keys?teamId=&departmentId=&status=&integrationId=` → `VirtualKey[]` (the keys the user manages: own departments, or own teams for a team admin)
- `GET /api/keys/{id}` → `VirtualKey`
- `POST /api/keys` `{ teamId, name, description?, expiresAt?, allowedModels, allowedResidencies, allowedProviders?, allowedIpRanges?, piiPolicy, attachmentPolicy?, allowProviderTools?, allowProviderStorage?, requireMaxResidency?, requestsPerMinute?, tokensPerMinute?, maxConcurrentRequests?, requestPolicy?, integrationId?, integrationRole?, integrationScopes? }`
  → 201 `{ key: VirtualKey, secret: "fors-sk-…" | null }` — **secret is shown once, never retrievable again** (null for an assigned key)
- `PUT /api/keys/{id}` `{ name, description?, expiresAt?, allowedModels, allowedResidencies, allowedProviders?, allowedIpRanges?, piiPolicy, attachmentPolicy?, allowProviderTools?, allowProviderStorage?, requireMaxResidency?, requestsPerMinute?, tokensPerMinute?, maxConcurrentRequests?, requestPolicy?, isEnabled, integrationScopes? }` → `VirtualKey`
- `POST /api/keys/{id}/rotate` `{ mode?: KeyRotationMode, expiresAt?, neverExpires? }` → `{ key: VirtualKey, secret, previousKey: VirtualKey }`.
  The new key expires when the old one does, unless `expiresAt` (later than now, 400 otherwise) or `neverExpires: true` is
  sent; both together are refused (400). Only gateway admins rotate an integration's credential key (403 for others).
  With a grace period the old key works until `previousKey.graceUntil`, or its own `expiresAt` when that is earlier.
- `POST /api/keys/{id}/reveal` `{ purpose: "Reveal" | "Copy" }` → `{ secret }` (gateway-admin only; writes an audit entry `reveal`/`copy` with the actor; 409 for revoked keys and for keys created before the secret was stored, `VirtualKey.canReveal` is false for those)
- `POST /api/keys/{id}/revoke` → `VirtualKey` (immediate, also cancels grace)
- Rotation retains the predecessor's key budgets and spend across the full rotation lineage, including
  the grace-period key. It does not reset the remaining budget. Concurrent conflicting mutations → 409.

## Integrations
Other systems that use gateway keys for the teams they serve, such as a RAG platform ([integrations.md](integrations.md)).
`Integration = { id, name, description, ownerTeamId, ownerTeamName, ownerDepartmentId, ownerDepartmentName, isActive, createdAt, createdBy, credentialKeys, assignedKeys }`
(`credentialKeys`, `assignedKeys`: keys of each role that are not revoked; `ownerTeamName`, `ownerDepartmentId`, `ownerDepartmentName` and `createdBy` are null for a user who does not see the owner team; `ownerTeamId` is there for everyone)

- `GET /api/integrations` → `Integration[]` (every key manager, to assign a key; sorted by name)
- `GET /api/integrations/options` → `{ scopes: string[], roles: IntegrationRole[] }`
- `GET /api/integrations/{id}` → `Integration`
- `POST /api/integrations` `{ name, ownerTeamId, description?, isActive? }` → 201 `Integration` (gateway-admin)
- `GET /api/integrations/presets` → `{ id, title, description, manifest }[]` (gateway-admin): the presets in
  `Admin:IntegrationPresetsPath`; `manifest` is the file's text, to edit before importing
- `POST /api/integrations/import/preview` `{ manifest }` → `IntegrationImportResult` (gateway-admin): what importing the
  [manifest](integrations.md#provisioning-from-a-manifest) would create and which existing settings differ; nothing is saved
- `POST /api/integrations/import` `{ manifest }` → `IntegrationImportResult` (gateway-admin): creates the owner team (and
  department), the integration and each credential key that are missing, audited as the signed-in admin; never changes an
  existing key. `IntegrationImportResult = { integrationId, integrationName, createdIntegration, createdTeam,
  createdDepartment, defaultOwner, keys: { name, id, prefix, state: Created|Existing|Revoked, secret }[], warnings: string[] }`; `secret`
  is set only for keys this call created, once. `defaultOwner` is true when the manifest names no owner and the
  integration is created now with the default owner made from its name (a team and department coded like `my-platform`);
  `warnings` then holds a sentence naming the team and department and saying that a gateway admin can move it. A
  manifest that cannot be applied is a 400 with every reason under `errors.manifest`
- `PUT /api/integrations/{id}` (same body) → `Integration` (gateway-admin). Deactivating refuses all its keys at once
  (`key_disabled`). A new `ownerTeamId` (404 when the team does not exist, 400 when it or its department is inactive) moves the integration with every credential
  key of it that is not revoked, in one transaction, each key audited as an `update`; revoked and assigned keys stay
  where they are, and recorded usage keeps its team and department
  ([moving an integration](integrations.md#moving-an-integration-to-another-team)).
- `DELETE /api/integrations/{id}` → 204 (gateway-admin); 409 while a key of it is not revoked. The revoked keys keep their
  history and lose the link.
- Names are unique (400 on `name`). Every change is audited (entity type `Integration`) and drops the gateway's key cache.
  A team that owns an integration cannot be deleted (409).

## Integration API (for integrations)
Not under `/api` and not for the admin UI: `/integration/v1`, for an integration's own services, authenticated with one
of its credential keys (`Authorization: Bearer fors-sk-…`) that holds the scope; see
[integrations](integrations.md#integration-api-control-plane) for every field.

- `GET /integration/v1/usage?from=&to=&granularity=day|month&groupBy=key,model,step&keyId=&runId=` (scope `usage.read`) →
  `{ from, to, granularity, groupBy, items: { period, keyId, keyName, model, step, requests, successfulRequests, inputTokens, cachedInputTokens, outputTokens, costUsd }[] }`
- `GET /integration/v1/budgets?keyId=` (scope `usage.read`) →
  `{ keyId, items: { id, scope, scopeId, unit, limit, residency, period, periodStart, periodEnd, spent, percentUsed, exhausted }[] }`
- `GET /integration/v1/branding/logo` (no scope) → the logo of *Settings > Branding* with its type and an `ETag`
  (`If-None-Match` → 304), 404 when none is set.
- 401 without a usable credential key of an active integration, 403 without the scope, 404 for a key of another
  integration, 429 above `Admin:IntegrationRequestsPerMinute` per key.

## Data API access (gateway-admin)
Keys for the read-only Data API ([data-access.md](data-access.md#data-api-keys)), for integrations that cannot use OAuth client credentials.
`DataApiKey = { id, name, description, prefix, permissions: DataPermission[], status: "Active"|"Expired"|"Revoked", createdAt, createdBy, expiresAt, revokedAt, lastUsedAt }`
(`DataPermission` = `usage.aggregate` | `usage.detail` | `security.read` | `catalog.read`, stored in that order; `lastUsedAt` is written by the Data API at most every 5 minutes per key)

- `GET /api/data-access` → `{ dataApiUrl: string|null, permissions: DataPermission[] }` (`dataApiUrl` from the admin API's `DataApi:PublicUrl`)
- `GET /api/data-access/keys` → `DataApiKey[]` (sorted by name; never the secret or hash)
- `GET /api/data-access/keys/{id}` → `DataApiKey`
- `POST /api/data-access/keys` `{ name, description?, permissions: DataPermission[] (1+), expiresAt? }` → 201 `{ key: DataApiKey, secret: "fors-dk-…" }` — **secret is shown once, only its SHA-256 is stored**
- `PUT /api/data-access/keys/{id}` (same body) → `DataApiKey`; 409 for a revoked key
- `POST /api/data-access/keys/{id}/revoke` → `DataApiKey`; 409 if already revoked. The Data API refuses the key within `DataApi:KeyCacheSeconds` (30 s).
- `DELETE /api/data-access/keys/{id}` → 204; 409 for an active key (revoke it first)
- Names are unique (400 with a field error on `name`); `expiresAt` must be in the future. Every change is audited (entity type `DataApiKey`, actions `create`, `update`, `revoke`, `delete`; details never hold the secret or hash).

## Providers, models, routes
- Plain HTTP is accepted only for on-prem local/test configuration. Production gateway
  invocation requires HTTPS even for on-prem targets and never follows upstream redirects.
  Configure approved TLS endpoints before enabling production providers.
- `Provider = { id, name, displayName, type, baseUrl, authMode, hasCredential, residency, capabilities: ProviderCapabilities[], isEnabled, isDrained, timeoutSeconds, createdAt, deploymentCount, autoUpdatePrices, priceList|null, riksbankExchangeRate, disableUnlistedModels, modelsCheckedAt|null, modelsCheckError|null, unlistedCount }`
  (`autoUpdatePrices`: the provider's models follow the models.dev list price unless a model opts out; `priceList`: the
  models.dev provider its models are looked up in, null when it has none; `gdm`, or `gdm-riksbank` for a GDM provider
  with `riksbankExchangeRate`, which converts GDM's SEK list prices at Riksbanken's latest rate; `disableUnlistedModels`
  (request: optional, omitted = unchanged, a new provider off): the daily check disables models the provider no longer
  lists while their routes keep a working target; `modelsCheckedAt`, `modelsCheckError` and `unlistedCount`: the last
  complete model listing, the last failed one, and the unacknowledged models it no longer lists, see
  [model availability](model-availability.md))
  (credential is **write-only**, never returned)
- `GET /api/providers` · `POST /api/providers` `{ name, displayName?, type, baseUrl, authMode, credential?, residency, capabilities?, timeoutSeconds, isEnabled, autoUpdatePrices?, riksbankExchangeRate? }`
  (`capabilities` only for `OpenAICompatible`: omitted = unchanged, chat completions, streaming and embeddings for a new
  one, `[]` is refused; other types ignore it) (omitted `autoUpdatePrices` = unchanged, on for a new provider)
  (omitted `riksbankExchangeRate` = unchanged, off for a new provider; always false for types other than `Gdm`)
  (`credential` for `AwsAccessKey`: `ACCESS_KEY_ID:SECRET_ACCESS_KEY`, with `:SESSION_TOKEN` after it for temporary credentials; for `GoogleServiceAccount`: the content of
  the JSON key file. One in another form is 400 with a field error that does not repeat it.)
  (For `AmazonBedrock`, `VertexAI` and `Gemini`, 400 with a field error also for an address the type cannot use, on `baseUrl`, and for a residency that the address or one of the
  provider's models contradicts, on `residency`: see [where a model processes data](providers-and-models.md#where-a-model-processes-data).)
- `PUT /api/providers/{id}` same body; a new `name` also moves the routing rules and keys that name the provider or `provider/model`, each audited (409 when a new `provider/model` is already the name of a route or model); `credential`: omitted/null = unchanged, `""` = remove. A stored credential is only
  kept while the base URL's scheme, host and port stay the same: moving the provider elsewhere without a new `credential`
  (or `""`) answers `400` with a field error on `credential`. The same goes for changing `authMode` to or from `AwsAccessKey` or `GoogleServiceAccount`.
- `POST /api/providers/{id}/drain` `{ drained: boolean }` → `Provider` · `DELETE /api/providers/{id}?deleteModels=` (409 if models exist; `deleteModels=true` deletes them with the provider in one transaction, each audited as a model `delete`, and is 409 naming the route or rule while a route or routing rule uses one of them)
- `POST /api/providers/{id}/discover-models` → `{ models: DiscoveredModel[], unlisted: UnlistedModel[] }` (`unlisted`: this provider's models it no longer lists, after this listing is recorded as [model availability](model-availability.md) defines; a failed listing flags nothing and sets the provider's `modelsCheckError`), `DiscoveredModel = { id, displayName, kind, parameterProfile, contextWindow|null, features: string[], price: { inputPerMillionUsd, cachedInputPerMillionUsd, outputPerMillionUsd, cacheWriteInputPerMillionUsd?, audioPerMinuteUsd?, perPageUsd?, perMegapixelUsd? }|null, priceSource|null, alreadyAdded, description|null, baseModel|null, publisher|null, residency|null, upstreamModel|null, retiresOn|null }`. Calls the provider's `/models` with the stored credential, so it doubles as a connection test (502/504 on failure). Context size, features and price are included only when the provider reports them; when the provider is in the models.dev list, a model gets what the provider does not report from it (price, capabilities, context window, description; `priceSource` says where a suggested price came from). A Foundry deployment is looked up by the model behind it (`baseModel`); an Azure AI Foundry provider lists the project's Claude deployments too (the gateway sends them to the resource's Anthropic API), an Anthropic provider at a Foundry address only those. For a Foundry deployment, `publisher` is its `modelPublisher` and `residency` a suggestion from its deployment type (`sku.name`: `Global*` → `External`, `DataZone*` → `Eu` when the provider is `Eu`, else `External`, regional or unknown → null, the provider's); a deployment whose name or capabilities say rerank has kind `Rerank`. GDM discovery adds `docling-advanced` next to `docling`: GDM bills `quality=advanced` under that name although it is not in `/models`; its `upstreamModel` is `docling`, so a routing rule can send advanced requests to it without changing the provider call. Its `baseModel` is its own billing name, so it never inherits `docling`'s list price; its per-page price is manual unless GDM's public catalogue lists one. An `AmazonBedrock` provider lists the models and inference profiles that can be called in its region: one of the organisation's own profiles has its ARN as `upstreamModel` and the model behind it as `baseModel`, and a model or profile that may leave the EU has `residency` `External` when the provider is `Eu`. A `VertexAI` provider lists what Google and Anthropic offer, not what the project may call, so `unlisted` is always empty. Azure OpenAI is unsupported (400). In Production the provider address must be https (400 otherwise), like the gateway; one attempt, 20 s timeout.
- `Price = { inputPerMillionUsd, cachedInputPerMillionUsd, cacheWriteInputPerMillionUsd|null, outputPerMillionUsd, audioPerMinuteUsd, audioInputPerMillionUsd, audioOutputPerMillionUsd, perImageUsd, perPageUsd, perMegapixelUsd, effectiveFrom, source|null }`
  (`audioPerMinuteUsd` is for models billed by the duration of the input audio, such as Whisper and gpt-realtime-translate,
  up to ten decimals: a price per hour is sent divided by 60, one per second multiplied by 60; with it set and
  `audioInputPerMillionUsd` at 0, audio input tokens are covered by the duration and not billed as text; `audioInputPerMillionUsd`
  and `audioOutputPerMillionUsd` price the audio part of the tokens of realtime and gpt-4o-transcribe models, 0 = billed
  as text tokens; `perImageUsd` is for image models billed per picture, such as DALL·E, and `perMegapixelUsd` for
  image models billed by generated area, such as GDM FLUX (width × height × count); `perPageUsd` is for document
  conversion billed per page or page-equivalent, such as GDM docling; those three omitted on create = 0;
  `cacheWriteInputPerMillionUsd` prices prompt-cache writes (Anthropic `cache_creation_input_tokens`), omitted or null =
  billed at `inputPerMillionUsd`; `source` is read-only: where the price came from, e.g. `models.dev anthropic/claude-opus-4-5`,
  null when an admin entered it)
- `ProviderCapabilities`: `ChatCompletions`, `Embeddings`, `Responses`, `AnthropicMessages`, `Streaming`, `AudioTranscriptions`
  (speech to text), `AudioTranslations` (speech to English text), `AudioSpeech` (text to speech), `Realtime` (live audio
  over WebSocket), `Images` (image generation and editing), `Rerank`, `DocumentConversion`, `Decision` (SystemOne), and
  `Forecast`, `VllmRealtime`. A provider's `capabilities` are what it serves: fixed by its type, except for `OpenAICompatible`, where the
  request's `capabilities` are the endpoints the server offers (see *What a provider serves* in
  [providers and models](providers-and-models.md)). `ModelKind` (models and routes): `Chat`, `Embedding`,
  `Transcription`, `Realtime`, `SpeechTranslation`, `Image`, `Rerank`, `SpeechSynthesis`, `DocumentConversion`,
  `Decision`, `Forecast`. Discovery adds Whisper and `*-transcribe` models as `Transcription`,
  `*realtime-translate*` as `SpeechTranslation`, other `*realtime*` models as `Realtime` and `gpt-image*`, `dall-e*`,
  `flux*`, `imagen*` and `stable-diffusion*` models as `Image`; GDM discovery uses GDM's public catalogue and its
  type/context/price fields, with a built-in map of its current ids as fallback.
- `baseUrl` may carry query parameters (e.g. `?api-version=…` for Foundry Voice Live); they are kept after the path the
  gateway appends. Parameters that look like credentials (`*key*`, `*token*`, `*secret*`, `*auth*`, `sig`, `code`) are refused.
- `Model = { id, providerId, providerName, residency, name, upstreamModel, kind, parameterProfile, contextWindow, isEnabled, features: string[], currentPrice: Price|null, publicName, description|null, autoUpdatePrice, priceMode, priceListKey|null, baseModel|null, residencyOverride|null, publisher|null, requestBaseUrl|null, requestAuthMode|null, rerankBaseUrl|null, maxOutputTokens|null, unlistedSince|null, unlistedAcknowledged, retiresOn|null, retiresOnOverride|null, providerRetiresOn|null }`
  (`unlistedSince`: since when the provider no longer lists the model, null while it does; `unlistedAcknowledged`: an
  admin keeps it as it is; `retiresOn`: the retirement date (`yyyy-MM-dd`), an admin's `retiresOnOverride` when set, else
  `providerRetiresOn`, information only; see [model availability](model-availability.md))
  (`autoUpdatePrice`: the price follows the models.dev list price when listed; `priceMode`: `List` follows the list price of
  `priceListKey`, `Unlisted` is not in the list and priced by hand until it is, `Manual` has automatic prices off for the
  model, its provider or the gateway, or is an Azure deployment other than Claude (priced by hand; the update only fills a
  missing price); `priceListKey`: the model's models.dev entry, `provider/model`, null when it has none; `baseModel`: the
  model behind an Azure deployment, which finds it in the list, and a `claude*` base model on a Foundry provider is sent
  to the resource's Anthropic API; on Bedrock, the model behind an ARN, which decides the API it is called through; `residency`: where the model processes data, its own `residencyOverride` when set, else
  its provider's, as routing, keys' residencies, the PII restriction, the residency ceiling and `/v1/models` use it;
  `publisher`: the publisher of the model behind a Foundry deployment; `requestBaseUrl` and `requestAuthMode`: a Foundry
  reranker's request address and authentication as set, null = derived and the provider's; `rerankBaseUrl`: where a
  reranker of an Azure AI Foundry provider is called, `requestBaseUrl` or else
  `https://<resource>.services.ai.azure.com/providers/<publisher lower case>/v2` (the gateway appends `/rerank`), null when it
  has neither (it is then not routed) or is not such a model)
- `GET /api/models` · `POST /api/models` `{ providerId, name, upstreamModel, kind, parameterProfile, contextWindow?, maxOutputTokens?, isEnabled, features?: string[], price?: Price, autoUpdatePrice?, description?, baseModel?, residency?, publisher?, requestBaseUrl?, requestAuthMode?, retiresOn?, providerRetiresOn? }` (omitted `autoUpdatePrice` = true; `providerRetiresOn`: the `retiresOn` of the discovered model, which the nightly check then keeps up to date; a PUT ignores it)
- `PUT /api/models/{id}` `{ name, upstreamModel, kind, parameterProfile, contextWindow?, maxOutputTokens?, isEnabled, features?: string[], autoUpdatePrice?, description?, baseModel?, residency?, publisher?, requestBaseUrl?, requestAuthMode?, retiresOn? }` (omitted = unchanged; `""` removes `description`, `baseModel`, `publisher`, `requestBaseUrl` or `retiresOn`, the admin's retirement date; `residency` and `requestAuthMode` are replaced like `contextWindow`: null or omitted = the provider's; `maxOutputTokens`, the longest answer the model can give, is replaced like `contextWindow`, null = not known, at most the context window (400 otherwise), filled from models.dev when empty) · `DELETE /api/models/{id}` (409 if used by a route)
  A name that exactly one other provider has, and no route, is answered 409 `{ code: "model_name_shared", name, existing,
  added, routingRules: string[], keys, detail }` on create and rename: from then on clients must call `existing` and
  `added` (both `provider/model`). Repeat with `confirmSharedName: true` to go on; rules and keys that use the plain name
  then get `existing`.
  `requestBaseUrl` and `requestAuthMode` are only for a `Rerank` model of an `AzureAIFoundry` provider (400 otherwise);
  `requestBaseUrl` must be an absolute address on the provider's own resource (the same scheme, port and resource host;
  the resource's `*.openai.azure.com`, `*.cognitiveservices.azure.com` and `*.services.ai.azure.com` names count as one),
  without credentials in it (400 otherwise), because the provider's credential is sent there.
- Models a provider no longer lists ([model availability](model-availability.md)):
  `GET /api/models/unlisted` → `UnlistedModel[]`, most severe first, `UnlistedModel = { id, name, publicName, providerId,
  providerName, upstreamModel, kind, isEnabled, unlistedSince, acknowledged, severity: Critical|Warning|Notice, routes: Use[],
  routingRules: Use[], keys, requests7d }`, `Use = { id, name, isEnabled, hasWorkingTarget }`;
  `POST /api/models/{id}/acknowledge-unlisted` `{ acknowledged }` → `UnlistedModel` (409 while the provider lists it; audited
  as `acknowledge`); `POST /api/models/{id}/enabled`
  `{ enabled }` → `Model`. A listing that adds or removes the flag is audited as `availability` on the model.
- `POST /api/models/{id}/replace` `{ replacementId, updateKeys?: false, dryRun?: false }` → `{ routes: { id, name }[],
  routingRules: { id, name }[], keys: { id, name, team, limit: "Model"|"Provider"|"Residency", updated }[] }`
  ([Replacing a model](providers-and-models.md#replacing-a-model)): moves every route target and routing rule target and
  fallback to the replacement, a working model of the same kind (400 otherwise), and disables the model, in one
  transaction, each change audited. `keys` can use the old model but not the new one, for the reason in `limit`;
  `updateKeys` adds the new model to those with `limit: "Model"` (`updated`). `dryRun` answers the same and changes nothing.
- `GET /api/models/{id}/impact` · `GET /api/providers/{id}/impact` (all the provider's models) → `Impact = { routes: ImpactUse[],
  routingRules: ImpactUse[], keys: { id, name, team, onlyThese }[], keyCount, requests7d }`, `ImpactUse = { id, name,
  isEnabled, works, stops, direct }`: `works` = has a working target now, `stops` = has none without the models, `direct` =
  names a model itself (a rule can also stop through a route). `keys` holds at most 50, those that allow nothing else first.
- **In use.** Deleting a model, or a provider with its models, that a route or routing rule uses, renaming a model or route
  that a rule names, and changing the kind of a model in a route answer 409 `{ code: "in_use", routes: { id, name }[],
  routingRules: { id, name }[], detail }` with everything in the way.
- `GET /api/models/{id}/prices` → `Price[]` · `POST /api/models/{id}/prices` `Price` (effectiveFrom optional = now); 409 while
  the model's `priceMode` is `List`: turn off `autoUpdatePrice` on the model or `autoUpdatePrices` on its provider first.
- `Route = { id, name, description, kind, isEnabled, targets: [{ modelId, modelName, providerName, residency, priority, weight, problem|null }] }`
  (`problem`: why the target does not work now: `ModelDisabled`, `ProviderDisabled`, `ProviderDrained` or `NotListed`)
- `GET /api/routes` · `POST /api/routes` · `PUT /api/routes/{id}` body `{ name, description?, kind, isEnabled, targets: [{ modelId, priority, weight }] }` · `DELETE /api/routes/{id}`

## Routing rules
Concepts, condition language and evaluation order: [routing rules](routing-rules.md). All endpoints require
`gateway-admin`. Mutations are audited (`RoutingRule`: `create`, `update`, `delete`, `reassign`, `reorder`, `deactivate`)
and invalidate the gateway catalogue.
- `RoutingRule = { id, name, description, isEnabled, isTemplate, priority, scope: "Global"|"Department"|"Team"|"VirtualKey", scopeIds: Guid[],
  owners: [{ id, name|null }], isOrphaned, condition, chain, targets: [{ model, weight }], fallbacks: string[], missingModels: string[], unavailableModels,
  validationErrors: [{ message, position|null, length|null }], createdAt, updatedAt }`
  - `name` is the rule's title (the UI labels it *Title*); `description` a short description.
  - `scopeIds`/`owners`: the keys, teams or departments (all of the kind `scope` names) the rule is **shared by**; empty for a global rule. An owner's
    `name` is `null` when it no longer exists.
  - `isOrphaned`: none of the rule's owners exists any more. Such a rule never applies and cannot be enabled until reassigned.
  - `isTemplate`: a shipped example rule (seeded disabled). Editing, enabling or reassigning it makes it an ordinary rule (`isTemplate: false`).
  - `missingModels`: targets or fallbacks that are neither a route alias nor a model. A disabled rule may have them; it cannot be enabled until they exist.
  - `unavailableModels`: `{ model, problem }[]`, targets or fallbacks that exist but get no answer now. `problem` is a route target's, or `RouteDisabled` or `RouteWithoutTarget` for a route.
  - `validationErrors`: why the gateway ignores an enabled rule (empty when valid).
- `GET /api/routing-rules?scope=&scopeId=&orphaned=` (ordered by scope, then priority; `scopeId` returns the rules whose owners include it) · `GET /api/routing-rules/{id}`
- `POST /api/routing-rules` · `PUT /api/routing-rules/{id}` body
  `{ name, description?, scope, scopeIds?: Guid[] (≤1000), isEnabled, priority, condition?, chain, targets: [{ model, weight (1..1000000) }] (1..20), fallbacks?: string[] }`
  → `RoutingRule`. `model` is a route alias or model name. Validation → 400 with field errors (`condition` messages include the character position,
  `targets`, `fallbacks`, `scopeIds`). An **enabled** rule needs at least one owner (all existing), a non-chained enabled rule may only target existing
  names and its fallbacks must exist; a **disabled** rule may name models that do not exist yet and may keep an owner that has been removed (new owners must exist).
  Duplicate owner ids are dropped. Names are unique among global rules, and among rules of one scope that share an owner (409, case-insensitive).
- `PUT /api/routing-rules/{id}/enabled` `{ isEnabled }` → `RoutingRule`. The on/off switch. Turning a rule on checks it as a save would (owners and
  models must exist); otherwise **400** with `detail` "The rule cannot be activated. …" and the field `errors`. Audited as `update`.
- `DELETE /api/routing-rules/{id}` → 204
- `POST /api/routing-rules/{id}/reassign` `{ scope, scopeIds?: Guid[], enable = true }` → `RoutingRule`. Attaches the rule to new teams, departments or keys (at least one, all existing) or makes it global and, by default, enables it (then its models must exist).
- `POST /api/routing-rules/reorder` `{ scope, ruleIds: Guid[] }` → `RoutingRule[]`. Sets priorities 0, 10, 20, … in the given order; every id must belong to that scope (the order is kept per scope, since rules can be shared by several owners).
- `POST /api/routing-rules/validate` `{ condition }` → `{ valid, errors: [{ position, length, message }], variables: string[], available: [{ name, type }] }` (live validation while typing).
- `POST /api/routing-rules/test` (dry run) `{ model, endpoint?, headers?, params?, keyId?, teamId?, departmentId?, budgetUsed?, tokensUsed?, piiDetected?, promptTokens?, seed?, draft?, draftId? }`
  → `{ matched, primaryModel, models: [{ name, exists, type, kind, enabled }], applied: [{ ruleId, name, fromModel, toModel }], chainLimitReached,
  evaluation: [{ ruleId, name, scope, priority, chainStep, model, outcome: "Matched"|"NotMatched"|"Skipped", trace: [{ text, leftValue, result|null }] }],
  ignoredRules, note }`. Evaluates the **stored, enabled** rules. `draft` (a rule as `POST /api/routing-rules` takes it) is tested together with
  them as if it were saved, in the place of the rule `draftId` when that is given; nothing is stored, and a draft that could not be saved is
  refused with the same status and errors as saving it. `keyId` fills in team, department and key name (and the key's rotation lineage);
  usage values that are not supplied are unknown, so conditions using them do not match. `seed` makes weighted choices repeatable.
- **Deleting a team or department that has rules.** `DELETE /api/teams/{id}` and `DELETE /api/departments/{id}` take an optional query parameter
  `routingRules=delete|deactivate`. The team/department is removed from every rule shared with other owners (audited as `update`; those rules keep
  applying to the rest). If it is the **only** owner of some rules and the parameter is missing, the call fails with **409** and
  `{ code: "routing_rules_scoped", choices: ["delete","deactivate"], rules: [{ id, name, isEnabled }], detail }` (only those rules) so the client can ask the user.
  `delete` removes them; `deactivate` disables them with no owners and keeps everything else, so they can be attached to new owners with
  `reassign`. The choice and the delete are saved in one transaction and audited per rule. Any other value → 400.
- **Names in use.** A route alias or model that a rule uses as target or fallback cannot be deleted or renamed (409 naming the rule), whether the rule says `model` or `provider/model`. A name a route has means the route. Conditions that compare `model` with a name are not checked.
- Key rotation: a rule scoped to a key keeps applying to the key that replaced it, like budgets.

## Budgets & alerts
- Cost budgets are in USD, the currency provider prices are in, so what a budget allows does not change with the exchange
  rate; spend is the sum of the usage records' `costUsd`. **Token quotas** (`unit: "Tokens"`) count input plus output
  tokens instead (`limitTokens`, `spentTokens`; their USD fields are 0), optionally only of requests served by providers of
  one `residency` (`OnPrem`, `Eu`, `External`; null = all): the way to share on-prem capacity, whose models cost nothing.
  One cost budget per owner and period, and one token quota per owner, period and residency (409 otherwise).
- `Budget = { id, scope, scopeId, scopeName, limitUsd, period, alertThresholds: number[], isActive, periodStart, periodEnd, spentUsd, percentUsed, unit: "Usd"|"Tokens", limitTokens, spentTokens, residency: DataResidency|null }`
- Budgets and alerts need the role `gateway-admin`, or `department-admin` for their own departments; 403 for others.
- `GET /api/budgets?scope=&scopeId=` · `POST /api/budgets` `{ scope, scopeId, limitUsd, period, alertThresholds, isActive, unit?, limitTokens?, residency? }` · `PUT /api/budgets/{id}` · `DELETE /api/budgets/{id}`
  (`unit` omitted = `Usd`; a token quota needs `limitTokens` > 0; `residency` only on token quotas, 400 otherwise)
- `GET /api/alerts?acknowledged=false` → `[{ id, budgetId, scope, scopeName, thresholdPercent, spentUsd, limitUsd, periodStart, timestamp, acknowledged, spentTokens|null, limitTokens|null }]`
  (token quota alerts have `spentTokens`/`limitTokens` and USD amounts of 0; the alert webhook adds `unit`, `spentTokens`, `limitTokens`)
- `POST /api/alerts/{id}/acknowledge` → 204
- `GET /api/settings/retention` *(gateway-admin)* → `{ usageRetentionDays, auditRetentionDays (null = kept for ever), usageRetainedFrom,
  nextUsageCutoff, nextAuditCutoff, enabled, nextRunAt, running, lastRunAt, lastRunDeleted, lastRunError }` · `PUT /api/settings/retention`
  `{ usageRetentionDays, auditRetentionDays }` (90–3 650; audited as `Settings`) · `POST /api/settings/retention/run` → 202 with the state
  (409 when a run is going; audited as `run`). See *Data retention* in [the runbook](runbook.md). `usageRetainedFrom` is the oldest instant
  usage records cover; `GET /api/usage/summary` returns `monthlyTotalsBefore` when its period reaches before it (usage before that instant
  comes from whole-month totals; `groupBy=day` shows those months as `yyyy-MM`). The CSV export and budget spend use the totals the same way.
- <a id="settings"></a>`GET /api/settings/network` *(gateway-admin)* → `{ trustedProxies: string[], updatedAt, observed: { remoteAddress, forwardedFor } }`
  · `PUT /api/settings/network` `{ trustedProxies: string[] }` *(gateway-admin)*. Trusted reverse proxies: the gateway takes the
  client address from `X-Forwarded-For` only on connections from these addresses (single IPs or CIDR networks, at most 100,
  canonicalised; `/0` networks are refused). `observed` is the connection the admin API saw for this request, to help find
  the proxy's address. Saving is audited (`Settings`) and publishes a configuration change, so the gateways apply it within
  seconds. See *Client addresses and trusted proxies* in [the runbook](runbook.md).
- `GET /api/settings/version` *(gateway-admin)* → `{ version, developmentBuild, checkEnabled, latest: { version, name, url,
  publishedAt } | null, updateAvailable, checkedAt, checkFailed }`. `version` is the running admin API's (`0.0.0-local` for a local
  build: `developmentBuild`, never `updateAvailable`). `latest` is the newest published GitHub release (drafts and pre-releases
  excluded), checked at most every 6 hours (after a failure, again within 30 minutes; `checkFailed` then keeps any earlier result);
  null when the check is off or no release exists. `url` is always a `github.com` link. Browsers never call GitHub.
- `GET /api/settings/model-prices` *(gateway-admin)* → `{ enabled, priceListUrl, lastRunAt, followed, updated, enriched, error, nextRunAt, running, gdmCatalogUrl, gdmCatalogLoadedAt, gdmCatalogError, gdmSekPerUsd, riksbankRateUrl, riksbankSekPerUsd, riksbankRateDate, riksbankRateError, ranElsewhere }`:
  the daily models.dev update. `enabled` is false when `Admin:AutoUpdatePrices` is off or `Admin:PriceListUrl` empty. `followed`
  is the number of models in price mode `List` at the last run, `updated` the prices added (including missing Azure prices), `enriched` the models whose empty
  description, capabilities or context window were filled; these, `lastRunAt` and `error` are those of the admin API instance
  that answered. When another instance did the last run, `ranElsewhere` is true and the figures are 0. `POST /api/settings/model-prices/run` → 202 with the state: downloads the list now and updates in the
  background (409 when a run is going or updates are off). Each added price is audited as `price`, each filled model as
  `update`, by `system:price-list`.
- `GET /api/settings/model-availability` *(gateway-admin)* → `{ enabled, lastRunAt, checked, failed, newlyUnlisted, disabled, error, nextRunAt, running, providers: { id, name, checkedAt|null, error|null }[], ranElsewhere }`:
  the daily check of [model availability](model-availability.md). `enabled` is `Admin:CheckModelAvailability`; the run
  figures are those of the admin API instance that answered (0, with `ranElsewhere` true, when another one did it), `providers` (each provider's last complete listing and last
  failure) come from the database. `POST /api/settings/model-availability/run` → 202 with the state, checking in the
  background (409 when a run is going or the check is off). Changes are audited by `system:model-check`.
- `GET /bff/branding` *(anonymous: the sign-in page shows it)* → `{ organisationName, logoUrl, updatedAt }`;
  `logoUrl` is `/bff/branding/logo?v=<hash>` or null (the built-in icon). `GET /bff/branding/logo` returns the image
  (`image/png`, `image/jpeg`, `image/webp` or `image/svg+xml`; cached for a year when `v` matches the current logo, 404
  without a logo) with `Content-Security-Policy: ... sandbox`. Both are served from a 30-second cache per instance.
  `PUT /api/settings/branding` `{ organisationName }` (at most 80 characters, trimmed; empty shows no name) ·
  `PUT /api/settings/branding/logo` `{ data }` (base64; PNG, JPEG, WebP or SVG by content, at most 256 KB; SVG without
  scripts, event handlers, `javascript:` or `foreignObject`) · `DELETE /api/settings/branding/logo` *(gateway-admin)* →
  the branding as above. Audited (`Settings`; the logo by type, size and SHA-256).
- `GET /api/settings/sign-in` *(gateway-admin)* → `{ authority, clientId, roleClaim, departmentClaim, teamClaim, groupClaim,
  extraScopes, clientSecret: { set, source, setAt, expiresOn, unreadable, locked }, updatedAt }`, where every value but the
  secret is `{ value, source, locked }` and `source` is `deployment` (the admin API's `Oidc:*` configuration; an empty value
  counts as unset), `wizard` (stored in the database) or `default` (the code's default); `locked` is `source == "deployment"`
  (setup mode shows the value and cannot change it). The client secret is never answered: only whether one
  is set, where from, when it was stored and the expiry date entered with it (`expiresOn`, for a stored secret only);
  `unreadable` is true when one is stored that the key ring cannot unprotect (a replaced Data Protection certificate), and
  sign-in is then not configured. Read-only: the stored values change only in setup mode (thekim1/fors#100), which
  audits each change (`Settings`, entity id `sign-in`, with whether a secret is set and when, never the secret) and publishes
  a configuration change. `Oidc:RoleGroups` is always a deployment value. `updatedAt`: when the stored values last changed.
- `GET /api/settings/personal-data` *(gateway-admin)* → `{ builtIn: PiiCategory[], filters: [{ name, pattern, placeholder, mode }], exceptions: string[], updatedAt }`
  · `PUT /api/settings/personal-data` `{ filters, exceptions }` replaces both. `mode` is `Detect` (follow the key's PII policy) or `RecordOnly`. At most 50
  filters and 200 exceptions (an email address, `*@domain` or a phone number). 400 names the field (`filters[0].pattern`), also for a pattern
  that is too slow. Audited (`Settings`); the gateways apply it within seconds. · `POST /api/settings/personal-data/test` `{ text, filters, exceptions }`
  → `{ matches: [{ category, value, recordOnly }], redacted }`: what is found in the text (at most 20 000 characters) with these filters, saved or not; the
  text is neither stored nor logged. See [Personal data](personal-data.md#your-own-filters-and-exceptions).
- `GET /api/settings/request-log` *(gateway-admin)* → `{ active, until, updatedAt }` · `PUT /api/settings/request-log`
  `{ logAllRequests, noTimeLimit }` *(gateway-admin)*. Whether the gateways log successful requests too (normally only refused,
  failed and cancelled ones; every request is a usage record either way). Switched on, it lasts 24 hours unless `noTimeLimit` is
  true; `until` is when it switches itself off (null with `active` = no time limit; `active` is false once it has expired).
  Saving is audited (`Settings`) and publishes a configuration change; the gateways check the end time on every request.
- `GET /api/settings/alerts` *(gateway-admin)* → `{ configured, format: "Json" | "Teams" | "Slack" }`, the gateway's alert webhook as the
  gateway reports it; both null when it cannot be asked. Never the address. `POST /api/settings/alerts/test` *(gateway-admin)* lets the
  gateway send `{ type: "test", occurredAt }` (or the same as a message) at once → `{ delivered, statusCode }`, the receiver's status code or
  null without an answer. 409 without a webhook, 502 when the gateway cannot be asked. Audited (`Settings`, `run`).
- `GET /api/settings/email` *(gateway-admin)* → `{ enabled, host, port, security: "StartTls" | "Tls" | "None", userName, passwordSet, fromAddress, consoleUrl,
  recipients: [{ id, name, addresses: string[], topics: NotificationTopic[] }], updatedAt, lastSentAt, lastFailure: EmailFailure|null, lastFailureAt }`, never the
  password. `NotificationTopic`: `Providers|Budgets|Routing|Models|Keys|Prices`. · `PUT /api/settings/email` with the same values and `password`
  (null keeps the stored one, empty removes it) replaces everything. At most 20 lists of 50 addresses; a list keeps its `id`, null makes a new one. 400 names the
  field (`recipients[0].addresses`); on `password` also when `host`, `port` or `userName` changes without it. · `POST /api/settings/email/test`
  `{ to, …the mail server }` sends a test with these values, saved or not → `{ sent, failure, statusCode }` (the mail server's SMTP code, never its text). Both are audited
  (`Settings`, entity id `email`; lists by number of addresses and domains). See [Email notifications](email-notifications.md).
- Budget alerts are stored once per budget, period and threshold for all gateway instances together, when the stored usage adds up to the threshold: usually
  a second or two after the request that reached it, or some ten seconds later when requests ran on several instances. With `Gateway:AlertWebhookUrl` set, the gateway
  also POSTs each alert once (metadata only, 5 s timeout, no retries) from its own queue of 1 000; when that queue is
  full the alert is stored but not sent (a warning is logged). Body with `Gateway:AlertWebhookFormat` = `Json` (the default;
  `Teams` and `Slack` get a message instead, see [alerts.md](alerts.md)): `{ type: "budget_threshold", scope, scopeId, scopeName,
  thresholdPercent, spentUsd, limitUsd, unit, spentTokens, limitTokens, periodStart }`.
- The same webhook gets `{ type: "provider_account", cause: "credential_rejected" | "out_of_credit", providerId, provider,
  occurredAt }` when a request fails because the provider rejected the stored credential or the account is out of credit, even when
  a fallback answered. Once per provider and cause in 24 hours for all gateway instances together, and again at the next failure
  after a new credential is saved or the circuit is closed. If the webhook does not answer 2xx, a failure 15 minutes later or more
  tries again. Never the provider's error text.

## Usage (metadata only – never prompt/response content)
- `GET /api/usage/summary?from=&to=&groupBy=department|team|key|model|provider|day&departmentId=&teamId=&keyId=&model=&provider=`
  → `{ from, to, totalCostUsd, totalRequests, totalInputTokens, totalOutputTokens, totalErrors, rows: [{ key, label, requests, inputTokens, outputTokens, costUsd, errors, fallbacks }] }`
  - Rows come with the highest cost first; days (Europe/Stockholm, `yyyy-MM-dd`) with the oldest first.
  - Filters as in `/api/usage/requests`: `model` is the requested model, `provider` the provider account name or `-` for requests no provider
    handled. They limit the monthly totals of older months too.
- `GET /api/usage/metrics?from=&to=&bucket=auto|hour|day&departmentId=&teamId=&keyId=&model=&provider=&outcome=&errors=&endpoint=` (any role, own departments)
  → `{ from, to, bucket, timeZone, recordsFrom, totals, buckets: [...], models: [...] }`, the Usage dashboard. Cost is in **USD**.
  - `bucket`: `auto` (default) is `hour` for periods up to two days, else `day`. Hours are cut in UTC, days at Europe/Stockholm midnight
    (`timeZone`). `hour` allows at most 7 days; the period is at most one year (default: the last 30 days). Every bucket in the
    period is returned, empty ones with zeros and `null` timings, so the series have no gaps.
  - Filters: `model` is the requested model (alias or deployment name), `provider` the provider account name or `-` for requests no
    provider handled, `outcome` a `RequestOutcome`, `errors=true` everything that did not succeed, `endpoint` a `GatewayEndpoint` name. Anything else is 400.
  - `totals` and each bucket: `requests`, `successes`, `providerErrors`, `refused` (BudgetExceeded, RateLimited, PiiBlocked,
    Rejected), `cancelled`, `fallbacks` (requests with at least one fallback), `costUsd`, `inputTokens`, `cachedInputTokens`,
    `outputTokens`, `latency` and `overhead` (each `{ avg, p50, p90, p95, p99 }` in ms) and `tokensPerSecond`. `totals` also
    has `cacheHitRate` (cached ÷ input tokens) and `firstToken: { avg, p50, p95 }`; a bucket has `firstTokenAvgMs` and `firstTokenP95Ms`.
  - Timings: `latency` leaves out live audio sessions and requests no provider handled; `overhead` is `latencyMs − upstreamMs`
    for records that have it; time to first token covers streamed answers; `tokensPerSecond` is output tokens ÷ provider time
    over successful requests with output. Percentiles are nearest-rank (`percentile_disc`), over the whole period for `totals`.
  - `models`: `[{ model, requests, costUsd, requestsPerBucket[], costUsdPerBucket[] }]`, the 8 requested models with the most
    requests, then one entry with `model: null` for all others together; the arrays line up with `buckets`.
  - `recordsFrom` is set when the period starts before the oldest kept usage record (data retention): monthly totals have no
    timings or days, so the figures cover only `recordsFrom`..`to`.
- `GET /api/usage/requests?from=&to=&keyId=&teamId=&departmentId=&model=&provider=&outcome=&errors=&page=1&pageSize=50`
  → `{ items: UsageRequest[], total }` where `UsageRequest = { requestId, timestamp, keyPrefix, keyName, teamName, departmentName, endpoint, requestedModel, providerName, upstreamModel, inputTokens, cachedInputTokens, outputTokens, latencyMs, statusCode, outcome, fallbackCount, streamed, piiActionApplied, piiCategories, errorCode, routingRuleId, routingRuleName, costUsd, upstreamMs, timeToFirstTokenMs, guardFlags, providerFirstTokenMs, viaKeyId, runId, step, cacheWriteInputTokens, reasoningTokens, audioInputTokens, audioOutputTokens, images }` (the last five: parts of the input and output tokens and pictures generated, 0 on requests from before they were stored) (`viaKeyId`: the [integration](integrations.md)'s credential key that made the request as this key, `null` otherwise; `runId`, `step`: the client's `x-fors-run-id` and `x-fors-step`) (`routingRuleName`: the routing rule that decided where the request went, `null` when none applied; `upstreamMs`: time spent waiting on providers, failed fallback attempts and a streamed answer included, `null` when no provider was called and for live audio sessions; `timeToFirstTokenMs`: streamed answers only, until the first event reached the client; `providerFirstTokenMs`: streamed answers only, from sending the request to the provider that answered until its first event, without failed fallback attempts, retries or gateway time)
  - Filters: `model` is the requested model; `provider` the provider account name, or `-` for requests no provider handled (as the summary groups them); `outcome` one `RequestOutcome`; `errors=true` keeps only requests that did not succeed (every outcome but `Success`).
- `GET /api/usage/requests/{requestId}` → `UsageRequest` (lookup by `x-request-id` from gateway response)
- `GET /api/usage/missing-costs?from=&to=` *(gateway-admin)* → `{ from, to, models: [{ modelId, model, providerName, requests, beforeFirstPrice, costUsd }] }`:
  requests recorded with no cost although their model charges, with what they would cost; changes nothing. `beforeFirstPrice` of them get
  the model's first price. `from` is never before the oldest kept usage record.
  · `POST /api/usage/missing-costs` `{ from, to, modelIds }` (1–500 models) → `{ requests, costUsd, more }`: fills them in, about 50 000 per call in one
  transaction; call again while `more` is true. A cost that is not 0 is never changed. Audited as `price` on `Usage`. See
  [Requests from before a model had a price](providers-and-models.md#requests-from-before-a-model-had-a-price).
- `GET /api/usage/pii-incidents?from=&to=&keyId=&teamId=&departmentId=&category=&action=&page=1&pageSize=50` (any role, own departments)
  → `{ from, to, items: PiiIncident[], total, totalIncidents, categories: [{ category, requests, occurrences }], actions: [{ action, requests }] }`
  where `PiiIncident = { requestId, timestamp, keyId, keyPrefix, keyName, teamId, teamName, departmentId, departmentName, endpoint, requestedModel, providerName, action, categories: [{ category, count }], outcome, statusCode, routingRuleName, hints }`.
  `hints` are facts that help tell a false positive, from a fixed list (`CheckDigitWrong`, `MaybeTimestamp`, `SharedMailbox`, …; see
  [Real or a false positive?](personal-data.md#real-or-a-false-positive)), never the values.
  An incident is a usage record with PII found (`piiCategories` set), newest first; this includes policy `Allow` (detected and sent on).
  `category` is `Personnummer|Samordningsnummer|Email|Phone|Iban` or the name of an administrator's filter (which may be gone by now), `action` is `Allow|Redact|Block|RerouteToOnPrem` (case-insensitive;
  anything else is 400). `items`/`total` honour every filter; `categories`, `actions` and `totalIncidents` cover the period and the
  department/team/key filters only. Default period: the last 30 days, at most one year. Keys with PII policy `Off` are not scanned and have no incidents.
- `GET /api/usage/export.csv?from=&to=&departmentId=&teamId=&keyId=&model=&provider=` → CSV: ansvarskod, förvaltning, team, nyckel, requests, tokens, kostnad USD.
  Semicolon-separated; cells are quoted only when they contain a semicolon, a quote or a line break. A text cell a spreadsheet would run as
  a formula (starting with a tab or line break, or with `=`, `+`, `-` or `@` after any leading spaces) is prefixed with `'`;
  numbers such as `-1.5` are left as they are. The filters are the summary's; the audit log says which were used. The Data API's CSV (comma-separated) uses the same rule.

## Catalogue (developer portal, any authenticated user)
- `GET /api/catalog` → `{ gatewayBaseUrl, routes: [{ name, description, kind, residencies: DataResidency[], capabilities: ProviderCapabilities[], inputUsdPerMillion, outputUsdPerMillion }], models: [{ name, kind, residency, capabilities, inputUsdPerMillion, outputUsdPerMillion, description|null, features|null }] }`

## Needs attention
- `GET /api/attention` (gateway and department admins) → `AttentionItem[]`, most severe first, everything in one answer:
  `{ kind, severity: "Critical"|"Warning"|"Notice", id, name, context, message, models, failing, retiresOn, expiresAt, alert }`.
  Nothing is stored: an item is there as long as its cause is. A department admin gets only `BudgetAlert` and `KeyExpiring`,
  for their own departments.

| `kind` | `id` | Severity | Also set |
|---|---|---|---|
| `CredentialRejected`, `OutOfCredit` | provider | Critical | Until a new credential is saved or the provider answers again; a day after the last failure at most |
| `CircuitOpen` | provider whose circuit is open for another reason | Critical | |
| `ModelsUnlisted` | provider | Critical when a route or rule fails because of it, else Warning | `models`; `failing`: those routes and rules |
| `RouteFails`, `RuleFails` | route, rule | Critical | Not repeated when `ModelsUnlisted` names it |
| `BudgetAlert` | alert, not acknowledged | Critical at 100 % in the current period, else Warning | `alert`: as in `GET /api/alerts` |
| `EmailFailing` | the empty id, or the department whose recipients were refused | Warning | `message`: the `EmailFailure`; until an email is delivered or the settings are saved |
| `KeyExpiring` | active key that expires within 14 days | Warning | `context`: team; `expiresAt` |
| `ModelRetiring` | enabled model that retires within 60 days, or has | Warning from 30 days before, else Notice | `context`: provider; `retiresOn` |
| `RuleIgnored` | enabled rule the gateway does not use | Warning | `message`: why |
| `RuleMissesModel` | enabled rule that also names models that do not exist | Warning | `models` |
| `RuleNeedsOwner` | rule without an existing owner | Warning when enabled, else Notice | |
| `ModelsUnpriced` | provider | Notice | `models`: enabled, without a price |

## Operations (gateway-admin)
- `GET /api/ops/health` → `{ checkedAt, components: [{ name, status: "Healthy"|"Degraded"|"Unhealthy", description }], versions: { adminApi, gateway: string|null, schema }, usageWriter: { queueDepth, capacity, inFlightRecords, lastWriteAt: string|null, consecutiveFailures, journaledBatches }|null, providers: [{ id, name, type, residency, isEnabled, isDrained, circuitState, requests24h, errorRate24h, providerErrorRate24h, fallbackRate24h, p50FirstTokenMs, p95FirstTokenMs, status, statusReason, recentRequests, recentProviderErrors }] }` (providers sorted by name; `p50FirstTokenMs`/`p95FirstTokenMs` are the provider's time to first token on streamed answers over 24 h, see `/api/ops/providers/stats`; `null` when it streamed none)
  - `requests24h` and `recentRequests`: requests sent to the provider, those that failed there and a fallback then answered included (except rate limits); those also count in the error rates.
  - `errorRate24h`: share of the last 24 h's requests that did not succeed (client errors and cancellations included). `providerErrorRate24h`: only *provider errors*, i.e. outcome `ProviderError` with status ≥ 500 and an error code other than `internal_error` (upstream 5xx, timeouts, broken streams), and failed attempts another attempt followed, except rate limits (`RateLimited`).
  - `status`: `"Healthy"|"Degraded"|"Unhealthy"|"CircuitOpen"|"NoRecentTraffic"|"Disabled"`, computed on every call: `Disabled` if the provider is disabled, else `CircuitOpen` if its circuit is open, else from the last hour (`recentRequests`, `recentProviderErrors`): no requests → `NoRecentTraffic`; fewer than 10 → `Healthy` (too few to judge); otherwise provider error rate ≥ 50 % → `Unhealthy`, ≥ 5 % → `Degraded`, else `Healthy`. `statusReason` is an English sentence for the UI, e.g. `"4 of 40 requests failed at the provider in the last hour (10 %)."`.
- `GET /api/ops/providers/stats?from=&to=&bucket=hour|day` → `{ from, to, bucket: "Hour"|"Day", timeZone, providers: [{ providerId, name, exists, requests, providerErrors, availability, fallbackRate, p50FirstTokenMs, p95FirstTokenMs, causes: [{ cause, count }] }], buckets: [{ providerId, start, requests, providerErrors, errorRate, fallbacks, p50FirstTokenMs, p95FirstTokenMs }] }`
  - `bucket` (case-insensitive) defaults to `hour`; `to` defaults to now and `from` to 24 hours (hour) or 30 days (day) before `to`. `from` is moved back to the start of its bucket and returned. Hour buckets are UTC hours (Stockholm's offset is whole hours, so they are also local hours) and allow at most 7 days; day buckets are Europe/Stockholm days and allow at most 90. Otherwise 400 (`"Hourly buckets allow at most 7 days. Choose day for longer periods."`, `"Choose a time range of at most 90 days."`, `"The end of the time range must be after its start."`, `"The bucket must be hour or day."`).
  - `causes`: every failed attempt at the provider by cause (`CredentialRejected`, `OutOfCredit`, `AccessDenied`, `ModelNotFound`, `RateLimited`, `Timeout`, `ConnectionFailed`, `ServerError`, `InvalidAnswer`, `Misconfigured`), most frequent first. Recorded from 0.16.0; streams that broke off are in `providerErrors` only.
  - `buckets` holds only buckets with traffic (no row means no requests). `providers` is the whole period, most stable first: `availability` (1 − provider error rate) descending, then `p95FirstTokenMs` ascending, then requests. A provider deleted since has `exists: false` and the name recorded with its requests. Provider errors are counted as for `/api/ops/health`; the percentiles are of `providerFirstTokenMs` (streamed answers only: from sending the request to the provider that answered until its first event, so neither the answer's length nor failed fallback attempts count; `null` when the provider streamed nothing); `fallbacks`/`fallbackRate` count requests this provider answered after an earlier candidate failed.
- Gateway status/version/queue are fetched live over `Gateway:OperationsUrl` (HTTPS; defaults to
  `Gateway:BaseUrl`) within five seconds. An unavailable, malformed or unauthenticated probe
  yields an explicit `Unhealthy` gateway component and null version/usageWriter, never fabricated
  values. Probe failures log only a safe reason. `lastWriteAt=null` means no successful writes yet.
- The gateway's metadata-only `GET /health/operations` requires a 30-second timestamp-bound,
  purpose-separated HMAC signature using the shared pepper; it has no admin mutation capability.
  Unsigned/stale/invalid requests are 401. The pepper/signature are never returned to the browser.
  Usage write failures retain the in-flight batch for retry and report Degraded until recovery;
  queue persistence across process/host loss is not guaranteed.
- `POST /api/ops/providers/{id}/circuit` `{ state: "Open" | "Closed" }` → 204 (force open = for 15 min, or until it is closed, the provider is tried only after all others)
- `POST /api/ops/cache/invalidate-keys` → 204 (audited as `invalidate` on `Keys`; the cache invalidations that
  ordinary changes publish are not audited separately)
- `GET /api/ops/config/export` → JSON document (providers without credentials, models, prices, routes, global routing rules)
- `POST /api/ops/config/import` (same JSON) → `{ created, updated, skipped }`; 409 `model_name_shared` as for a new model, unless the model's `configuration` has `confirmSharedName: true`
- Config schema: `{ schemaVersion: 1, providers: [{ configuration: ProviderRequest (without credential),
  credentialEnvironment?: "FORS_PROVIDER_..." }], models: [{ providerName, configuration: ModelRequest,
  prices: Price[] }], routes: [{ name, description, kind, isEnabled,
  targets: [{ modelName, priority, weight }] }], routingRules?: [{ name, description?, isEnabled, priority, condition?, chain,
  targets: [{ model, weight }], fallbacks?: string[] }] }`. Only **global** routing rules are transferred (key/team/department ids differ between
  environments), and not untouched templates (every installation has them); names are matched whatever their case; rules are matched by name, created or updated, never deleted by import, and each is validated like one saved through the API (an invalid rule fails the whole import).
  Documents without `routingRules` (older exports) still import. Changing the kind of a model that a route uses → 409,
  which names the routes (same as `PUT /api/models/{id}`).
  References use stable names; database IDs in model configuration are ignored on import. A model's name is unique per
  provider, so several providers' models may share one; a provider, route, rule or model of one provider given twice → 400.
  Import is transactional, rejects plaintext credentials, preserves existing encrypted credentials when
  a reference is omitted, and never overwrites price history. Environment references must already exist
  in the Admin API process. Export never contains secret values or encrypted credentials.
- `GET /api/audit?page=&pageSize=&entityType=&actor=` → `{ items: [{ id, timestamp, actor, action, entityType, entityId, entityName, details, actorName,
  actorRoles, actorDepartments, sourceAddress, sessionId, requestId, userAgent }], total }`. The `actor` filter (at most 200
  characters, else `400`) keeps the entries whose OIDC subject is that text, or whose recorded name or e-mail contains it,
  ignoring case; `%` and `_` in it are matched as themselves. In an entry, `actor` is the OIDC subject; the
  other actor fields are recorded with each entry: name or e-mail, roles and department codes at the time, the client address
  behind the trusted proxies (`Admin:AuditSourceAddress`: `Full` by default, `Truncated` or `None`), a random session id
  given at sign-in (never the cookie), the request's trace id and the user agent (200 characters). Entries written before
  have them empty. `GET /api/ops/config/export` and `GET /api/usage/export.csv` write an entry with action `export`
  (entity `Config` or `Usage`, with counts or the period and row count).
  - `details` is JSON `{ before, after }` (camelCase, enums as names) with snapshots of the entity's own stored settings,
    never a secret: no derived or volatile values such as `deploymentCount`, `createdAt`, `currentPrice`, `providerName`,
    key `status` or `lastUsedAt`. For a rotation `after` is `{ previousKey, key }`, for a reveal/copy the key's name and
    prefix, for a config import the counts `{ created, updated, skipped }`.
  `entityName` is the name recorded with the entry, else today's; for a budget or alert its owner's; null when there is none.

## Gateway (data plane) – for the developer portal snippets
- Base URL: `{gatewayBaseUrl}/v1`. Auth: `Authorization: Bearer fors-sk-…` (also `x-api-key` / `api-key`).
- `POST /v1/chat/completions`, `POST /v1/embeddings`, `GET /v1/models`, `POST /v1/responses`, `POST /v1/messages` (Anthropic format).
  An answer from `/v1/embeddings` without token counts is charged by the request-size estimate, whichever provider it comes from, as for
  reranking below. For Amazon Bedrock and Google, `input` has at most 2048 texts, as at OpenAI (400 above).
- `GET /v1/fors/context`: what the key is and may use, for integrations; see [integrations](integrations.md#discovery-data-plane).
- `POST /v1/rerank` (optional, Cohere-compatible): `{ model, query, documents: (string | { text })[], top_n?, return_documents? }` →
  the provider's answer unchanged (`results[]` with `index` and `relevance_score`). Only models of kind `Rerank` on
  providers with the `Rerank` capability, or under an Azure AI Foundry provider (called at the model's `rerankBaseUrl`);
  see [reranking](providers-and-models.md#reranking-optional). An answer without token counts (Cohere's `search_units`)
  is charged by the request-size estimate.
- `POST /v1/audio/transcriptions` and `POST /v1/audio/translations` (speech to text, OpenAI format): `multipart/form-data`
  with the recording in `file` and the text fields `model` (a `Transcription` alias or model), `language`, `prompt`,
  `response_format` (`json`, `text`, `srt`, `vtt`, `verbose_json`), `temperature`, `stream`, `timestamp_granularities[]` …;
  every field except `file` and `model` is passed on unchanged. The answer comes back in the provider's format and
  content type. Only providers with the `AudioTranscriptions` capability are used (`AudioTranslations` for `/audio/translations`; an
  OpenAI-compatible server offering transcriptions keeps the translations it had before the capabilities were split).
  Uploads are limited to
  `Gateway:MaxAudioRequestBodyBytes` (26 MB) and held in memory, never on disk. The PII policy scans `prompt`; the
  recording itself counts as an audio attachment, so keys set to `ImagesOnly` or `None` get `attachment_not_allowed`.
  Billing: provider-reported duration (`usage.seconds` or the `duration` of `verbose_json`) × `audioPerMinuteUsd`, plus
  reported tokens × token prices (gpt-4o-transcribe); whatever is not reported is estimated from the file (exact for
  WAV and FLAC, from the bitrate for MP3, 32 kbps otherwise). Usage records carry `audioSeconds`.
- `POST /v1/images/generations` (JSON: `model` an `Image` alias or model, `prompt`, `n`, `size`, `quality`, `response_format` …) and
  `POST /v1/images/edits` (`multipart/form-data`: the pictures in `image` or `image[]`, at most 16, an optional `mask`, and the text
  fields `model`, `prompt`, `n`, `size` …): OpenAI format; every field except the files is passed on unchanged and the answer comes
  back as the provider sent it (`data[]` with `b64_json` or `url`, `usage` for token-billed models). Only providers with the `Images`
  capability are used. Edits are limited to `Gateway:MaxImageRequestBodyBytes` (50 MB for all pictures together) and held in memory,
  never on disk. `stream` is refused with `400 invalid_request`. The PII policy scans the text fields; the pictures count as image
  attachments, so keys set to `None` get `attachment_not_allowed` on edits. Billing: the number of pictures in `data` ×
  `perImageUsd`, plus reported tokens × token prices (gpt-image-1). Image models priced per megapixel are billed
  `size` (WIDTHxHEIGHT, default 1024×1024) × `n` × `perMegapixelUsd`; the requested size is used because GDM bills the
  created pictures' dimensions.
- `POST /v1/audio/speech` (text to speech): JSON `model` (a `SpeechSynthesis` alias or model), `input`, and the
  provider's fields (`voice`, `language`, `normalize`, `trim_silence`). The answer is passed through as binary with the
  provider's content type (`audio/wav` for GDM) and its `X-Audio-Duration-Seconds`,
  `X-Audio-Original-Duration-Seconds` and `X-Audio-Trimmed-Seconds` headers. Only providers with the `AudioSpeech`
  capability are used. Billing: the reported duration × `audioPerMinuteUsd`; without the header the WAV duration is
  read from the bytes.
- `POST /v1/documents/convert` (document conversion): `multipart/form-data` with the documents in `files` and the text
  fields `model` (a `DocumentConversion` alias or model), `to_formats` (repeatable), `quality`, `do_ocr`, `table_mode`,
  `page_range`. The answer is passed through as the provider sent it. Only providers with the `DocumentConversion`
  capability are used. Uploads are limited to `Gateway:MaxDocumentRequestBodyBytes` (100 MB) and held in memory, never
  on disk. Billing: `usage.pages` × `perPageUsd`. Before the answer, `Gateway:DocumentPageEstimate` pages are reserved;
  the actual count is used afterwards, so a document with more pages can exceed a hard budget by the difference. An
  answer without `usage.pages` is charged the estimate. On a GDM provider, `quality=advanced` is billed as the model
  `docling-advanced` (always sent upstream as `docling` with `quality=advanced`); asking a plain `docling` deployment for
  it is refused with 400, and a request policy that asks for it is left out there.
- `POST /v1/systemone` (GDM decisions) and `POST /v1/forecast` (GDM forecasts): the provider's JSON is passed through
  unchanged (apart from the model name) and the answer comes back as sent. Only models of kind `Decision` /
  `Forecast` on providers with the `Decision` / `Forecast` capability are used. Billing: `usage.input_tokens` and
  `usage.output_tokens` × the model's token prices; a forecast's output reservation uses `predictionLength`.
- Live audio: see [below](#live-audio-realtime); GDM's vLLM-protocol live transcription is at `/v1/realtime/gdm`.
- Request headers the gateway reads (not passed to providers): `x-fors-session` (keeps a conversation on one target),
  `x-fors-max-residency` ([residency ceiling](#residency-ceiling-per-request)), `x-fors-on-behalf-of` (an integration's
  credential key makes the request as one of its assigned keys, echoed on the answer), `x-fors-run-id` and `x-fors-step`
  (opaque ids stored on the usage record), `x-fors-stream-cost: 1` (a streamed answer ends with `: fors-cost-usd=…`); see
  [integrations](integrations.md). `x-claude-code-session-id`, which Claude Code sends, is used as `x-fors-session` when there is no other session.
- Anthropic's protocol, on `/v1/messages` and `/v1/messages/count_tokens` ([betas](#anthropic-betas)): of the request, `anthropic-version` (`2023-06-01`,
  the default, or `2026-10-21`), `anthropic-beta` and the query `?beta=true` are sent on to a provider of type Anthropic. No other `anthropic-*` header is:
  `anthropic-workspace-id` and `anthropic-user-profile-id` would choose a workspace, or who is billed, with the gateway's credential. Of the answer, `anthropic-ratelimit-*`,
  `retry-after` (whole seconds) and `x-should-retry` of the provider that answered are passed back, also on a stream and on a refusal; the ids of the
  organisation and workspace and cookies are not. The gateway's own errors on these endpoints have `x-should-retry` too: `true` for what may pass (429, 500, 503 and most 502, 504),
  `false` for the rest, such as `budget_exceeded` or an answer that the content guard withheld.
- `all_providers_failed` has `Retry-After` when every failure that may pass said how long to wait: the shortest of them. On Anthropic's endpoints `x-should-retry` is `false` when no failure
  may pass, as when the provider's credential is rejected or its account has no credit.
- Response headers: `x-request-id`, `x-fors-provider`, `x-fors-model`, `x-fors-residency` (`OnPrem`, `Eu` or `External`: the
  residency of the model that answered, its own or its provider's), `x-fors-fallbacks`, `x-fors-cost-usd`, `x-fors-ignored` (parameters that the model does not have and that were left out, and Anthropic betas that were not sent on),
  `x-ratelimit-limit-requests`, `x-ratelimit-remaining-requests`, `x-fors-budget-remaining-usd`,
  `x-fors-rule` (id(s) of the routing rule(s) that applied; see [routing rules](routing-rules.md)), `x-fors-pii` ([personal data](personal-data.md)), `x-fors-guard` ([content guard](content-guard.md)).
- Every error code with its status and what to do about it: [error codes](errors.md). Error body (OpenAI style): `{ "error": { "message", "type", "code", "request_id", "doc_url" } }` (English `message`;
  `doc_url` is null when `Gateway:PublishApiReference` is off and `Gateway:DocsUrl` points at the gateway itself) with codes
  `invalid_api_key`, `key_expired`, `key_revoked`, `key_disabled` (also when the key's team, department or integration is
  deactivated), `address_not_allowed` (403: the key is restricted to other client addresses), `integration_only` (403: a key
  assigned to an [integration](integrations.md) was presented directly), `delegation_not_allowed` (403: `x-fors-on-behalf-of`
  from a key that is not a credential key, naming a key that is not assigned to its integration, or one that shares no residency with the credential key), `model_not_allowed`, `model_not_found`, `model_ambiguous`, `budget_exceeded`,
  `rate_limited`, `pii_blocked`, `attachment_not_allowed`, `tool_not_allowed`, `storage_not_allowed`, `no_eligible_provider`,
  `max_residency_not_met` (403, see [residency ceiling](#residency-ceiling-per-request)), `context_length_exceeded`,
  `all_providers_failed`, `invalid_request` (also for a body that is not valid JSON or repeats a property, such as two
  `model` fields),
  `service_unavailable` (503 with `Retry-After`: Postgres or Redis cannot be reached, see the
  [runbook](runbook.md#when-postgres-or-redis-is-down), or [large requests](runbook.md#memory-for-request-bodies) take all the memory for them; recorded with outcome `Rejected` when the key is known),
  `internal_error` (500: an unexpected failure inside the gateway; with a valid key it is recorded as usage
  with outcome `ProviderError`, the budget reservation is released and nothing is charged unless a provider had already answered; quote the `request_id`).
- Model names: a model is addressed by its public name (the plain name while one provider has it) or `<provider>/<model>`
  (always). A plain name several providers share, with no route of that name, is refused with 400 `model_ambiguous`
  listing the `<provider>/<model>` choices; the gateway never picks a provider by itself. `GET /api/models` returns each
  model's `publicName`; model names are unique per provider (409 otherwise).
- Fallback and circuit breaker: only to what an admin set up (a route's targets, a routing rule's targets and fallbacks;
  never to another provider's model of the same name). The next one is tried after a transient failure (408, 409, 429, 5xx, timeout,
  connection error, invalid JSON, a stream that is empty or begins with such an error) or a provider configuration failure (upstream 401/402/403/404, an account without credit, `https_required`, `provider_address_not_allowed`,
  `credential_unavailable`, `endpoint_not_supported`). Only transient failures count toward the provider's circuit
  breaker; a rejected credential or an account without credit opens it at once for `CircuitBreaker:AccountPauseDuration`. Other client errors (e.g. 400) are returned to the client, see below.
- `GET /v1/models` lists only aliases and models the key may use and that some endpoint of their kind can reach, by the
  same rule as routing: model and provider enabled and not drained, a provider capability for that endpoint, and the
  key's provider and residency allow-lists, within the request's `x-fors-max-residency` when it sends one (an alias's
  `fors.residencies` then shows only residencies within it). Each entry's `fors` object has `type` (`alias` or `model`),
  `kind`, `residencies` (alias) or `residency` (model; its own when it has one, else its provider's), `context_window`,
  `max_output_tokens`, `features` and `pricing` (`input_per_million_usd`, `cached_input_per_million_usd`,
  `output_per_million_usd`, or null). For an alias the limits are the smallest of the targets the key may use (null when
  one does not know it), the features those all have, and the price the first target's. The answer has an `ETag`; send
  `If-None-Match` to get `304` while nothing changed.

### Residency ceiling per request

A request may lower the residencies it can reach with `x-fors-max-residency: OnPrem | Eu | External` (the
`DataResidency` names, case-insensitive; `OnPrem` < `Eu` < `External`). It never raises them: the residencies used
are the key's allowed residencies, the PII guard's on-prem restriction and the ceiling, intersected. Omit the header for
no ceiling (`Any` is not a value). Anything else, an empty value or two values is `400 invalid_request`: a ceiling the
gateway does not understand is refused, never ignored.

- The ceiling is applied after routing rules and fallback lists are worked out ([routing rules](routing-rules.md)), so
  no rule, fallback, lower-priority target or retry reaches a provider above it. A rule may still choose a model within
  it (its conditions see the header like any header).
- No target of the planned models within the ceiling is configured (for the key's residencies, providers and the
  endpoint) → `403 max_residency_not_met`. Do not retry with a wider ceiling unless the data allows it.
- Targets within the ceiling exist but are disabled or drained → `503 no_eligible_provider` with `Retry-After`: wait
  and retry. Targets that fail are retried and fall back like any request, within the ceiling (`502`/`504` when all fail).
- Every endpoint that reaches a provider applies it, live sessions included (send it on the WebSocket upgrade), and so
  does `GET /v1/models`.
- A key with `requireMaxResidency` refuses requests without the header (`400 invalid_request`), so a client that forgets
  it fails instead of running without a ceiling.
- A target's residency is its model's own when the model has one (`residencyOverride`), else its provider's: an EU
  data zone deployment under an external Foundry provider is within `Eu`, a global deployment under an EU provider is not.
- `x-fors-residency` on the answer says where the request went. A client that must be sure checks it: during a rolling
  update an older gateway instance ignores the request header (and a model's own residency).
- Outgoing requests to providers carry `User-Agent: Fors-LlmGateway/<version>`.
  A provider-side refusal is returned with the provider's status, but only its `message`, `type`, `code` and `param`, in
  the client's error shape (OpenAI, or Anthropic on `/v1/messages` and `/v1/messages/count_tokens`, there with `details.error_code` when the
  provider gave one) with the gateway's `request_id`; the rest of the
  provider's body (inner errors, deployment or organisation names) is dropped, and a body that is not JSON becomes
  *The provider rejected the request.* (`provider_rejected`). The gateway raises three itself, with the field in `param`,
  when it cannot translate a Chat Completions request for the model
  ([table for Claude models](calling-the-gateway.md#claude-models-through-chat-completions)): `unsupported_content` (400: audio,
  video, an OpenAI `file_id`, or a file other than PDF or plain text), `unsupported_parameter` (400: `n: 2`, `functions` …) and
  `invalid_request` (400: a field of the wrong type). The first two are returned only when no other target of the alias can take the
  request. An audio upload with no `file`, or
  one that is not `multipart/form-data`, gets `invalid_request` (400) or `unsupported_media_type` (415); one over the
  limit gets `request_too_large` (413).

### Anthropic betas
A beta opens fields of the Messages API, and some of them reach past what a key may do. So the gateway sends on the betas it knows,
in any dated version, and leaves the others out of `anthropic-beta`. `x-fors-ignored` names those. Anthropic normally refuses a request that uses the fields of such a beta.
A feature that Anthropic has released for a model needs no beta there, so this does not stop it.

| Betas | Sent on |
|---|---|
| `claude-code`, `interleaved-thinking`, `context-management`, `context-1m`, `effort`, `per-turn-control`, `mid-conversation-tool-changes`, `mid-conversation-system-clear-at`, `mid-conversation-output-config`, `thinking-token-count`, `thinking-display-updates`, `advanced-tool-use`, `fine-grained-tool-streaming`, `token-efficient-tools`, `structured-outputs`, `task-budgets`, `extended-cache-ttl`, `output-128k`, `output-300k`, `computer-use`, `dangerous-tool-use`, `afk-mode` | Always |
| `mcp-client`, `code-execution`, `inline-tools` (defines tools, also Anthropic's own, inside `messages`) | With `allowProviderTools` |
| `files-api`, `message-threads` | With `allowProviderStorage` |
| Every other, among them `server-side-fallback` and `advisor-tool` (run another model than the key may use), `fast-mode` (another price) and `compact` (tokens that the usage does not count) | Never |

### Live audio (realtime)
WebSocket endpoints speaking the OpenAI Realtime protocol (JSON events, audio as base64), relayed to the provider:
- `GET /v1/realtime?model=<alias>`: a `Transcription` alias gives a live transcription session, a `Realtime` alias a
  realtime session. Other query parameters are passed on (e.g. `intent=transcription` for OpenAI's transcription
  sessions with gpt-4o-transcribe, in which case the model is not put in the URL), except credentials and `model`.
- `GET /v1/realtime/translations?model=<alias>`: live interpreting with a `SpeechTranslation` alias.
- Upstream URL: the provider's base URL + `/realtime` or `/realtime/translations`, `ws(s)`, with `model=<upstream model>`.
  Only providers with the `Realtime` capability are used. The `OpenAI-Beta` header is passed on; the subprotocol
  `realtime` is accepted.
- Authentication as for HTTP (`Authorization: Bearer …`), so server-side clients only. Everything the HTTP pipeline
  checks is checked before the upgrade, and refusals are ordinary HTTP errors: `invalid_request` (400: not a WebSocket
  request, no `model`, or a model of the wrong kind), `attachment_not_allowed` (the key's `attachmentPolicy` is not
  `Allowed`), `rate_limited` (429: per-minute limit, or the key already has `Gateway:Realtime:MaxSessionsPerKey` open
  sessions), `budget_exceeded` (402), `all_providers_failed` (502/504, after trying each candidate).
- During the session the gateway sends OpenAI-style `error` events `{ type: "error", error: { type, code, message,
  event_id } }` (`event_id` is the client event refused): `model_not_allowed` (an input transcription model that is
  not a `Transcription` alias/model of the session's provider, or whose provider is unavailable or outside the key's
  provider and residency allow-lists), `pii_blocked`, `tool_not_allowed` (an `mcp` tool in `session.update` or
  `response.create` on a key without provider tools), `invalid_request` (binary frame, or a session or conversation event
  that is not valid JSON or repeats a property; it is not passed on),
  `request_too_large` (event over `MaxMessageBytes`; the session is closed with 1009). It ends the session with an
  error event and a close frame on `budget_exceeded` (close 1008; the message names the exhausted budget like the HTTP 402), `session_time_limit` (1000),
  `gateway_shutting_down` (1001) and `provider_disconnected` (1001).
- Usage: one record per session; `streamed` is true, `latencyMs` is the session length, `audioSeconds` the audio
  streamed (provider-reported duration when given, otherwise counted from the appended audio at the session's input
  format), tokens the sum of the provider's usage events. Outcomes: `Success` (closed by either side, time limit or
  shutdown, with `errorCode` `session_time_limit` / `gateway_shutting_down`), `ClientCancelled` (connection dropped),
  `ProviderError` (`stream_interrupted`, or `internal_error` with the usage so far billed), `BudgetExceeded`.
- Settings (`Gateway:Realtime:`): `MaxSessionsPerKey` (20, 0 = no limit; needs the Redis ACL commands `zadd zrem zcard
  zremrangebyscore`, otherwise the limit is not enforced and a warning is logged), `MaxSessionMinutes` (120),
  `BudgetCheckSeconds` (30), `ReserveMinutes` (5), `MaxMessageBytes` (4 MB).

**Attached files.** Files travel inline in the JSON body as content parts; the gateway has no upload endpoint.
The key's `attachmentPolicy` is checked right after the body is parsed, before the PII policy:

| Kind | Chat Completions | Responses | Anthropic Messages |
|---|---|---|---|
| Image | `image_url` | `input_image` | `image` |
| Document | `file` (`file_data` or `file_id`) | `input_file` (`file_data`, `file_id` or `file_url`) | `document`, `container_upload` |
| Audio | `input_audio` | — | — |
| Video | `video_url` | `input_video` | — |

Parts nested inside other content (for example an Anthropic `tool_result`) are found too, and so are Google's files in a tool's result (`extra_content.google.parts`).
Data in an image part counts by its media type: `data:application/pdf;…` is a document. `ImagesOnly` refuses
documents, audio and video; `None` refuses all four. A refused request gets 400 `attachment_not_allowed` and is recorded
with outcome `Rejected`. The PII policy scans text only, never file contents, so a key that must not send personal
data to a provider should use `None`. It cannot stop a client that extracts a file's text itself and sends it as an
ordinary message (common in chat front-ends); the PII policy is what covers that text.

**Provider tools and storage.** Checked after the attachment policy, on Chat Completions, Responses and Anthropic Messages.
Both key settings are off by default:

- `allowProviderTools`: tools the provider runs itself send the conversation to third parties or the internet. Without it
  only client tools are accepted: `function` and `custom` (OpenAI), and Anthropic tools without a type, `custom`, and the
  client-executed `bash_*`, `text_editor_*`, `computer_*` and `memory_*`. Anything else in `tools` (`web_search`,
  `file_search`, `code_interpreter`, `mcp`, `image_generation`, Anthropic `web_search_*`, `web_fetch_*`, `code_execution_*`,
  …), Chat Completions `web_search_options`, and Anthropic `mcp_servers` or `container` get 400 `tool_not_allowed`.
- `allowProviderStorage`: `store: true`, Responses `background: true` and Responses `conversation` keep the conversation at
  the provider; without it they get 400 `storage_not_allowed`, and a Responses request without `store` is sent with
  `store: false` (the Responses API stores by default). `previous_response_id` then only finds responses the provider kept.

Both refusals are recorded with outcome `Rejected` and logged as `gateway.request.refused`.

**Key budgets.** A key can have one budget per period (`Hourly`, `Daily`, `Weekly`, `Monthly`, `Quarterly`, `Yearly`) via `POST /api/budgets` with `scope: "VirtualKey"`; a second budget for the same owner and period returns 409. The gateway enforces every applicable budget (key, team, department) and rejects with 402 when any is exhausted. Hourly windows are aligned to the clock hour. `requestsPerMinute` and `tokensPerMinute` on the key are enforced over a sliding minute: this minute's count plus the previous minute's, weighted by how much of it the last 60 seconds still cover, so a client cannot send twice its limit across a minute boundary (429 `rate_limited` with `Retry-After` when one more fits; token usage is counted after each response; refused requests are not counted).
