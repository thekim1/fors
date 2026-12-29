# Architecture

## Components and trust boundaries

```mermaid
flowchart LR
  clients[Client applications] -->|HTTPS + virtual key| gateway[Gateway /v1]
  browser[Vue admin browser] -->|HTTPS + BFF cookie + CSRF| admin[Admin API + static SPA]
  admin -->|OIDC code + PKCE| idp[Municipal HTTPS identity provider]
  gateway -->|Verified TLS + restricted ACL| redis[Redis counters / circuits / invalidation]
  admin -->|Verified TLS + restricted ACL| redis
  gateway -->|Verified TLS + gateway DML role| db[PostgreSQL]
  admin -->|Verified TLS + admin DML role| db
  migration[One-shot migrator / DDL role] -->|Verified TLS| db
  gateway -->|HTTPS / residency-filtered| providers[On-prem / EU / external providers]
```

The data plane has no admin endpoints; the control plane never proxies LLM traffic.
Production Vue files are served by Admin API, not a Vite server. No browser OIDC tokens
are saved. Local Aspire uses Keycloak and FakeLlm; production uses an operator-approved
HTTPS IdP and provider configuration. Model IDs, capabilities, parameter profiles,
prices and fallback targets are data-driven.

Compose: `data` is internal and has no DB/cache host ports. `edge` contains the
HTTPS apps (gateway, admin API, Data API) on separate loopback-bound listeners by default. `llm` is a separate
gateway network for provider connectivity; it is not itself an egress firewall. `edge` is an ordinary bridge too: the
admin API (model discovery, prices, the IdP) and the Data API (its token issuer) reach the outside through it. Municipal
firewall/DNS controls must enforce actual allowed destinations, management access and
public exposure. Admin API shares Redis for audited circuit controls/invalidation;
isolating Redis to the gateway alone would break these control-plane functions.

## Request and accounting flow

Client address (from `X-Forwarded-For` only on connections from trusted proxies, held in the catalogue snapshot) ->
HMAC authentication -> key address allow-list -> limits this instance knows are reached (below) -> bounded JSON request -> key attachment policy -> model/endpoint authorization -> Redis
rate limit (sliding minute, requests in progress) -> optional PII policy -> routing rules (optional, see routing-rules.md) ->
residency/capability/context-window route filter -> team and key request policy -> hierarchical budget reservation -> provider
invocation (fallback; the last candidate retried once) -> usage reconciliation -> metadata writer.
The rate limit is checked in Redis when the request is known, in the one round trip a request makes. So that a key over its limit cannot
make the gateway read and parse large bodies for nothing, each instance remembers a refusal until the wait it gave has passed, and counts
the requests in progress of keys with a limit on them: such a request gets its 429 before the body is read. `BodyMemory` limits what all
bodies in progress hold (`Gateway:MaxBufferedBodyBytes`); buffers grow as the bytes arrive, not from `Content-Length`.
When no routing rule can apply to the key (none for the key, its team, its department or globally) and the key has a
rate limit, the budget is reserved together with the rate limit, in one Lua script (`IAdmissionStore`): the model cannot
change, so the estimate is known before routing, at the most expensive target the key may use (the PII restriction and
the context-window filter only narrow them, and the team and key request policy is counted before it is applied). A
rate-limited request still reserves nothing; a request refused after the reservation (PII, content guard, no eligible
target) gives it back when it is accounted. Such a key's exhausted budget is reported (402) before the PII and routing
checks rather than after them.
Fallback occurs for transient failures (408, 409, 429, 5xx, timeouts, connection errors, invalid JSON) and
provider-configuration failures (upstream 401/402/403/404, an account without credit, plain HTTP in production, an undecryptable credential, an
endpoint the provider type cannot serve), never after streaming has sent bytes. `ProviderAdapterBase.OpenStreamAsync` waits
for a stream's first event before the answer starts, and `StreamErrors` turns an error event into the failure its HTTP status would be. Only transient failures count
toward the circuit breaker. A rejected credential or an empty account instead opens it at once for 5 minutes
(`ProviderFailureCauses` decides from the status and the error's code; `CircuitReason` is the value of the circuit's Redis key).
Failed attempts are counted in memory (`FailedAttemptRecorder`) and written every 30 seconds as `FailedAttempts` rows: provider,
model, cause, status and counts, never the provider's error text. A transient failure with `Retry-After`
puts that deployment on a shared cooldown instead (it goes last until then; read in the same Redis `MGET` as the circuits).
Within a priority, targets are ordered by weight, or with `Gateway:LoadBalancing=LeastLoaded` by power of two choices over
per-instance latency, success and in-flight averages (`DeploymentLoad`). Unknown JSON fields pass through;
model parameter rewrites are explicit.
Every request that passes authentication ends in exactly one usage record: an unexpected exception in any later stage
releases the budget reservation, is recorded (outcome `ProviderError`, error `internal_error`; an HTTP request is charged only for an answer a
provider had already given, a live session what it used so far) and answers 500 `internal_error` if nothing was sent yet; a client that leaves, at any
stage, is recorded as 499. When Postgres or Redis is away (`StoreOutage`) and no provider was asked yet, it is instead refused with 503
`service_unavailable` (outcome `Rejected`). A failure before the key is known has nobody to account and is only logged, with the same answer
(`UnexpectedErrorMiddleware`). A shared store that times out during accounting is
logged and the usage record is still written. While the database refuses writes, batches go to the usage journal in Redis
(below), so the queue does not fill; without a journal, or when it is full, a record is dropped (and logged) if the usage
queue stays full for 10 s.
Chat Completions to a Claude model is translated by `AnthropicRequestTranslator` (the answer by `AnthropicTranslator`, a stream by
`AnthropicStreamTranslator`). Claude models take fewer settings with each version and answer the others with a 400, so `ClaudeModel` says what the model behind the
deployment takes. A setting is translated to what comes closest, or left out and named in the header `x-fors-ignored`, which every adapter fills through
`ProviderCall.Ignored`. Only what asks for another kind of answer is refused by name (`ChatContent.IsEssential`,
[table](calling-the-gateway.md#claude-models-through-chat-completions)). A refused request was never sent, so it says nothing about the provider's health, and the next
target gets it. `/v1/messages` and `/v1/responses` are passed on as the client wrote them, without the parameters of a request policy that the model does not take
(`MessagesPolicyParameters`, `ResponsesPolicyParameters`). A policy adds a parameter only to the endpoints that have it, where they have it (`EndpointSettings`). Golden files in `tests/Fors.Gateway.Tests/Golden/claude` show each translation.

With warm caches the request path makes no Postgres calls and one Redis round trip before the first byte (rate limit and
budget reservation in one script, pipelined with circuit state; two when a routing rule can apply to the key, since the
reservation then waits for routing), plus one pipelined round trip for reconciliation after the response. Key and catalogue caches are refreshed in the background when they expire and dropped immediately on an admin
invalidation. Details and benchmarks: [performance.md](performance.md).

**Outages** (the operator's table is in the [runbook](runbook.md#when-postgres-or-redis-is-down)). While Postgres is away, `KeyAuthenticator` keeps
serving cached keys for `Gateway:KeyStaleMinutes`, but only while `IInvalidationBus.IsConnected` says that a revocation would arrive, and
`GatewayCatalog` keeps the last configuration it loaded. While Redis is away (`ISharedStoreHealth`), requests are refused before they are admitted: no
request passes without its budget check. When the Redis connection is back, keys and configuration are dropped once, since changes published
meanwhile are lost.

### Routing rules

Optional administrator-defined rules (see [routing-rules.md](routing-rules.md)) run after the PII policy and before candidate selection. A rule matches on the request
(model name, headers, selected body parameters, key/team/department, budget and token-limit use, PII found, prompt size) and rewrites where it goes: weighted targets,
ordered fallbacks and optional chaining. Rules are stored in Postgres (`RoutingRules`, `RoutingRuleTargets`), compiled once per catalogue snapshot (invalid rules are skipped
and logged), and invalidated like other configuration over the Redis bus (30 s cache as fallback). `IRouteResolver` turns a decision into an attempt list and applies every hard
constraint afterwards, so a rule can never widen a key's access. The matched rule id is returned in `x-fors-rule` and stored on the usage record; credentials and prompt content are never
visible to conditions. The admin API (`/api/routing-rules`) audits every change and offers validation and a dry run.

Budgets are calendar-aligned in Europe/Stockholm; persisted timestamps are UTC. Limits, spend counters and
reservations are in USD (micro-USD in Redis), the currency prices are in, so enforcement does not move with
exchange rates. Reservations atomically check every budget. Rotation shares predecessor budgets and
spend, including grace-period keys. Redis counters rebuild from persisted usage on a
cold start. Pricing uses effective-date USD rates, and every cost is recorded and reported in USD only (SEK was
removed in 0.8.1).

### Simultaneous changes

Everything an admin form edits is `IVersioned`: a `Version` that `EditVersions.Raise` raises on each save and that EF Core checks in the `UPDATE`
(a concurrency token). A form sends the version it was filled with; `AdminContext.EnsureUnchangedAsync` refuses an older one with a 409, and
the token catches two saves at the same instant. Jobs that write to the same rows save their own columns beside an edit
(`AdminContext.SaveObservedAsync`) or do their work again (`DailyJob`). Names that others refer to (providers, models, routes, and the rules that
name them) change one at a time, under a transaction-level advisory lock (`AdminContext.ChangeNamesAsync`), and gateways are told after the commit.
What a client sees is in [admin-api.md](admin-api.md#simultaneous-changes).

Usage records go from the request into a bounded in-memory queue; a background writer copies them to Postgres in batches,
off the request path. **Usage journal** (`Gateway:UsageJournal`, `UsageJournalLoop`/`IUsageJournal`): when Postgres refuses a
batch (`Spill`, the default), the writer puts it in Redis (`fors:usage-journal*`) and keeps draining the queue there, so a
database outage neither drops records nor holds up requests; journaled batches are written when Postgres is back (a
separate loop, every 2 s), deduplicated by request id. A gateway instance that stops leaves its batches behind; after
`AbandonedAfterSeconds` (120) another instance takes them over. `Always` journals every batch before writing it, so a
crash loses nothing; `Spill` has no cost while Postgres is healthy, and a crash then loses at most the batch being written.
The journal is capped (`MaxRecords`, 1 000 000, about 1 GB in Redis); beyond it, and with `Off`, a refused batch is kept in
memory and retried as before. Redis runs without persistence here, so the journal outlives a gateway instance and a
database outage, not a Redis restart. Cold-start budget reconstruction can lag in-flight usage, and streaming estimates can
differ from provider billing; the costs must not be presented as exact invoicing.

**Token quotas.** A budget counts USD (default) or, with `Unit: Tokens`, input plus output tokens, optionally only of
providers of one residency (for on-prem capacity, whose models cost nothing). Both kinds are reserved in the same Redis
script (one amount per counter); a residency quota applies when one of the candidate providers has that residency, and is
charged the actual tokens only when the provider that served the request does (a fallback elsewhere refunds the
reservation). Counters are `fors:spend-tok:*`, seeded from usage records and monthly totals like the USD ones.

### Code layout

- **Gateway.** `GatewayEndpoints` (Domain) is the one table of endpoint semantics: routing name, client and upstream
  path, required capability, model kinds, how the client sends its request (`RequestFormat`), what its usage is estimated
  from (`UsageEstimate`), what the context window limits (`ContextCheck`) and whether it streams. Each kind of client request has
  its entry point (`GatewayRequestHandler` for HTTP, `RealtimeRequestHandler` for live sessions, `ModelListEndpoint`
  for `/v1/models`, `ContextEndpoint` for `/v1/fors/context`, see [integrations](integrations.md)); they share the
  pipeline stages: `RequestAuthenticator` (the key), `RequestAdmission` (rate limits and budget reservation), `RequestRouting` (routing rules and
  candidates), `ProviderOutcomes` (circuits, failed attempts, credentials) and `RequestRefusals` (error answers and their accounting). `GatewayRequestHandler` holds the order of the HTTP pipeline only: `RequestBodyReader` reads
  JSON bodies and uploads, `RequestEstimates` is the one place that estimates usage (for the budget, a client that leaves before the
  answer, and an answer without usage) and `ProviderAttempts` calls the providers and relays the answer. `RealtimeRequestHandler` does the same for a live session up to the point where both sides are
  connected; `RealtimeSessions` then runs it (`RealtimeRelay` passes the events on, `RealtimeEventPolicy` holds the rules for them, `RealtimeMeter`
  counts the usage, `SessionBudget` reserves more on the way). All use the content guard in `ContentGuardStage` and the accounting in
  `RequestAccounting` (one usage record per request). All of them log under the `GatewayRequestHandler` category.
  `ProviderAuth`/`ProviderTransport` hold provider authentication and HTTP details, and `FailureKind` decides fallback
  and circuit breaking. `/v1/models` and realtime input transcription models use the same eligibility rule as routing.
  One folder (and namespace) per concern: `Requests` (the handler and its stages, errors, headers, request id),
  `Authentication` (virtual keys, failed-attempt throttling and recording, client addresses), `Routing` (catalogue, route
  resolution, deployment load, provider credentials), `Budgets` (reservation, alerts), `Usage` (usage writer, metrics),
  `Forms` (multipart uploads), `Realtime` (live audio) and `Operations` (the signed status endpoint for the admin API).
  `GatewayServices` registers every service and `GatewayRoutes` maps the client API.
- **Domain.** Entities in `Entities/`, one file each; the shared enums at the root, grouped by topic (`ProviderEnums`,
  `PolicyEnums`, `BudgetEnums`, `KeyEnums`, `UsageEnums`, `GatewayEndpoint`). Pure logic sits in one folder (and
  namespace) per concern: `Routing` (rule sets, expressions, route selection), `Budgets`, `Usage` (cost, audio duration,
  retention), `Keys` (hashing, rotation), `Pii`, `ContentGuard`, `Providers`, `Requests` (policy, rewriting),
  `Networking` and `Export` (CSV cells). Nothing in Domain touches a database or the network.
- **Infrastructure.** `Persistence` (the `GatewayDbContext`, migrations, shared queries), `Stores` (one file per store:
  its contract, the in-memory version for development and tests, and the Redis version), `Security` (key hashing,
  credential protection, client addresses, security events) and `Providers`: the shared adapter base, transport, SSE and
  usage parsing at the root, and one folder per wire protocol, `Anthropic` and `OpenAI` (the OpenAI-compatible adapter
  and the Responses bridge). A new provider protocol gets its own folder.
- **Data API.** `Authentication` (OAuth client credentials and Data API keys, read logging) and `Feeds` (the endpoints,
  their records and cursor paging); `DataApiServices` registers options, authentication and the per-client rate limit.
- **ServiceDefaults.** What every host shares: telemetry, health endpoints, shutdown drain, error responses, security
  headers, `AddValidatedOptions` (bind and validate on start) and `AddPerMinutePolicy` (fixed one-minute rate limits).
- **Shared.** `RedisKeys` (Infrastructure) lists every Redis key and channel; all live under `fors:`, which the restricted
  ACL in `deploy/redis/users.acl.example` relies on. `GatewayQueries` (Infrastructure) holds the key
  rotation lineage and budget spend queries used by both the gateway and the admin API.
- **Admin API.** One folder (and namespace) per feature: `Organisation`, `Keys`, `Integrations`, `DataAccess`, `Catalog` (providers,
  models, routes; `Catalog/Pricing` for the models.dev and Azure list prices), `Budgets`, `RoutingRules`, `Reports`,
  `Operations`, `Attention` (what needs a decision, gathered from the others), `Settings` and `Setup` (setup mode: the anonymous `/bff/setup` API, its middleware and the test sign-in,
  mapped from `Program.cs` beside the other `/bff` routes). A feature folder holds its `*Endpoints` (routes, roles, OpenAPI text only), its service
  (the logic) and its `*Contracts` (request and response records, which the admin UI's types are [generated from](local-development.md#admin-ui-api-types)). Shared pieces sit in `Common` (`AdminContext`,
  `AdminRequest` validation, `OwnerScopeResolver`, `AdminOptions`), `Auditing` (action and entity names, audit snapshots)
  and `Security` (sign-in, roles and policies, sessions, CSRF, admin activity, rate limiting). `AdminServices` registers
  every service and `AdminEndpoints` maps every feature under `/api`.
- **ServiceDefaults.** `WebDefaults` (`ExitIfHealthProbeAsync`, `AddForsWebDefaults`/`UseForsWebDefaults`,
  `UseForsSecurityHeaders`) and `ApiExceptionHandler` with `ApiFaultException` give the admin API and Data API the same
  JSON, problem responses, security headers and 500 message. API messages are in English.

## Stored and transient data

Postgres stores organization, key HMACs/prefixes, gateway-wide settings (trusted proxies, retention; one `GatewaySettings` row),
monthly usage totals kept after the nightly retention job removes old usage records (ADR 016), encrypted provider credentials,
certificate-protected Data Protection keys, routes/routing rules/prices/budgets, metadata-only usage,
alerts and masked append-only audit entries. Redis stores namespaced numerical counters,
circuit state and invalidation signals. Neither stores conversation content.
Bodies are processed transiently in memory and sent to authorized providers; provider
retention/training behavior is a separate contractual and technical responsibility.

HMAC pepper, Redis/database passwords, OIDC secret and certificates are mounted from
operator-managed per-service secret directories. Certificate/pepper continuity matters:
losing the pepper invalidates existing keys; losing the Data Protection certificate/key
ring makes existing provider credentials and BFF state unreadable.

## Operational surfaces

`/health/live`, `/health/ready`, `/version` are metadata-only. OTel metrics use bounded
labels for request outcomes, providers, endpoints, tokens, cost (`fors.gateway.cost.usd`), duration and queue depth. With `Gateway:GenAiMetrics=true` (off by default: four more histogram
recordings per request) also the OpenTelemetry GenAI semantic-convention metrics (`gen_ai.client.token.usage`,
`gen_ai.client.operation.duration`, `gen_ai.server.request.duration`, `gen_ai.server.time_to_first_token`, with the
catalogue's upstream model name), so standard GenAI dashboards work.
The authenticated ops API displays component status, schema/version, provider statistics,
drain/circuit actions and key-cache invalidation. Reachability is not a successful upstream
inference probe; an idle provider's historical latency is unavailable, not zero.

## Scope and confirmed decisions

Originally approved scope, kept here after the delivery plan was retired. The
[security and compliance](security-and-compliance.md) release gates still apply.

| Topic | Decision |
|---|---|
| Providers | Ollama (local and cloud), Azure OpenAI, Azure AI Foundry, OpenAI, Anthropic, GDM AI, Amazon Bedrock, Google Vertex AI, the Gemini API, generic OpenAI-compatible (vLLM etc.) |
| Hierarchy | Department (förvaltning) -> team -> virtual key, budgets at every level |
| Admin auth | Generic OIDC through a BFF; Keycloak in local run mode, an external HTTPS IdP in production |
| Content logging | Metadata only; prompts and responses are never persisted |
| PII guard | Optional, per key: Off / Allow / Redact / Block / Reroute to on-prem |
| Currency | Prices, costs and budgets in USD |
| Client API | OpenAI `/v1/chat/completions` (SSE), `/v1/embeddings`, `/v1/models`, `/v1/responses`, `/v1/audio/transcriptions` and `/v1/audio/translations` (multipart, held in memory), `/v1/images/generations` and `/v1/images/edits` (JSON; multipart held in memory), `/v1/rerank` (Cohere-compatible, optional), live audio over WebSocket on `/v1/realtime` and `/v1/realtime/translations` (OpenAI Realtime protocol, relayed and metered), `/v1/audio/speech` (binary audio), `/v1/documents/convert` (multipart), `/v1/systemone` and `/v1/forecast` (GDM-compatible JSON), `/v1/realtime/gdm` (GDM/vLLM live transcription); Anthropic `/v1/messages` |
| Budget exceeded | Hard block at 100 %, alerts at configurable thresholds |
| Key rotation | Per rotation: immediate revoke (the API's default), or 24 hours (the admin UI's default) or 7 days of grace |
| Rate limits | Per key (requests and tokens), Redis-backed, Redis secured by default |
| Provider classification | OnPrem / EU / External per provider, optionally per model (ADR 019); drives PII rerouting, key residency limits and the residency ceiling |
| Admin UI | Vue 3 + Pinia + Tailwind CSS v4, English, light/dark/Lumen, accessibility target WCAG 2.2 AA (see the [statement](accessibility-statement.md)) |

Out of scope: semantic caching, an MCP gateway, SSO for gateway clients (keys only),
other currencies than USD, and invoicing integration (CSV export per cost centre instead).

See [ADRs](adr.md), [runbook](runbook.md) and the exact [API contract](admin-api.md).
