# Handover: Fors

Current state for a fresh agent or developer. History lives in git and [CHANGELOG.md](CHANGELOG.md); the design is in
[docs/architecture.md](docs/architecture.md) and [docs/adr.md](docs/adr.md); the API contract is [docs/admin-api.md](docs/admin-api.md).

## Status

Everything in the original scope and the routing rules feature is implemented, tested and documented.

| Area | State |
|---|---|
| Gateway (data plane), Admin API (BFF, RBAC, CRUD, reports, ops, config import/export, audit), MigrationService, FakeLlm | Done |
| Routing rules (engine, gateway, admin API, admin UI, usage visibility) | Done, see [docs/routing-rules.md](docs/routing-rules.md) |
| Integrations (platforms such as Källa; ADR 020, 021) | Done: phases 1 to 3 (integrations, credential and assigned keys, `/v1/fors/context`, model facts, acting as an assigned key within the credential key's residencies, run metadata, stream cost, the Integration API, the scope `organisation.read`, department member groups; in 0.10.2 the organisation name and Integration API address in the context, and provisioning from a manifest by the migration service or from a preset in the admin console, ADR 022; in 0.11.0 the sign-in provider in the context, manifests without an owner and moving an integration with its credential keys). The contract is `docs/openapi/integrations.json`; `IntegrationContract` (test kit) holds the answers to it, so change both together. Webhooks not planned, see [docs/integrations-design.md](docs/integrations-design.md#phases) |
| Setup mode (the admin console's sign-in set in a browser wizard; thekim1/fors#100) | Done in 0.11.0, see [docs/identity-and-roles.md](docs/identity-and-roles.md#setup-mode). A deployment that sets `Oidc:Authority` never sees it. Known gap: the Data API does not follow the wizard (`FORS_DATA_AUTHORITY`) |
| The rename to Fors (gateway) and Källa (RAG platform), licence Apache-2.0 | Done in 0.12.0 (thekim1/fors#114); the old names are refused from 0.16.0 (#172) |
| Admin UI (`src/admin-ui`) | Done: Vue 3, Pinia, Reka UI, Tailwind v4, English, light/dark/Lumen. Follows Källa's [layout rules](docs/admin-ui.md#layout-rules); the design system and its shared components are copied by Källa (*Shared with Källa* there), so offer a change to them to Källa too |
| Aspire AppHost for development, hardened Compose files, backup/restore | Done; `deploy/Test-Deployment.ps1` passes |
| Data-plane performance | Benchmarked and optimised, see [docs/performance.md](docs/performance.md) (`benchmarks/Fors.Benchmarks`) |
| Tests | Domain, gateway, admin API, integration (Testcontainers), UI (Vitest) and Playwright e2e (72 tests, five of them only on a stack in setup mode; in CI through `tests/e2e/run-on-trial-stack.sh`, locally also via `scripts/Start-E2E.ps1`) all pass |

The project is not a production approval, legal attestation or WCAG certification (see the release gates in
[docs/security-and-compliance.md](docs/security-and-compliance.md)).

## GDM AI provider (thekim1/fors#157)

Merged. Provider type `Gdm` with chat, embeddings, images (per megapixel), rerank, speech to text, text to speech,
document conversion (per page; `docling-advanced` is always sent with `quality=advanced`, and plain GDM `docling` never
is: a client that asks for it is refused, and what a request policy asks for is left out), SystemOne, forecasts and GDM live transcription (`/v1/realtime/gdm`, vLLM protocol).
Prices come from GDM's public model status JSON (`GdmCatalogService`, `https://ai.gdm.se/api/model-status`), SEK
converted with `Admin:GdmSekPerUsd`, or per provider at Riksbanken's latest rate (`RiksbankExchangeRateService`,
`riksbankExchangeRate`, off by default; the price list `gdm-riksbank`).

- **Checked with a real key (2026-12-14):** `/api/v1/models` lists the same 20 ids as `/api/model-status`, and chat
  usage parses (GDM sends `prompt_tokens_details: null` and a top-level `reasoning_tokens`; fixture in
  `ProviderUnitTests`).
- **Not yet done:** verify the other endpoints and their billing against a real GDM key and capture fixtures, including how GDM bills `docling-advanced` and whether the public catalogue's model list has changed;
  consider GDM's Anthropic Messages endpoint if callers need it; update docs/site screenshots when the UI is final.
- **Important:** GDM's `/api/v1/models` returns only ids. The model status API is public but undocumented; keep it
  behind `GdmCatalogService` and validate it (the parser still reads the old Next.js page payload too). Do not guess an
  exchange rate: Riksbanken's is used only for providers whose admin turned it on. Add a GDM provider or the new model kinds only after every instance runs this version.
- `Microsoft.Bcl.Cryptography` is pinned to 10.0.16 in `Directory.Packages.props` (and referenced by AdminApi and
  DataApi) for GHSA-jhxf-6qff-p2jg; remove the pin when `Microsoft.IdentityModel.Tokens` depends on a fixed version.

## Amazon Bedrock, Vertex AI and the Gemini API

Provider types `AmazonBedrock`, `VertexAI` and `Gemini` (ADR 023; [Providers and models](docs/providers-and-models.md#amazon-bedrock)). Which of a cloud's APIs serves a
model is decided only in `BedrockEndpoint` and `VertexEndpoint` (Domain); `ProviderViews` gives each deployment what follows from it. The adapters are in
`src/Fors.Infrastructure/Providers/{Amazon,Google}`, and `ProviderAuth.ApplyAsync` signs or fetches tokens for the gateway and for discovery.

- **The Gemini API was tried with a real key (2026-12-27):** chat, streams, tool calls (with and without the thought signature) and their costs, and embeddings. Embeddings go to Google's own
  `:batchEmbedContents`, since the OpenAI-compatible endpoint reports no tokens. It cuts a text that is too long unless `autoTruncate` is false; the gateway does not send that yet.
- **Not done: a call with a real account on Amazon Bedrock and Vertex AI,** and images and PDFs on the Gemini API. Everything was built from the providers' documentation and tested against the shapes it shows, AWS's own test vectors and the providers'
  refusals of made-up credentials. Try with an account, per provider: discovery, a chat, a stream, a tool call, an embedding and what Usage says about them. Least certain: an empty tool result
  through Converse, PDFs on the Gemini API, and the exact words of errors that should name a parameter.
- **A new version of Claude:** see in Anthropic's migration guide what it refuses, and add it to `ClaudeModel` (Domain) and `ClaudeModelTests`. A version it does not know counts as the newest, so
  what one version refused is not sent to the next.
- **A new beta or API version of Anthropic's:** `anthropic-beta` and `anthropic-version` are allowlists (`AnthropicBetas` in Domain, `AnthropicProtocol.Versions`), since a beta can open a way past a
  key's models, tools, storage or costs. Add one after reading what it opens, with the table in [Admin API](docs/admin-api.md#anthropic-betas). What Claude Code sends by default is in `AnthropicBetasTests`.
- **A new parameter in a provider's API** that only one kind of request has: add it to `EndpointSettings` (Domain). Otherwise a request policy that sets it stops the key's other
  requests.
- **A new model family** on Bedrock's OpenAI-compatible API needs a line in `BedrockEndpoint`; until then it is called through Converse. The lists of parameters are in
  `ConverseRequestTranslator` and `GoogleChatRequest`: change the table in [Calling the gateway](docs/calling-the-gateway.md#google-and-amazon-bedrock-models-through-chat-completions) with them.
- Google reads JSON names in camel case too, which would pass by the gateway's limits and permissions, so `GoogleChatRequest` refuses them. Keep that for new endpoints.
- Not built: machine roles and workload identity instead of stored credentials, Google's native `generateContent` API, live audio, and image editing.

## Models a provider no longer offers

Defined in [docs/model-availability.md](docs/model-availability.md): change that page first, then the code
(`src/Fors.AdminApi/Catalog/Availability/`: `ModelListing` decides what counts as listed, `Impact` the severity,
`ModelAvailabilityService` the state changes and actions, `ModelAvailabilityCheck` the nightly run) and the tests
(`ModelAvailabilityTests`; retirement dates in `ModelRetirementTests`). The gateway does not read the flags; a removed model's upstream 404 is already a
`ProviderConfig` failure that falls back to the route's next target. Email notifications tell about them outside the console. Not yet
done: an e2e test of the review dialog.

## Email notifications

[docs/email-notifications.md](docs/email-notifications.md); code in `src/Fors.AdminApi/Notifications/`. `EmailNotifier` emails what is new in
`AttentionService`'s list, so a new `AttentionKind` needs a topic and a text in `EmailText` (a test says so) and then goes out by itself. The
gateway's `AlertNotifier` (Teams, Slack, JSON) is separate. A department's own recipients (`DepartmentEmails`, not on `Departments`: the gateway and Data API roles read that table) are told what
`AttentionService` lists for a department admin of it (`AdminContext.ActAsDepartment`), so scoping is in one place.

## Scheduled jobs in the admin API

A new one derives from `ScheduledJob` (own times, like `RetentionService`) or `DailyJob` (every 24 hours, one instance at a time, last run
in memory) in `src/Fors.AdminApi/Common/Jobs/`: they own the loop, *Run now*, the lock and failures. An exception that leaves a
background service stops the admin API. In the admin UI `useBackgroundRun.ts` shows and follows a run.

## Model discovery

A provider that lists its models in its own way gets a class in `src/Fors.AdminApi/Catalog/Discovery/` that overrides only its
differences from `ProviderModels` (the OpenAI way); `ModelDiscovery` holds what is the same for all. In the admin UI
`useDiscoveredModels.ts` holds the *Discover models* dialog's state and requests, and `discoveredModels.ts` the rules without state.

## Open items

0. **Left from the review of the whole repository** on 2026-12-24 (its nine plans are done, #243-#255):
   - **Decide:** major versions of packages (the .NET 11 ones, Aspire 17, Scalar 3).
   - `deploy/Test-Deployment.ps1` (backup, restore and roles on a running stack) runs in no workflow, and the rolling update in *Deploy end to end* has
     the same build on both sides, so no workflow runs the previous release on a new schema. Done by hand for 0.17.0 (2026-12-25), from 0.16.0,
     0.15.1 and 0.12.2: `compose.trial.yaml` with the old release's images, `init.sql`, `app-roles.sql` and Redis ACL, updated under traffic, with every
     request looked up in the usage records afterwards. Do the same before a release with a migration.
   - A gateway that starts while Postgres is away takes about a minute before it answers at all.
   - Not read in full: the setup wizard, the browser tests, the Kubernetes manifests, the routing expression engine, the Responses bridge, model
     replacement and budget administration.
1. **Screen reader pass: not planned.** Decided 2026-10-10, and again 2026-11-25 when Fors took Källa's layout rule 11 (WCAG 2.2 AA) in its
   automated form only: there are no resources for manual testing with NVDA or VoiceOver. The automated axe (three themes, 1 280 and 390 px, open
   menus, sheets, filter box and save bar), focus, heading and name checks remain the evidence. `docs/accessibility-statement.md` keeps saying that no screen reader has been run; an adopter
   who needs that evidence (for example before public use) has to arrange it. Untested areas most likely to need it: `<datalist>` model-name inputs, the
   live regions, the filter box (a combobox whose choice is announced through `aria-activedescendant`), focus after drawers and dialogs, the user menu (a menu button), the segmented controls, the `<details>` disclosures and `aria-disabled` move buttons.
2. **Decide:** a duplicate rule name (409) is shown as a form-level message, not on the *Name* field.
3. **Decide:** the "Skip to main content" link is hidden from 768 px (`md:hidden`); the sidebar has about 15 tab stops before `main`. Landmarks are sufficient, but a skip link is cheap.
4. Prices are not published by Ollama, OpenAI or Anthropic; they are entered manually.
5. **Performance:** what is left is under *Not done (yet)* in [docs/performance.md](docs/performance.md). **Current numbers:** the baseline of 2026-11-02 in
   [docs/performance.md](docs/performance.md#results-baseline-2026-11-02) (20 868 streamed messages/s on 4 vCPUs,
   close to linear from 1 to 4 vCPUs, the gateway's own CPU the limit). Re-measure everything in one session (see
   *Measuring* there) and update the baseline, the website (`site/content.mjs`), the platform comparison slides and the
   other docs from it, so numbers never come from mixed runs. Do not keep older figures anywhere.

6. **Integrations:** possible next steps are in *Other platforms later* in [docs/integrations.md](docs/integrations.md)
   (webhooks, a platform-wide cap on acted requests). Decisions for Källa are posted on thekim1/ume-rag-platform#580.
   Department member groups read the token's group claim only (`DepartmentMembership`); a directory lookup for users
   with more groups than fit in a token, and refusing guests or other tenants at sign-in, are not built.

8. **Admin UI layout:** every page follows the [layout rules](docs/admin-ui.md#layout-rules) (the audit of 2026-11-26 is
   done and removed). Not checked: the pages as department admin, viewer or team admin, and tables and charts with real
   traffic (the demo scenario in `tests/e2e/specs/demo.spec.ts`).

## Conventions and gotchas

- **Toolchain:** .NET SDK as in `.github/actions/toolchain/action.yml`, Aspire CLI 13.6, Node 24, Docker. Windows/PowerShell 5.1 is the primary dev environment (use `;`, not `&&`); WSL works for most things.
- **UI under WSL:** `src/admin-ui/node_modules` holds Windows binaries, so `npm test` / `npm run build` fail in WSL. Copy the UI without `node_modules` to a scratch directory, `npm ci` there and
  `rsync -a --delete --exclude node_modules --exclude dist <repo>/src/admin-ui/ <scratch>/ui/` before each run. Never run `npm ci` in the repo copy. Gate: `npm run lint -- --max-warnings 0`, `npm run typecheck`, `npm test`, `npm run build`.
- **CI runs once per change:** run `scripts/Test-BeforePush.ps1` before pushing, open pull requests as drafts until the
  change is finished or ready for review, squash-merge (agents: [AGENTS.md](AGENTS.md));
  see *CI and Actions minutes* in docs/local-development.md for what runs when. Give every new job a `timeout-minutes`.
- **Tests:** `dotnet test --solution Fors.slnx` (Microsoft Testing Platform, set in `global.json`); xUnit v3 + Shouldly. Do not assert on the whole content of a shared table or list in
  AdminApi/Gateway tests; assert on your own rows (the AdminApi tests run serially because they share one database).
- **Hot path:** the request handler, adapters, stores and caches are performance-critical. Run the benchmarks (`-- --filter *Pipeline*`, `*Provider*`) and the `audit` before and after changing them,
  and keep "no Postgres on the request path" and the Redis round-trip budget in [docs/performance.md](docs/performance.md) true.
- **Where things live** (see *Code layout* in [docs/architecture.md](docs/architecture.md)):
  - Endpoint semantics (routing name, paths, capability, model kinds, request format, usage estimate, context check, streaming) only in `GatewayEndpoints` (Domain); do not add endpoint switches.
  - Redis keys and channels only in `RedisKeys` (all under `fors:`; the ACL in `deploy/redis/users.acl.example` depends on it).
  - Key rotation lineage and budget spend queries in `GatewayQueries` (Infrastructure), shared by gateway and admin API.
  - Data retention (ADR 016): usage before `GatewaySettings.UsageRetainedFrom` exists only in `UsageMonthlyTotals`. New code that sums
    usage must read totals before that boundary and records from it on (`GatewayQueries.CostsIn`, `UsageQueries.Facts`, the Data API
    aggregate SQL). Only the database function `fors_retention_step` deletes usage, refused-key, failed-attempt, alert or audit rows; change it in a new
    migration (`CREATE OR REPLACE`), never by granting `DELETE` to an app role.
  - Something an admin form edits is `IVersioned`: its request derives from `EditRequest`, its answer has `Version`, its `PUT` calls `EnsureUnchangedAsync`
    and its form uses `useEdited` and `FormError` (*Simultaneous changes* in [docs/architecture.md](docs/architecture.md)). `SimultaneousEditTests` fails for a `PUT`
    without a version. A new column that a job writes goes in `EditVersions.NotInForms`. In `GatewaySettings`, each form has a version column of its own,
    which `app-roles.sql` must let the admin role update.
  - Gateway-wide settings live in the single `GatewaySettings` row; the gateway reads it with the catalogue (trusted proxies), so a
    change the gateway must see publishes `InvalidationKind.Config`.
  - Provider failures carry a `ProviderFailureCause`, which decides the `FailureKind`: only `Transient` counts toward the circuit breaker;
    `ClientError` is answered without fallback; `CredentialRejected` and `OutOfCredit` pause the provider. A provider's error text may quote
    the request: never store or log it, and never let words a client can influence pause a provider (`ProviderFailureCauses`).
  - A usage record names only the last provider tried. Failures before it are in `FailedAttempts` (`FollowedCount`); provider statistics add the two.
  - Every request with an authenticated key is accounted exactly once (`RequestAccounting.AccountAsync`), and an exception that leaves the pipeline is accounted
    by the handler (`RequestRefusals.AccountUnexpectedAsync`); new failure paths must go through one of them.
    Estimates of a request's usage are made only in `RequestEstimates`; a new unit of usage goes there, not in the handler.
    The HTTP, live-session and model-list entry points share their stages (`RequestAuthenticator`, `RequestAdmission`,
    `RequestRouting`, `ProviderOutcomes`, `RequestRefusals`), not copies.
  - Admin API code is grouped by feature (`src/Fors.AdminApi/<Feature>/`, namespace per folder; see *Code layout*). Endpoints stay
    thin; logic belongs in the feature's service (`OrganisationService`, `KeyService`, `ProviderCatalogService`, `BudgetAdminService`,
    `RoutingRuleService`, `ReportService`, `OperationsService`, `GatewaySettingsService`, ...), request and response records in its
    `*Contracts.cs`. Register a new service in `AdminServices` and map new endpoints from `AdminEndpoints`. `AdminContext` carries the signed-in user (`ctx.Keys()`, `ctx.Teams()`, `ctx.Actor`, `ctx.SaveAsync(...)`):
    never pass a `ClaimsPrincipal` around. Throw `ApiFaultException` (English message) for client errors, a 404 from `NotFound` (`?? throw NotFound.Key()`; an entity
    owned outside the user's departments goes through `OwnerScopeResolver.VisibleOrNotFoundAsync`); audit with the snapshot records in `AuditSnapshots.cs`, never entities.
  - Gateway code is grouped the same way (`src/Fors.Gateway/<Feature>/`: `Requests`, `Authentication`, `Routing`, `Budgets`,
    `Usage`, `Forms`, `Realtime`, `Operations`). Register new services in `GatewayServices`, not in `Program.cs`; all are singletons.
  - Gateway refusals are a `GatewayError` from the catalogue in `GatewayErrors.cs` (status, code, English message); add new ones there, not inline.
  - A new gateway endpoint is one entry in `GatewayEndpoints` (Domain) plus its OpenAPI summary in `GatewayRoutes`; an upload is
    a `RequestFormat` with its own `UploadRules` (fields, limit, refusals), read by `MultipartFormReader` into `UploadedFiles`; provider adapters read
    complete answers with `ReadCompleteAsync`.
  - The admin UI's API types are generated: after changing a request or response record of the admin API, run `scripts/Update-ApiTypes.ps1` and commit
    `src/admin-ui/src/api/generated.ts` (`ApiTypesTests` fails otherwise). Describe a field with `<param>` on the C# record. `types.ts` beside it holds the
    UI's names, narrower types, and what the API document leaves out (sign-in and setup, list filters, error bodies).
  - What a model is called, and which model a name leads to, is answered by `ModelNames` in the admin API (`PublicModelNames` in Domain holds the rule it shares with the gateway).
  - A price is copied and compared as `PriceRates` (Domain; `priceDraft.ts` in the admin UI), never field by field. A new way of pricing goes in
    `PriceRates`, `ModelPrice` and `CostCalculator`; tests fail while a copy lacks it. The Data API's `/prices` projection is written out: add it there too.
  - Every cost, budget, spend counter and reservation is in USD; there is no other currency (SEK was removed in 0.8.1; its last columns and
    the `ExchangeRates` table were dropped by `DropSekLeftovers`).
  - A budget's counter also holds what running requests have reserved, so it often says more than was spent. It decides who is let through; that a threshold was
    reached is decided by adding up the usage records (`BudgetAlerts`), in the background.
  - Web hosts use the ServiceDefaults helpers (`AddForsWebDefaults`/`UseForsWebDefaults`, `UseForsSecurityHeaders`, `ExitIfHealthProbeAsync`); CSV cells go through `CsvCell` (Domain).
  - Options are validated on start (DataAnnotations/`IValidatableObject`) through `AddValidatedOptions<T>(section)` (ServiceDefaults); add a range or `[Required]` with each new setting.
- **Analyzers:** warnings are errors (`AnalysisLevel latest-recommended`, some CA rules in `NoWarn`). Use `[LoggerMessage]` logging.
- **AppHost:** `src/Fors.AppHost`. Stop the exact AppHost (`aspire stop --apphost ...`) before backend builds. File-based AppHosts cannot use `DistributedApplicationTestingBuilder`, hence Testcontainers in the integration tests.
  Never use `dotnet run` for the AppHost. Project-local skills are in `.agents/skills`.
- **Dev secrets:** from the Aspire user-secret store; never print them or save browser auth state. This machine's secrets set `Seed:Enabled=False` and `FakeLlm:Enabled=False`; `scripts/Start-E2E.ps1` overrides both.
- **Moving the AppHost changes the Docker volume identity:** set `DevelopmentVolumes:Postgres` (and `Ollama`) in user secrets to reuse existing data (see README).
- **Playwright:** artifacts (trace, screenshot, video) are off on purpose so show-once keys cannot be captured; the helper paces admin requests to stay under the 120 requests/minute limit.
- **Packages:** central package management in `Directory.Packages.props`. Keycloak hosting exists only as a preview package. The AppHost SDK supplies `Aspire.Hosting.AppHost` implicitly (no PackageVersion for it).
  Testcontainers: use `TestPostgres` from `tests/Fors.TestKit` (image constant, migrate before the host starts); shared test auth, XSRF clients and `CapturingLoggerProvider` live there too.
- **Container images:** the pinned .NET base image digest and container user are in `Directory.Build.targets`; a service opts in with `<ForsServiceContainer>true</ForsServiceContainer>`.
- **C# parser quirk:** `case "x" when a?["b"] is { } y:` fails to parse; use if/else.
- **Icons:** after adding an icon name run `python src/admin-ui/scripts/subset-icons.py` (needs `fonttools[woff]`).
- **Do not log or save** prompts, responses, key plaintext, provider credentials or raw environment snapshots.
