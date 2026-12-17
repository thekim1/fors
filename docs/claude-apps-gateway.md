# Claude Code and Claude Desktop: Claude apps gateway beside Fors

**Status: proposal (2026-12-17).** Interactive developers in Claude Code and Claude Desktop reach Claude through Anthropic’s
[Claude apps gateway](https://code.claude.com/docs/en/claude-apps-gateway), hosted by the organisation as a deployment of its own, separate from
Fors. Fors keeps every programmatic and API-token workload: applications such as Källa, multi-tenant agent platforms,
headless CI runs (`claude -p`), Claude Agent SDK services and standalone agents, including when they use Claude models.
The two gateways share the identity provider, provider accounts and monitoring, but not hosts, databases, network zones,
releases or the request path.

What it looks like to administrators and developers: [user flow](claude-apps-gateway-user-flow.md). Routing a developer’s
Claude subscription through Fors was considered and is not pursued: [Claude Code subscriptions](claude-code-subscriptions.md).

Based on Anthropic’s documentation read on 2026-12-16/17 ([gateways](https://code.claude.com/docs/en/gateways),
[overview](https://code.claude.com/docs/en/claude-apps-gateway), [configuration](https://code.claude.com/docs/en/claude-apps-gateway-config),
[rollout](https://code.claude.com/docs/en/llm-gateway-rollout)) and Fors’s `/v1/messages` protocol support. The apps gateway
deployment itself has not yet been piloted.

## Which traffic goes where

| Client / workload | Route | Credential | Paid and governed by |
|---|---|---|---|
| Claude Code (interactive terminal, IDE) and Claude Desktop | Claude apps gateway → Foundry EU or Anthropic API | Corporate OIDC SSO (`/login` device flow; short-lived token, no key on laptops) | The organisation’s provider account, with per-group and per-user spend limits in the apps gateway |
| Claude Team or Enterprise seats, if the organisation allows them | Directly to Anthropic, governed in the Claude admin console | `claude.ai` seat login (enforced with `forceLoginOrgUUID`; consumer Pro/Max logins blocked) | The seats |
| Headless Claude Code (`claude -p` in CI/CD) and Claude Agent SDK services | Fors (`/v1/messages`, `/v1/messages/count_tokens`) → Foundry EU or Anthropic API | Fors virtual key (`fors-sk-…`) per pipeline or service | The organisation’s provider accounts, through Fors budgets, rate limits and residency ceilings |
| Standalone agents on API tokens (LangGraph, OpenHands, Cline, Aider, custom microservices using Anthropic or OpenAI SDKs) | Fors (`/v1/messages`, `/v1/chat/completions`, `/v1/responses`) | Fors virtual key (`fors-sk-…`) per agent | As above, including multi-provider fallback and non-Claude models |
| Multi-tenant internal platforms (Källa, shared agent runners serving several departments) | Fors [Integrations](integrations.md) | One integration `Credential` key + `x-fors-on-behalf-of: <assigned-key-id>` | Each department’s own `Assigned` key (no secret to distribute or leak) and budgets |

The split is by **how the caller authenticates and runs** (interactive human sign-on versus programmatic machine token
versus SaaS seat), not by model vendor: every automated service, CI job and application that uses Claude stays in Fors
with its budgets, rotation lineage, residency rules and policies.

- **Subscriptions and gateways** ([`gateways#subscriptions-and-gateways`](https://code.claude.com/docs/en/gateways#subscriptions-and-gateways),
  [`llm-gateway#subscriptions-and-gateways`](https://code.claude.com/docs/en/llm-gateway#subscriptions-and-gateways)): whenever a gateway
  credential (`ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`, `apiKeyHelper`) or a `claude gateway` sign-in is active,
  requests carry that credential instead of any saved `claude.ai` login on the machine; the user’s subscription is neither
  used nor charged, and usage bills per token to the organisation’s provider account. Only setting `ANTHROPIC_BASE_URL`
  *alone* (with no gateway credential and no company sign-in) keeps a saved `claude.ai` login active, which is why
  subscription forwarding was analysed separately and [not pursued](claude-code-subscriptions.md). The apps gateway itself
  cannot carry a subscription (“[a gateway sign-in takes the place of a Claude for Teams or Enterprise login](https://code.claude.com/docs/en/claude-apps-gateway)”).
- **Local developer subprocesses versus unattended CI/servers** ([CI pipelines and remote machines](https://code.claude.com/docs/en/claude-apps-gateway#ci-pipelines-and-remote-machines)):
  on a developer laptop where `forceLoginMethod: "gateway"` is deployed and the developer has signed in, local `claude -p`
  runs and local Agent SDK subprocesses inherit that machine’s `claude gateway` session and policies automatically (and
  passing `ANTHROPIC_API_KEY` or `ANTHROPIC_AUTH_TOKEN` to `claude` on that machine makes `claude` exit at startup). On
  unattended CI runners, containers and server hosts, `forceLoginMethod` is kept **off** and workloads authenticate to
  **Fors** with a Fors virtual key, because `claude gateway` has no service-token flow.
- **Seats and gateway-locked machines do not mix on one MDM profile** ([`llm-gateway#roll-out-a-gateway`](https://code.claude.com/docs/en/llm-gateway#roll-out-a-gateway)):
  when Claude Desktop is signed in to `claude.ai`, a local Cowork session counts as `"anthropic"` in `allowedProviders`.
  Leaving `"anthropic"` out (`allowedProviders: ["gateway"]`) blocks `claude.ai` Cowork sessions; adding `"anthropic"`
  allows direct egress to Anthropic. If the organisation permits Team or Enterprise seats for specific users, assign those
  machines a separate MDM profile rather than weakening `allowedProviders` on gateway-locked machines.

```mermaid
flowchart LR
    subgraph Developers["Interactive developers"]
        CLI[Claude Code]
        DT[Claude Desktop]
    end
    subgraph Programmatic["Applications & standalone agents"]
        CI["CI (claude -p) & Agent SDK"]
        SA[Standalone API-token agents]
        K["Källa & agent platforms"]
    end
    IdP[(Identity provider)]
    CLI -->|SSO token| AG[Claude apps gateway]
    DT -->|SSO token| AG
    CI -->|Fors key| F[Fors]
    SA -->|Fors key| F
    K -->|Credential key + on-behalf-of| F
    AG -.->|sign-in, groups| IdP
    F -.->|admin sign-in, groups| IdP
    AG --> FD[Foundry EU / Anthropic API]
    F --> FD
    F --> O[Other providers, on-prem models]
    AG --> OT[(OpenTelemetry collector, SIEM)]
    F --> OT
```

## Why beside Fors, not in front of it

- **Anthropic supports and tests this layout.** The apps gateway goes straight to the Anthropic API, Foundry or
  Bedrock, and Anthropic keeps it compatible with each Claude Code release. Behind Fors, a client release can break on
  anything Fors changes or drops: today `anthropic-beta`, error details and model IDs.
- **Fors needs almost no code change.** No header forwarding for Claude Code, no error pass-through, no Claude model
  aliases and no per-developer attribution.
- **Per-developer data stays out of Fors.** The apps gateway has per-user identity, spend limits and telemetry.
  Recording developers in Fors would conflict with [ADR 003](adr.md) (metadata-only accounting), which the
  integrations guide applies as “[ids only: no names, content or user ids](integrations.md#run-metadata)”.
- **No load on Fors** from long agent sessions with large contexts, and no second hop.
- **Fors’s main controls do not suit Claude Code.** PII redaction and request policies rewrite the body, which Claude
  Code does not tolerate, and routing to non-Claude models is useless to a client that only uses Claude.

### What the split gives up

| Compared with one gateway for everything | Made up for by |
|---|---|
| One budget system per department | Spend limits per identity-provider group in the apps gateway, with the same group names as Fors’s [department member groups](identity-and-roles.md); prices aligned (below) |
| One report of all AI spend | Both gateways’ telemetry in the same collector and BI; later, optionally, imported into Fors’s reports |
| Residency routing per request | One upstream per group in the apps gateway, for example Foundry in the EU only |
| PII blocking | Not available, apart from Bedrock guardrails. In code, PII detection mostly gives false positives. |
| One store of provider credentials | Separate keys on the same Foundry or Anthropic accounts, which also separates their costs |

If the organisation requires Fors’s controls on developer traffic, see [In front of Fors instead](#in-front-of-fors-instead).

## The Claude apps gateway

- **Self-hosted, shipped by Anthropic** in the `claude` binary (`claude gateway --config gateway.yaml`). Linux only,
  typically a container; PostgreSQL 11 or later for device sign-in, rate-limit counters, spend and audit. Claude Code
  2.1.195 or later on the server and every developer machine ([prerequisites](https://code.claude.com/docs/en/claude-apps-gateway#prerequisites), [`store`](https://code.claude.com/docs/en/claude-apps-gateway-config#store)).
- **Single sign-on** through an OIDC identity provider (Entra ID, Okta, Google Workspace, Keycloak and others; not SAML
  or LDAP). Developers get short-lived gateway tokens (`session.ttl_hours`, one hour by default) and need no Claude
  account, subscription or API key ([`oidc`](https://code.claude.com/docs/en/claude-apps-gateway-config#oidc), [`session`](https://code.claude.com/docs/en/claude-apps-gateway-config#session)).
- **Upstreams:** the Anthropic API, Amazon Bedrock, Claude Platform on AWS, Google Cloud and Microsoft Foundry, with
  failover. The gateway holds the credentials ([`upstreams`](https://code.claude.com/docs/en/claude-apps-gateway-config#upstreams), [multiple upstreams](https://code.claude.com/docs/en/claude-apps-gateway-config#multiple-upstreams)).
- **Controls:** models and Claude Code settings per identity-provider group (`managed.policies`), per-user and per-group
  spend limits (managed from Claude Desktop by `admin.admin_groups`), telemetry with token counts, model, user and
  latency but no prompt or completion content, and an audit log ([`managed`](https://code.claude.com/docs/en/claude-apps-gateway-config#managed), [`admin`](https://code.claude.com/docs/en/claude-apps-gateway-config#admin),
  [what the organization can see](https://code.claude.com/docs/en/claude-apps-gateway#what-the-organization-can-see)).
- **Surfaces:** Claude Code, and Claude Desktop with an opt-in (`bootstrapUrl`), after which Desktop “[sends model requests
  from every enabled tab through the gateway](https://code.claude.com/docs/en/claude-apps-gateway#connect-claude-desktop)”. Not available through it: server-side web search, Remote Control,
  `/design-sync`, `/import` and service tokens for CI ([availability and limitations](https://code.claude.com/docs/en/claude-apps-gateway#availability-and-limitations)).

### Configuration sketch

Illustrative only; check every key against the [configuration reference](https://code.claude.com/docs/en/claude-apps-gateway-config).

- **Policies:** the first policy that matches a user applies, merged onto the `match: {}` catch-all. A user who matches
  no policy gets every model in the catalogue and no managed settings, so the catch-all is always there
  ([`managed`](https://code.claude.com/docs/en/claude-apps-gateway-config#managed)). `code` is the recommended key for Claude Code settings and needs Claude Code 2.1.296 or
  later on the gateway; `cli` is the legacy key, and a file with both stops the gateway at boot
  ([choose `cli` or `code`](https://code.claude.com/docs/en/claude-apps-gateway-config#choose-cli-or-code)).
- **Foundry:** `use_azure_ad: true` uses the gateway’s managed identity instead of a static key, which does not rotate
  ([Microsoft Foundry](https://code.claude.com/docs/en/claude-apps-gateway-config#microsoft-foundry)). `models` maps the IDs Claude Code sends to the Foundry deployment names
  ([`models`](https://code.claude.com/docs/en/claude-apps-gateway-config#models)).

```yaml
listen:
  port: 8080
  public_url: https://claude-gateway.example.org
oidc:
  issuer: https://login.example.org/realms/org     # the IdP Fors's admin console uses
  client_id: claude-apps-gateway                   # its own client registration
  client_secret: ${OIDC_CLIENT_SECRET}
  allowed_groups: [ai-developers]
session:
  jwt_secret: ${SESSION_JWT_SECRET}
store:
  postgres_url: ${CLAUDE_GATEWAY_DATABASE_URL}     # its own PostgreSQL instance, not Fors's
upstreams:
  - provider: foundry
    name: foundry-eu
    resource: org-ai-swedencentral                 # the resource Fors's Claude deployments use
    auth: { use_azure_ad: true }                   # managed identity in Azure; or api_key, a key of its own, not Fors's
auto_include_builtin_models: false                 # offer only the models listed here
models:
  - id: claude-sonnet-4-6                          # the ID Claude Code sends
    label: Claude Sonnet 4.6
    upstream_model:
      foundry-eu: claude-sonnet-4-6                # the Foundry deployment name, where it differs
admin:
  admin_groups: [ai-gateway-admins]
pricing:
  overrides: []                                    # Fors's catalogue prices, so spend agrees
managed:
  policies:
    - match: { groups: [ai-developers-pilot] }     # the first matching policy, merged onto the catch-all
      code: {}                                     # what differs for this group
    - match: {}                                    # catch-all, last: the base every policy inherits
      code: {}                                     # the security baseline: models, permissions, environment
      desktop: {}                                  # opts Claude Desktop in; without it /user/bootstrap answers 404
telemetry:
  forward_to:
    - url: https://otel.example.org                # the collector Fors exports to
```

Developer machines get, through client-side managed settings: `forceLoginMethod: "gateway"`, `forceLoginGatewayUrl`,
`parentSettingsBehavior: "merge"` and `allowedProviders: ["gateway"]` (Claude Code 2.1.285 or later), which makes Claude Code
refuse any other destination ([client-side managed settings](https://code.claude.com/docs/en/claude-apps-gateway-config#client-side-managed-settings),
[`allowedProviders`](https://code.claude.com/docs/en/settings-reference#allowedproviders)). Leave `forceLoginMethod` and `forceLoginOrgUUID` out of
`gateway.yaml`’s own `managed.policies` block (putting them there makes some signed-in sessions exit at startup;
[Claude apps gateway overview](https://code.claude.com/docs/en/claude-apps-gateway)), and keep `allowedProviders`, `forceLoginMethod` and
`forceLoginGatewayUrl` off the gateway host and off unattended CI runners (`claude gateway` refuses to run with
`allowedProviders`, and CI jobs authenticating with `ANTHROPIC_API_KEY` exit at startup if `forceLoginMethod: "gateway"` is
present). Claude Desktop gets `bootstrapUrl` (`<public_url>/user/bootstrap`) in its managed configuration, and the
policy opts its users in with a `desktop` key. `bootstrapUrl` puts Desktop in third-party mode, but users can still
choose a Claude.ai sign-in at the login screen; `deploymentMode: "3p"` (Claude Desktop 4.16336.0 or later; for older
versions `disableDeploymentModeChooser: true`) removes that choice. Both are MDM keys ([Desktop configuration](https://claude.com/docs/third-party/claude-desktop/configuration#deploymentmode)).
See [connect Claude Desktop](https://code.claude.com/docs/en/claude-apps-gateway-config#connect-claude-desktop-to-a-claude-apps-gateway),
[Claude Desktop overlay](https://code.claude.com/docs/en/claude-apps-gateway-config#claude-desktop-overlay)).

## What is shared with Fors

The two are compatible where it helps operations, and kept apart where coupling would add risk (see
[Deployment](#deployment)).

| Shared | How | Fors delivers |
|---|---|---|
| Identity provider | The one Fors’s admin console uses (Keycloak, Entra ID, AD FS with OIDC), a separate client registration ([`oidc`](https://code.claude.com/docs/en/claude-apps-gateway-config#oidc)) | Documentation; for Keycloak a client in the realm export (`deploy/keycloak`) |
| Groups | The same group names for the apps gateway’s policies and spend limits as for Fors’s department member groups | Documentation |
| Provider accounts | The same Foundry resources and regions as Fors’s Claude deployments, separate keys | Documentation |
| Prices | [`pricing.overrides`](https://code.claude.com/docs/en/claude-apps-gateway-config#pricing) set from Fors’s catalogue | Later, optionally: an admin export of Fors’s Claude prices as that YAML |
| Deployment conventions | The same tooling (Compose or Kubernetes), secrets handling and runbook style, as a separate deployment | A standalone example in `deploy/claude-apps-gateway/`, outside Fors’s stack and release bundle |
| Monitoring | The same OpenTelemetry collector and SIEM destination ([`telemetry`](https://code.claude.com/docs/en/claude-apps-gateway-config#telemetry)) | An example in `deploy/otel` |
| Reports | Telemetry in the same BI as Fors’s Data API | Later, optionally: import the apps gateway’s usage as external usage in Fors’s reports |

## Standalone agents, CI (`claude -p`) and the Claude Agent SDK

Interactive OIDC device login does not work in unattended CI pipelines, background workers or standalone agent
containers, and Anthropic’s terms prohibit running Agent SDK or third-party automation products on consumer OAuth
subscriptions ([authentication and credential use](https://code.claude.com/docs/en/legal-and-compliance#authentication-and-credential-use)).
All programmatic agent traffic therefore runs through **Fors**:

- **Protocol compatibility in Fors.** On native `/v1/messages` and `/v1/messages/count_tokens` calls (against both direct
  Anthropic accounts and Claude deployments on Azure AI Foundry via [FoundryEndpoint.AnthropicView](../src/Fors.Domain/Providers/FoundryEndpoint.cs)),
  Fors forwards `?beta=true`, client `anthropic-*` protocol headers (`anthropic-beta`, `anthropic-version`), SSE `ping`
  events, `retry-after` (normalised to integer seconds), `x-should-retry`, `anthropic-ratelimit-*` response headers and
  sanitized `error.details`, and records cumulative `message_delta` token updates from server-side tool loops. Fors’s own
  non-retryable refusals (`400`, `401`, `402 budget_exceeded`, `403`, `404`) set `x-should-retry: false` so autonomous
  agents stop immediately instead of burning retries.
- **Connecting unattended `claude -p` or a deployed Claude Agent SDK service to Fors** (on CI runners or server containers
  without `forceLoginMethod: "gateway"`):
  ```bash
  export ANTHROPIC_BASE_URL="https://llm.example.org"
  export ANTHROPIC_API_KEY="${FORS_VIRTUAL_KEY}"
  export CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1
  ```
  Even if a machine had a saved `claude.ai` login, setting `ANTHROPIC_API_KEY` (or `ANTHROPIC_AUTH_TOKEN`) ensures the
  subscription login is never sent or charged ([subscriptions and gateways](https://code.claude.com/docs/en/gateways#subscriptions-and-gateways)).
  Fors automatically reads `x-claude-code-session-id` for prompt-cache session affinity across equal-priority deployments
  when `x-fors-session` is omitted. (On a developer’s own signed-in workstation, local `claude -p` and Agent SDK
  subprocesses use that workstation’s `claude gateway` session instead; do not set `ANTHROPIC_API_KEY` for `claude` on a
  machine with `forceLoginMethod: "gateway"`.)
- **Connecting standalone multi-model agents** (LangGraph, OpenHands, Cline, Aider, PydanticAI, Semantic Kernel): point
  Anthropic-protocol agents at `/v1/messages` and OpenAI-protocol agents at `/v1/chat/completions` or `/v1/responses`.
  Send `x-fors-session: <conversation-or-task-id>` for rendezvous-hashed prompt-cache stickiness across deployments (when
  `x-claude-code-session-id` is not already present), `x-fors-run-id` and `x-fors-step` to attribute multi-step agent runs
  without storing user PII ([ADR 003](adr.md)), and `x-fors-max-residency: Eu` (or `OnPrem`) when a run handles restricted
  data ([ADR 018](adr.md)).
- **Key settings for standalone agents:**
  - Always set a per-key daily or monthly USD **budget**, **`MaxConcurrentRequests`** and **`TokensPerMinute`** so a
    runaway agent loop is cut off cleanly with `402 budget_exceeded` (`x-should-retry: false`) or `429 rate_limited`.
  - Scope **`AllowedModels`** (or route aliases) and **`AllowedResidencies`** (and IP allowlists where runners have fixed
    egress addresses).
  - For Claude Agent SDK and `claude -p` keys, leave body-mutating policies off: use `PiiPolicy.Off` or `PiiPolicy.Block`
    (never `Redact`), and leave `RequestPolicy.SystemPrompt` empty so `system[0]`, signed thinking blocks and prompt-cache
    prefixes are never altered. Keep `AllowProviderTools` off unless server-side web search or code execution is approved
    for that key.
- **Multi-tenant agent platforms:** when an internal platform runs agents on behalf of several departments (just as Källa
  runs chatbots), register the platform as an [Integration](integrations.md) ([ADR 020](adr.md)–[022](adr.md)). The
  platform holds one `Credential` key and passes `x-fors-on-behalf-of: <assigned-key-id>` per agent; each department owns
  its agents’ `Assigned` keys, budgets and kill-switches with zero secrets distributed per agent.

## Deployment

### Separate from Fors

The apps gateway runs as its own deployment, not on Fors’s server or in Fors’s Compose stack:

- **Different risk.** The apps gateway pushes settings that can run commands on developer machines; Anthropic compares
  control over it to control over your MDM ([threat model](https://code.claude.com/docs/en/claude-apps-gateway-deploy#threat-model-summary)). Fors holds every provider
  credential for the organisation’s applications. On one host, a compromise of either reaches both.
- **Different callers and network zones.** Developer laptops, and their browsers for sign-in, must reach the apps gateway
  on a private address ([choose an address](https://code.claude.com/docs/en/claude-apps-gateway-deploy#choose-an-address-for-the-gateway)); Fors is called by application servers.
- **Different release cadence.** The apps gateway is the `claude` binary and follows Claude Code’s releases. Fors has its
  own release bundle, hardening and rolling updates. Neither should need the other’s deployment touched to upgrade.
- **Licensing.** Fors does not ship Anthropic’s binary; keeping the apps gateway out of Fors’s release bundle keeps
  that clear.
- **Availability and load.** Claude Code has no fallback with `allowedProviders: ["gateway"]`, and agent sessions stream
  for minutes. Neither gateway’s maintenance or load should affect the other.
- **Its own database.** A database on Fors’s PostgreSQL server would tie maintenance windows, backups and upgrades
  together, and give a third-party binary DDL rights there (it runs its own migrations). Anthropic notes that the
  smallest managed PostgreSQL tier works ([`store`](https://code.claude.com/docs/en/claude-apps-gateway-config#store), [Postgres](https://code.claude.com/docs/en/claude-apps-gateway-deploy#postgres)).

| Kept separate | Shared |
|---|---|
| Host, VM or container environment | Identity provider (separate client registration) |
| PostgreSQL instance | Group names, aligned with Fors’s departments |
| Network zone, ingress and host name | OpenTelemetry collector and SIEM destination |
| Provider keys | Provider accounts (Foundry resource, Anthropic organisation) |
| Release and upgrade cycle | Deployment conventions and documentation |

### Environments

1. **Local, to learn it.** Anthropic’s quickstart runs the gateway and PostgreSQL under Docker Compose
   ([quickstart](https://code.claude.com/docs/en/claude-apps-gateway#quickstart)). A plain `http://localhost` gateway is accepted, and macOS works for local
   development. Running it on the same laptop as a local Fors is fine, as a separate Compose project. Fors’s Keycloak
   (`deploy/keycloak`) can serve as identity provider; a loopback issuer needs `CLAUDE_GATEWAY_ALLOW_LOOPBACK=1`
   ([threat model](https://code.claude.com/docs/en/claude-apps-gateway-deploy#threat-model-summary)). [`load_test_mode`](https://code.claude.com/docs/en/claude-apps-gateway-config) returns canned replies without calling a
   provider, so sign-in, policies, logs and operations can be learned at no model cost; never turn it on for a gateway
   developers use.
2. **Test, in the cloud.** The same layout as production on a small scale: a container service in a private network,
   a small managed PostgreSQL on a private address, secrets in the platform’s secret store, and a real upstream with a
   low spend limit. Claude Code’s `/login` accepts only a gateway whose host name resolves to private addresses (RFC 1918,
   CGNAT `100.64.0.0/10`, IPv6 ULA, loopback; [prerequisites](https://code.claude.com/docs/en/claude-apps-gateway#prerequisites)), so a public cloud URL works only for
   a `curl` or browser smoke test. Testers reach it over a VPN or private connection, behind an internal load balancer.
   Anthropic’s worked examples on [AWS](https://code.claude.com/docs/en/claude-apps-gateway-on-aws) and
   [Google Cloud](https://code.claude.com/docs/en/claude-apps-gateway-on-gcp) show this layout; on Azure the equivalent is
   Container Apps or AKS with internal ingress in a virtual network, Azure Database for PostgreSQL and Key Vault (not a
   worked example from Anthropic). Use a test machine or a separate user account: once managed settings require the
   gateway sign-in, Claude Code no longer accepts an existing claude.ai login or API key there.
3. **Production.** The test layout with real groups, limits and capacity, built from the same templates.

### What to practise before production

- **Boot:** fail-closed start (config, PostgreSQL, identity provider, upstream clients) and the migration log lines;
  `/.well-known/oauth-authorization-server` as an end-to-end boot check ([health](https://code.claude.com/docs/en/claude-apps-gateway-deploy#health)).
- **Health:** `GET /healthz` and `GET /readyz`, and PostgreSQL stopped during traffic ([outage behavior](https://code.claude.com/docs/en/claude-apps-gateway-deploy#outage-behavior)).
- **Logs and audit:** JSON logs and audit events, and telemetry in the shared collector ([logs](https://code.claude.com/docs/en/claude-apps-gateway-deploy#logs)).
- **Identity:** sign-in, renewal, an account disabled in the identity provider, and JWT secret rotation
  ([JWT secret rotation](https://code.claude.com/docs/en/claude-apps-gateway-deploy#jwt-secret-rotation)).
- **Policies and spend:** per-group models and settings, the Claude Desktop opt-in, a spend limit reached.
- **Upgrades:** a pinned binary verified against Anthropic’s signed manifest ([container image](https://code.claude.com/docs/en/claude-apps-gateway-deploy#container-image)),
  gateway first and clients after ([upgrades](https://code.claude.com/docs/en/claude-apps-gateway-deploy#upgrades)).
- **Capacity:** `load_test_mode` with simulated users; each replica sends at most 256 concurrent upstream requests by
  default ([concurrent upstream requests](https://code.claude.com/docs/en/claude-apps-gateway-deploy#concurrent-upstream-requests)).

## Before a decision

Four questions the organisation answers before choosing this plan. They need facts and decisions outside Fors’s code.

### 1. Data processing and residency

The diagram’s “Foundry EU” is an assumption until this is confirmed. Answer and record, as part of a data protection
impact assessment:

- **Where requests are processed.** For Foundry: the resource’s region, the deployment type of the Claude models, who
  processes the data (Microsoft or Anthropic) and under which agreement. For the Anthropic API: Anthropic’s commercial
  terms and data processing agreement.
- **Retention and training at the provider** ([data usage](https://code.claude.com/docs/en/data-usage)).
- **What leaves developer machines.** Prompts, source code, file contents and command output that Claude Code reads,
  which can contain personal data, secrets or information covered by secrecy rules (OSL). Decide which repositories and
  classes of information may be used with Claude, and which may not.
- **What is stored about developers:** identity, spend and audit in the apps gateway, and telemetry in the collector
  ([Operations](#operations)).

Outcome: the impact assessment, an entry in the records of processing, and a decision on classes of information.

### 2. Cost

Estimate first, then confirm with the pilot’s figures:

| Item | Basis |
|---|---|
| Running the apps gateway | Container environment (two replicas), small managed PostgreSQL, internal load balancer, VPN if not already in place, log and telemetry storage |
| Model usage | Tokens per developer per day from the pilot’s telemetry, at the provider’s prices (as in Fors’s catalogue) |
| The alternative | Claude Team or Enterprise seats for the same developers |
| Limits | Spend limits per group and per user from the first day ([spend limits](https://code.claude.com/docs/en/claude-apps-gateway-spend-limits)) |

Decide also whether Claude seats are allowed beside the gateway, for whom, and how their use is governed.

### 3. Ownership

| Responsibility | Owner |
|---|---|
| Running the apps gateway: deployment, upgrades, on-call | *to decide* |
| Identity-provider client and groups | *to decide* |
| Managed settings and MDM for developer machines | *to decide* |
| Approving policy changes in `gateway.yaml` (models, permissions, MCP servers) | *to decide* |
| Spend limits per group | *to decide* |
| Developer support | *to decide* |
| Data protection (impact assessment, retention) | *to decide* |

### 4. Terms and licence

- **The image.** Anthropic’s deployment guide tells operators to build their own image around the native `claude`
  binary from a pinned release, verified against the signed manifest, and to mirror the release into an internal
  registry if needed ([container image](https://code.claude.com/docs/en/claude-apps-gateway-deploy#container-image)). Fors’s repository describes this and does not ship
  the binary.
- **The use.** Confirm that the commercial terms for the chosen upstream cover Claude Code and Claude Desktop through a
  self-hosted gateway: Anthropic’s commercial terms for the Anthropic API, or Microsoft’s product terms for Claude on
  Foundry ([commercial agreements](https://code.claude.com/docs/en/legal-and-compliance#commercial-agreements)).

## Plan

1. **Decide** the four questions above.
2. **Prepare.**
   - Developer machines: MDM or configuration management for every operating system in use (Windows, macOS, Linux),
     and a decision on WSL installations. Minimum versions: Claude Code 2.1.195 for the gateway sign-in and 2.1.285 for
     `allowedProviders`; a Claude Desktop recent enough for the gateway opt-in (4.23118.0 or later for the spend-limit
     view).
   - Register the OIDC client; create the groups (developers, gateway admins, per department if spend is split that
     way); create the provider key for the gateway.
   - Provision its PostgreSQL instance, network zone, private host name and ingress.
   - Set up [change control](#change-control) and draft the [security baseline](#claude-code-security-baseline).
3. **Pilot.** Learn it locally, then run it in the cloud test environment with one group and one upstream. Agree the
   [success criteria](#pilot-success-criteria) first. Roll out managed settings to the pilot machines, Claude Desktop’s
   opt-in included, and verify the [pilot checks](#pilot-checks).
4. **Get ready for production:** [backup, alerting, rollback and capacity](#production-readiness).
5. **Deliver in Fors’s repository.** A standalone example in `deploy/claude-apps-gateway/` (Compose file, Kubernetes
   manifests, `gateway.yaml` template), a collector example, a Keycloak client, a runbook section and a note in
   [Introduction](introduction.md) on which traffic goes where.
6. **Roll out** by group, with spend limits set before each group starts.
7. **Later, if wanted:** Fors’s price export and imported usage in Fors’s reports.

### Claude Code security baseline

Decided per group and delivered through the policy’s `code` block ([`managed`](https://code.claude.com/docs/en/claude-apps-gateway-config#managed)) or managed settings.
Review it with the owner of policy changes before the pilot, and adjust it after.

- **Models:** `availableModels` and `enforceAvailableModels` ([settings reference](https://code.claude.com/docs/en/settings-reference)).
- **Permissions:** the default permission mode and which modes may be used; deny rules for sensitive files (`.env`,
  credentials, keys) and commands ([permissions](https://code.claude.com/docs/en/permissions)).
- **MCP servers:** an allowlist, or a managed set only ([managed MCP](https://code.claude.com/docs/en/managed-mcp)).
- **Hooks and plugins:** which may run, and whether developers may add their own.
- **Traffic and data:** `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1` turns off background traffic outside the gateway
  (version checks, telemetry, release notes, the fast-mode check) and also auto-updates, which suits pinned versions.
  Deliver `DISABLE_TELEMETRY=1` in client-side managed settings as well so pre-sign-in startup analytics to Anthropic stay
  off before a session signs in ([configure separately from the gateway](https://code.claude.com/docs/en/gateways#configure-separately-from-the-gateway)).
  `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1` does not turn off the WebFetch domain check, which still calls
  `api.anthropic.com`; `skipWebFetchPreflight: true` does ([traffic outside the gateway path](https://code.claude.com/docs/en/llm-gateway-connect#turn-off-traffic-outside-the-gateway-path), [data usage](https://code.claude.com/docs/en/data-usage)).
- **Locks:** so developers’ own settings cannot override the baseline ([restrict parent settings](https://code.claude.com/docs/en/claude-apps-gateway#restrict-parent-settings)).

### Change control

The apps gateway can change settings on every connected developer machine, so its configuration is changed like MDM
policy:

- `gateway.yaml` and its policies live in a version-controlled repository of their own and change through reviewed
  pull requests approved by a second person.
- Secrets stay in the secret store and are referenced from the file, never committed.
- At boot the gateway logs a `config.load` audit event with the file’s SHA-256 ([quickstart steps](https://code.claude.com/docs/en/claude-apps-gateway#steps));
  compare it with the reviewed commit after each deployment.
- Claude Code asks developers to approve settings that can run commands ([threat model](https://code.claude.com/docs/en/claude-apps-gateway-deploy#threat-model-summary));
  announce such changes beforehand.
- Limit who can deploy, who is in `admin.admin_groups` and who holds the admin API’s write keys.

### Pilot success criteria

Agree targets before the pilot; measure them from the apps gateway’s telemetry and a short survey:

- **Adoption:** active developers per week, out of the pilot group.
- **Cost:** model spend per active developer per month, against the estimate and the seat alternative.
- **Reliability:** failed requests, sign-in problems and incidents.
- **Developer experience:** usefulness, and friction from sign-in, refused requests or missing features.
- **Operations:** time spent on upgrades and support.

### Pilot checks

- Sign-in through the device flow, `/status` showing the gateway sign-in, and renewal after `session.ttl_hours`.
- A disabled identity-provider account loses access at the next renewal.
- A model outside the policy is refused (`400`); a group’s spend limit stops its members (`429`), with warnings at 75 %
  and 95 %.
- Claude Desktop’s Claude and Code tabs go through the gateway.
- The security baseline applies and cannot be overridden by a developer’s own settings.
- Telemetry arrives in the shared collector, without prompt content.
- Spend in the apps gateway agrees with the provider’s invoice and with Fors’s prices.
- A load test with `load_test_mode` at the expected number of developers.
- Fors’s traffic and reports are unchanged.

### Production readiness

- **Backup and restore.** With spend limits on, PostgreSQL holds the spend, audit and identity tables
  ([Postgres](https://code.claude.com/docs/en/claude-apps-gateway-deploy#postgres)). Back it up and test a restore; device grants and rate-limit counters are short-lived.
- **Alerting** on: `/readyz` failing; upstream errors and `429`s; the warning that more requests are open than the
  concurrency limit ([concurrent upstream requests](https://code.claude.com/docs/en/claude-apps-gateway-deploy#concurrent-upstream-requests)); authentication rejections in
  the audit log; spend approaching limits; PostgreSQL availability; TLS certificate expiry.
- **Rollback, at two levels.** The gateway version: redeploy the previous pinned image, after checking that its schema
  migrations allow it ([upgrades](https://code.claude.com/docs/en/claude-apps-gateway-deploy#upgrades)). The service: revert the managed settings, with a decision made in
  advance on what developers use meanwhile (nothing, seats, or a Fors key on the API route) and how they are told.
- **Capacity.** Replicas from the load test; the PostgreSQL connection pool ([size the connection pool](https://code.claude.com/docs/en/claude-apps-gateway-deploy#size-the-connection-pool));
  sign-in rate limits when many developers share one NAT address on the first morning ([large rollouts](https://code.claude.com/docs/en/claude-apps-gateway-deploy#large-rollouts)).
- **Availability:** a target, replicas and on-call from the ownership table, independent of Fors’s.

## Operations

- **Upgrades:** the gateway is part of the `claude` binary and follows Claude Code’s release cadence. Pin its version,
  and pin client versions with `requiredMaximumVersion` or `DISABLE_UPDATES` so clients do not run ahead of the gateway
  ([plan Claude Code version upgrades](https://code.claude.com/docs/en/llm-gateway-rollout#plan-claude-code-version-upgrades)).
- **Personal data:** the apps gateway stores email, display name and groups (`identity_retention_days`, 90 by default),
  spend (`spend_retention_months`, 13) and audit (`audit_retention_days`, 365), and its telemetry names users. Record it
  in the organisation’s processing records and align the retention with Fors’s ([`admin`](https://code.claude.com/docs/en/claude-apps-gateway-config#admin)).
- **Availability:** with `allowedProviders: ["gateway"]` Claude Code has no fallback; give the gateway its own
  availability target, replicas and PostgreSQL backups, independent of Fors’s.

## In front of Fors instead

If interactive developer traffic must also pass Fors’s controls (PII blocking, one budget system per department, provider
credentials only in Fors), the apps gateway can use Fors as its upstream: a [`provider: anthropic` upstream](https://code.claude.com/docs/en/claude-apps-gateway-config#anthropic-api) whose `base_url` is Fors,
with a Fors key as `api_key`. Fors already forwards `?beta=true`, `anthropic-*` request headers, sanitized `error.details`
and rate-limit / retry headers; putting the apps gateway in front of Fors still needs:

1. Passing the provider’s own `429` and `5xx` bodies through when fallback is exhausted, instead of Fors’s multi-provider
   `502`/`504 all_providers_failed` envelope ([automatic retry and error forwarding](https://code.claude.com/docs/en/llm-gateway-protocol#automatic-retry-and-error-forwarding)).
2. Provider tools: Claude Code’s server-side tools (web search, web fetch, tool search) are refused unless the key has
   *Allow provider tools* ([ProviderFeaturePolicy](../src/Fors.Domain/Providers/ProviderFeaturePolicy.cs)). Tool search
   recovers by itself: Claude Code 2.1.305 or later retries without it after a `400` whose cause it does not recognise
   ([retry without tool search](https://code.claude.com/docs/en/llm-gateway-protocol#retry-without-tool-search)). For the others, allow provider tools on the key or deny
   those tools in the policy.
3. Route aliases matching the Claude model IDs Claude Code sends (for example `claude-sonnet-4-6`).
4. Keys without body-rewriting policy (`PiiPolicy.Off` or `Block`, no request-policy system prompt or overrides).
5. Attribution per team: register the apps gateway as an [integration](integrations.md) with one credential key, and
   give each group [its own upstream](https://code.claude.com/docs/en/claude-apps-gateway-config#send-each-team-to-its-own-upstream) with the static header `x-fors-on-behalf-of: <the team’s assigned key>`, so Fors’s
   team budgets apply. Make sure each developer is in exactly one of those groups, since the apps gateway [fails over
   between upstreams](https://code.claude.com/docs/en/claude-apps-gateway-config#multiple-upstreams) on `401`, `403`, `404`, `429` and `5xx`. Per-developer attribution in Fors would conflict with
   ADR 003.

The cost is a second network hop for long-running interactive streams and coupling Fors to every interactive Claude Code
release.

## Open questions

- Whether the commercial terms for the chosen upstream cover this use ([terms and licence](#4-terms-and-licence)).
- How Claude Desktop presents a refused request (spend limit, model). For Claude Code it is documented: a spend limit
  answers `429` with `error.type: billing_error` and `x-should-retry: false`, Claude Code shows the message as is,
  `admin.blocked_message` included, and warns at 75 % and 95 % of the cap ([how enforcement works](https://code.claude.com/docs/en/claude-apps-gateway-spend-limits#how-enforcement-works)).
- How to import usage into Fors later. The admin API’s `/effective` gives each user’s period-to-date spend per period
  ([`/effective`](https://code.claude.com/docs/en/claude-apps-gateway-spend-limits#effective)); history per request comes only from telemetry.
- Whether an older gateway binary runs against a database a newer one has migrated, for rollback.

## Not yet verified

- The apps gateway configuration sketch has not been run; its keys come from Anthropic’s configuration reference.
- Anthropic’s documentation was read on 2026-12-16/17. Read it again before the pilot: the apps gateway changes with
  Claude Code’s releases.
- The Azure test layout is a translation of Anthropic’s AWS and Google Cloud examples, not a layout Anthropic documents.
- Fors’s `/v1/messages` protocol forwarding is covered by automated gateway tests; the apps gateway deployment itself has
  not yet been piloted.

## Sources

Anthropic’s documentation, read on 2026-12-16:

- [Gateway overview](https://code.claude.com/docs/en/gateways): choosing a gateway, [subscriptions and gateways](https://code.claude.com/docs/en/gateways#subscriptions-and-gateways)
  and client settings configured separately from the gateway.
- [Claude apps gateway](https://code.claude.com/docs/en/claude-apps-gateway): what it is, prerequisites, connecting developers and Claude Desktop, CI pipelines and
  remote machines, what is enforced, what the organisation can see, availability and limitations.
- [Deployment and operations](https://code.claude.com/docs/en/claude-apps-gateway-deploy): addresses, container image, health, logs, outages, PostgreSQL, upgrades and the
  threat model; worked examples on [AWS](https://code.claude.com/docs/en/claude-apps-gateway-on-aws) and
  [Google Cloud](https://code.claude.com/docs/en/claude-apps-gateway-on-gcp).
- [Claude apps gateway configuration](https://code.claude.com/docs/en/claude-apps-gateway-config): `listen`, `oidc`, `session`, `store`, `upstreams`, `admin`, `pricing`,
  `managed`, `telemetry` and client-side managed settings.
- [Spend limits](https://code.claude.com/docs/en/claude-apps-gateway-spend-limits): the admin API and how enforcement works.
- [Claude Desktop configuration](https://claude.com/docs/third-party/claude-desktop/configuration): `bootstrapUrl`, `deploymentMode` and `disableDeploymentModeChooser`.
- [Claude Code settings](https://code.claude.com/docs/en/settings-reference), [permissions](https://code.claude.com/docs/en/permissions), [managed MCP](https://code.claude.com/docs/en/managed-mcp) and
  [data usage](https://code.claude.com/docs/en/data-usage): the security baseline.
- [Roll out a gateway](https://code.claude.com/docs/en/llm-gateway-rollout): distributing configuration and planning Claude Code version upgrades.
- [Other LLM gateways](https://code.claude.com/docs/en/llm-gateway): [subscriptions and gateways](https://code.claude.com/docs/en/llm-gateway#subscriptions-and-gateways).
- [Gateway compatibility guide](https://code.claude.com/docs/en/llm-gateway-protocol): the protocol a gateway in front of Claude Code must keep.
- [Connect Claude Code to a gateway](https://code.claude.com/docs/en/llm-gateway-connect): surfaces, and traffic outside the gateway path.
- [Settings reference: `allowedProviders`](https://code.claude.com/docs/en/settings-reference#allowedproviders).
- [Legal and compliance](https://code.claude.com/docs/en/legal-and-compliance): licence and [authentication and credential use](https://code.claude.com/docs/en/legal-and-compliance#authentication-and-credential-use).
