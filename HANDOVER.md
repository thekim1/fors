# Handover: Fors

Current state for a fresh agent or developer. History lives in git and [CHANGELOG.md](CHANGELOG.md); the design is in
[docs/architecture.md](docs/architecture.md) and [docs/adr.md](docs/adr.md); the API contract is [docs/admin-api.md](docs/admin-api.md).

## Status

Everything in the original scope and the routing rules feature is implemented, tested and documented.

| Area | State |
|---|---|
| Gateway (data plane), Admin API (BFF, RBAC, CRUD, reports, ops, config import/export, audit), MigrationService, FakeLlm | Done |
| Routing rules (engine, gateway, admin API, admin UI, usage visibility) | Done, see [docs/routing-rules.md](docs/routing-rules.md) |
| Integrations (platforms such as Källa; ADR 020, 021) | Done: phases 1 to 3 (integrations, credential and assigned keys, `/v1/fors/context`, model facts, acting as an assigned key within the credential key's residencies, run metadata, stream cost, the Integration API, the scope `organisation.read`, department member groups; in 0.10.2 the organisation name and Integration API address in the context, and provisioning from a manifest by the migration service or from a preset in the admin console, ADR 022; in 0.11.0 the sign-in provider in the context, manifests without an owner and moving an integration with its credential keys). The contract is `docs/openapi/integrations.json`; `IntegrationContract` (test kit) holds the answers to it, so change both together. Webhooks not planned, see [docs/integrations.md](docs/integrations.md#phases) |
| Setup mode (the admin console's sign-in set in a browser wizard; thekim1/fors#100) | Done in 0.11.0, see [docs/identity-and-roles.md](docs/identity-and-roles.md#setup-mode). A deployment that sets `Oidc:Authority` never sees it. Known gap: the Data API does not follow the wizard (`FORS_DATA_AUTHORITY`) |
| The rename to Fors (gateway) and Källa (RAG platform), licence Apache-2.0 | Done in 0.12.0 (thekim1/fors#114); the old names are accepted until 0.13, see open item 8 |
| Admin UI (`src/admin-ui`) | Done: Vue 3, Pinia, Reka UI, Tailwind v4, English, light/dark/Lumen. Follows Källa's [layout rules](docs/admin-ui.md#layout-rules); the design system and its shared components are copied by Källa (*Shared with Källa* there), so offer a change to them to Källa too |
| Aspire AppHost, Compose publish with mandatory hardening, backup/restore | Done; `deploy/Test-Deployment.ps1` passes |
| Data-plane performance | Benchmarked and optimised, see [docs/performance.md](docs/performance.md) (`benchmarks/Fors.Benchmarks`) |
| Tests | Domain, gateway, admin API, integration (Testcontainers), UI (Vitest) and Playwright e2e (44 tests, own test database via `scripts/Start-E2E.ps1`) all pass |

The project is not a production approval, legal attestation or WCAG certification (see the release gates in
[docs/security-and-compliance.md](docs/security-and-compliance.md)).

## In progress: GDM AI provider (branch `feat/gdm-provider-support`)

Draft PR [thekim1/fors#157](https://github.com/thekim1/fors/pull/157) carries the complete implementation. It is
not merged; only real-GDM verification and the baseline audit remain.

- **Done in this branch:** provider type `Gdm` (`https://ai.gdm.se/api/v1`, Bearer); GDM's public model catalogue
  (`Admin:GdmCatalogUrl`, default `https://ai.gdm.se/`, read with `RSC: 1`, no credential) for model type, context
  window and list price, with a built-in map of the current ids as fallback; `Admin:GdmSekPerUsd` to convert the
  public SEK prices (empty = manual prices); token, per-hour, per-page and per-megapixel prices in the daily price
  update; chat, embeddings, images, rerank, recorded speech to text, text to speech (`/v1/audio/speech`), document
  conversion (`/v1/documents/convert`), SystemOne decisions (`/v1/systemone`), forecasts (`/v1/forecast`) and GDM
  live transcription (`/v1/realtime/gdm`, vLLM protocol, 16 kHz PCM, `transcription.done`); the new
  `AudioTranslations` capability so GDM is not offered a translation endpoint it does not document; per-page and
  per-megapixel price/usage columns (`GdmDocumentConversion`, `GdmImageMegapixels` migrations, retention updated);
  GDM catalogue health in Settings; discovery of GDM's twentieth billing model `docling-advanced` (sent upstream as
  `docling`) so `quality=advanced` can have its own per-page price through a routing rule. Tests:
  `GdmCatalogTests`, `GdmTypeTests`, `RealtimeProtocolTests`, updated domain/provider/price/Data API/retention tests.
- **Next phases:** (1) verify every endpoint and price against a real GDM key and capture fixtures (no key was
  available), including that `docling-advanced` is billed as expected and the public catalogue's model list has not
  changed; (2) consider exposing GDM's Anthropic Messages endpoint through the same provider if callers need it
  (today they can use chat completions); (3) update docs/site screenshots when the UI is final; (4) resolve the
  baseline `Microsoft.Bcl.Cryptography` audit on `main`, run the full gate and mark the PR ready. Advanced document
  conversion needs an admin price and a `params["quality"] == "advanced"` routing rule targeting
  `docling-advanced`; without it, advanced requests use `docling`'s standard price. The realtime endpoint is native
  GDM/vLLM protocol, not OpenAI Realtime; translating it to the OpenAI Realtime event shapes is possible later if
  callers require one endpoint.
- **Important:** GDM's `/api/v1/models` returns only ids. The public catalogue is an undocumented Next.js payload;
  keep it behind `GdmCatalogService` and validate it. It is not a replacement for the pricing API the user has asked
  GDM for. Do not guess an exchange rate. Add a GDM provider or new model kinds only after every instance runs this
  version (older instances do not know `Gdm` or the new kinds). The worktree used for this branch is
  `/home/kim/.local/share/opencode/worktree/fb06d3/gdm-provider-support`; the main checkout has unrelated
  uncommitted UI/docs changes and was left untouched.
- **Verification:** Release build and the backend suites pass (Domain 617, Gateway 512, Admin API 463, Data API
  29, Integration 74). The admin UI lint, typecheck, 407 Vitest tests and production build pass in the scratch copy.
  `scripts/Test-BeforePush.ps1` stops at its .NET vulnerability audit because `Microsoft.Bcl.Cryptography` 10.0.2 has
  advisory GHSA-jhxf-6qff-p2jg; the same failure exists on `main`, so it is not introduced by this branch. The UI
  checks were run separately in a scratch copy (the script stops before them). Keep the PR a draft until that
  baseline audit is resolved and the full gate is green.

## Open items

1. **Screen reader pass: not planned.** Decided 2026-10-10, and again 2026-11-25 when Fors took Källa's layout rule 11 (WCAG 2.2 AA) in its
   automated form only: there are no resources for manual testing with NVDA or VoiceOver. The automated axe (three themes, 1 280 and 390 px, open
   menus, sheets, chips and save bar), focus, heading and name checks remain the evidence. `docs/accessibility-statement.md` keeps saying that no screen reader has been run; an adopter
   who needs that evidence (for example before public use) has to arrange it. Untested areas most likely to need it: `<datalist>` model-name inputs, the
   live regions, focus after drawers and dialogs, the user menu (a menu button), the segmented controls, the `<details>` disclosures and `aria-disabled` move buttons.
2. **Decide:** a duplicate rule name (409) is shown as a form-level message, not on the *Name* field.
3. **Decide:** the "Skip to main content" link is hidden from 768 px (`md:hidden`); the sidebar has about 15 tab stops before `main`. Landmarks are sufficient, but a skip link is cheap.
4. **Test gap:** `DiscoverModelsDialog.vue` has UI tests only for adding and updating Foundry models (`DiscoverModelsDialog.spec.ts`); filters, sorting and price editing are untested (the backend `ModelDiscovery` is covered by `ModelDiscoveryTests`).
5. Prices are not published by Ollama, OpenAI or Anthropic; they are entered manually.
6. **Performance work list:** [docs/performance-improvement-plan.md](docs/performance-improvement-plan.md) (start there). **Current numbers:** the baseline of 2026-11-02 in
   [docs/performance.md](docs/performance.md#results-baseline-2026-11-02) (20 868 streamed messages/s on 4 vCPUs,
   close to linear from 1 to 4 vCPUs, the gateway's own CPU the limit). Re-measure everything in one session (see
   *Measuring* there) and update the baseline, the website (`site/content.mjs`), the platform comparison slides and the
   other docs from it, so numbers never come from mixed runs. Do not keep older figures anywhere.

7. **Integrations:** possible next steps are in *Other platforms later* in [docs/integrations.md](docs/integrations.md)
   (webhooks, a platform-wide cap on acted requests). Decisions for Källa are posted on thekim1/ume-rag-platform#580.
   Department member groups read the token's group claim only (`DepartmentMembership`); a directory lookup for users
   with more groups than fit in a token, and refusing guests or other tenants at sign-in, are not built.

9. **Admin UI layout:** the pages not yet following the [layout rules](docs/admin-ui.md#layout-rules) are listed, with the
   fixes in order, in [docs/admin-ui-layout-audit.md](docs/admin-ui-layout-audit.md) (accepted 2026-11-26 with the
   recommendation of each question; steps done are listed there).

8. **The rename to Fors (0.12.0):** the names from before it are accepted until 0.13 (the upgrade guide's 0.12.0 section).
   Remove them in 0.13: `VirtualKeyHasher`/`DataApiKeyHasher.LegacyKeyPrefix`, `GatewayHeaders.Legacy` (and its
   `Read`/`Write` second name, the `: ume-cost-usd=` comment), `GatewayEndpointInfo.LegacyClientPath`, the `ume` facts
   in `ModelListEndpoint` and in `docs/openapi/integrations.json`, `UME_PROVIDER_` in `ConfigTransfer`, the Portainer
   bootstrap's copy from `ume-certs`/`ume-secrets` with those two volumes, and `deploy/upgrade/` (`LegacyNameTests`
   covers them). Källa follows in thekim1/ume-rag-platform#899.

## Conventions and gotchas

- **Toolchain:** .NET SDK 10.0.403, Aspire CLI 13.6, Node 24, Docker. Windows/PowerShell 5.1 is the primary dev environment (use `;`, not `&&`); WSL works for most things.
- **UI under WSL:** `src/admin-ui/node_modules` holds Windows binaries, so `npm test` / `npm run build` fail in WSL. Copy the UI without `node_modules` to a scratch directory, `npm ci` there and
  `rsync -a --delete --exclude node_modules --exclude dist <repo>/src/admin-ui/ <scratch>/ui/` before each run. Never run `npm ci` in the repo copy. Gate: `npm run lint -- --max-warnings 0`, `npm run typecheck`, `npm test`, `npm run build`.
- **CI minutes are limited:** run `scripts/Test-BeforePush.ps1` before pushing, open pull requests as drafts until the
  change is finished or ready for review, squash-merge (agents: [AGENTS.md](AGENTS.md));
  see *CI and Actions minutes* in docs/local-development.md for what runs when. Give every new job a `timeout-minutes`.
- **Tests:** `dotnet test --solution Fors.slnx` (Microsoft Testing Platform, set in `global.json`); xUnit v3 + Shouldly. Do not assert on the whole content of a shared table or list in
  AdminApi/Gateway tests; assert on your own rows (the AdminApi tests run serially because they share one database).
- **Hot path:** the request handler, adapters, stores and caches are performance-critical. Run the benchmarks (`-- --filter *Pipeline*`, `*Provider*`) and the `audit` before and after changing them,
  and keep "no Postgres on the request path" and the Redis round-trip budget in [docs/performance.md](docs/performance.md) true.
- **Where things live** (see *Code layout* in [docs/architecture.md](docs/architecture.md)):
  - Endpoint semantics (routing name, paths, capability, model kinds, audio/realtime/streaming flags) only in `GatewayEndpoints` (Domain); do not add endpoint switches.
  - Redis keys and channels only in `RedisKeys` (all under `fors:`; the ACL in `deploy/redis/users.acl.example` depends on it).
  - Key rotation lineage and budget spend queries in `GatewayQueries` (Infrastructure), shared by gateway and admin API.
  - Data retention (ADR 016): usage before `GatewaySettings.UsageRetainedFrom` exists only in `UsageMonthlyTotals`. New code that sums
    usage must read totals before that boundary and records from it on (`GatewayQueries.CostsIn`, `UsageQueries.Facts`, the Data API
    aggregate SQL). Only the database function `fors_retention_step` deletes usage, refused-key, alert or audit rows; change it in a new
    migration (`CREATE OR REPLACE`), never by granting `DELETE` to an app role.
  - Gateway-wide settings live in the single `GatewaySettings` row; the gateway reads it with the catalogue (trusted proxies), so a
    change the gateway must see publishes `InvalidationKind.Config`.
  - Provider failures carry a `FailureKind`: only `Transient` counts toward the circuit breaker; `ClientError` is answered without fallback.
  - Every accepted gateway request is accounted exactly once (`RequestAccounting.AccountAsync`); new failure paths must go through it.
    The HTTP, live-session and model-list entry points share their stages through `RequestStages`, not copies.
  - Admin API code is grouped by feature (`src/Fors.AdminApi/<Feature>/`, namespace per folder; see *Code layout*). Endpoints stay
    thin; logic belongs in the feature's service (`OrganisationService`, `KeyService`, `ProviderCatalogService`, `BudgetAdminService`,
    `RoutingRuleService`, `ReportService`, `OperationsService`, `GatewaySettingsService`, ...), request and response records in its
    `*Contracts.cs`. Register a new service in `AdminServices` and map new endpoints from `AdminEndpoints`. `AdminContext` carries the signed-in user (`ctx.Keys()`, `ctx.Teams()`, `ctx.Actor`, `ctx.SaveAsync(...)`):
    never pass a `ClaimsPrincipal` around. Throw `ApiFaultException` (English message) for client errors, a 404 from `NotFound` (`?? throw NotFound.Key()`; an entity
    owned outside the user's departments goes through `OwnerScopeResolver.VisibleOrNotFoundAsync`); audit with the snapshot records in `AuditSnapshots.cs`, never entities.
  - Gateway code is grouped the same way (`src/Fors.Gateway/<Feature>/`: `Requests`, `Authentication`, `Routing`, `Budgets`,
    `Usage`, `Forms`, `Realtime`, `Operations`). Register new services in `GatewayServices`, not in `Program.cs`; all are singletons.
  - Gateway refusals are a `GatewayError` from the catalogue in `GatewayErrors.cs` (status, code, English message); add new ones there, not inline.
  - A new gateway endpoint is one entry in `GatewayEndpoints` (Domain) plus its OpenAPI summary in `GatewayRoutes`; uploads go through
    `MultipartFormReader` with their own `MultipartRules`; provider adapters read complete answers with `ReadCompleteAsync`.
  - Every cost, budget, spend counter and reservation is in USD; there is no other currency (SEK was removed in 0.8.1; its last columns and
    the `ExchangeRates` table were dropped by `DropSekLeftovers`).
  - Web hosts use the ServiceDefaults helpers (`AddForsWebDefaults`/`UseForsWebDefaults`, `UseForsSecurityHeaders`, `ExitIfHealthProbeAsync`); CSV cells go through `CsvCell` (Domain).
  - Options are validated on start (DataAnnotations/`IValidatableObject`) through `AddValidatedOptions<T>(section)` (ServiceDefaults); add a range or `[Required]` with each new setting.
- **Analyzers:** warnings are errors (`AnalysisLevel latest-recommended`, some CA rules in `NoWarn`). Use `[LoggerMessage]` logging.
- **AppHost:** `src/Fors.AppHost`. Stop the exact AppHost (`aspire stop --apphost ...`) before backend builds. File-based AppHosts cannot use `DistributedApplicationTestingBuilder`, hence Testcontainers in the integration tests.
  Never use `dotnet run` for the AppHost. Project-local skills are in `.agents/skills`.
- **Dev secrets:** from the Aspire user-secret store; never print them or save browser auth state. This machine's secrets set `Seed:Enabled=False` and `FakeLlm:Enabled=False`; `scripts/Start-E2E.ps1` overrides both.
- **Moving the AppHost changes the Docker volume identity:** set `DevelopmentVolumes:Postgres` (and `Ollama`) in user secrets to reuse existing data (see README).
- **Compose:** never deploy `deploy/generated/docker-compose.yaml` without `deploy/compose.hardening.yaml`.
- **Playwright:** artifacts (trace, screenshot, video) are off on purpose so show-once keys cannot be captured; the helper paces admin requests to stay under the 120 requests/minute limit.
- **Packages:** central package management in `Directory.Packages.props`. Keycloak hosting exists only as a preview package. The AppHost SDK supplies `Aspire.Hosting.AppHost` implicitly (no PackageVersion for it).
  Testcontainers: use `TestPostgres` from `tests/Fors.TestKit` (image constant, migrate before the host starts); shared test auth, XSRF clients and `CapturingLoggerProvider` live there too.
- **Container images:** the pinned .NET base image digest and container user are in `Directory.Build.targets`; a service opts in with `<ForsServiceContainer>true</ForsServiceContainer>`.
- **C# parser quirk:** `case "x" when a?["b"] is { } y:` fails to parse; use if/else.
- **Icons:** after adding an icon name run `python src/admin-ui/scripts/subset-icons.py` (needs `fonttools[woff]`).
- **Do not log or save** prompts, responses, key plaintext, provider credentials or raw environment snapshots.
