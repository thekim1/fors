# Claude Code and Claude Desktop: Claude apps gateway beside Fors

**Status: proposal (2026-12-16).** Claude Code and Claude Desktop reach Claude through Anthropic’s
[Claude apps gateway](https://code.claude.com/docs/en/claude-apps-gateway), hosted by the organisation as a deployment of its own, separate from
Fors. Fors keeps every other kind of AI traffic, including applications, CI jobs and agents that use Claude models. The two share the identity
provider, provider accounts and monitoring, but not hosts, databases, network zones, releases or the request path.

What it looks like to administrators and developers: [user flow](claude-apps-gateway-user-flow.md). Routing a developer’s
Claude subscription through Fors was considered and is not pursued (the analysis is in git history, removed after
0.15.1: `docs/claude-code-subscriptions.md`).

Based on Anthropic’s documentation read on 2026-12-16 ([overview](https://code.claude.com/docs/en/claude-apps-gateway),
[configuration](https://code.claude.com/docs/en/claude-apps-gateway-config), [rollout](https://code.claude.com/docs/en/llm-gateway-rollout))
and the source of Fors at `e038e13`; what is said about CI, seats and subscriptions is from 2027-01-01. Nothing here has been tested.

## Which traffic goes where

| Client | Signs in with | Route | Paid by |
|---|---|---|---|
| Claude Code (terminal, IDE) and Claude Desktop, centrally managed | The developer’s work account, in a browser | Claude apps gateway → Foundry or Anthropic API | The organisation’s provider account |
| Claude Team or Enterprise seats, if the organisation allows them | The seat’s claude.ai account | Directly to Anthropic, governed in the Claude admin console | The seats |
| CI jobs with `claude -p`, services built with the Claude Agent SDK, standalone agents | A Fors key for each pipeline or service | Fors ([how](#ci-and-agents-without-a-person)) | The organisation’s provider accounts, through Fors budgets |
| Applications: Källa, chatbots, OpenAI-compatible clients, also when they use Claude models | A Fors key, or an [integration](integrations.md)’s | Fors | As above |
| Other coding tools that speak the OpenAI API | A Fors key | Fors | As above |

The split is by **who signs in**, not by model: a person signs in to the apps gateway, a program has a key in Fors, with its
budgets, residency rules and PII rules. Neither gateway carries a subscription:

- **Apps gateway:** “[a gateway sign-in takes the place of a Claude for Teams or Enterprise
  login](https://code.claude.com/docs/en/claude-apps-gateway)”.
- **Fors:** while Claude Code has a gateway credential, such as a Fors key, it does not send a claude.ai login saved on the machine, and
  the subscription is not charged. Only `ANTHROPIC_BASE_URL` without a credential keeps the subscription in use
  ([subscriptions and gateways](https://code.claude.com/docs/en/llm-gateway#subscriptions-and-gateways)), and Fors refuses that login, since it is not a Fors key.

```mermaid
flowchart LR
    subgraph Developers
        CLI[Claude Code]
        DT[Claude Desktop]
    end
    subgraph Applications
        K[Källa]
        A[Other applications]
        CI[CI jobs and agents]
    end
    IdP[(Identity provider)]
    CLI -->|SSO token| AG[Claude apps gateway]
    DT -->|SSO token| AG
    K -->|Fors key| F[Fors]
    A -->|Fors key| F
    CI -->|Fors key| F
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
  anything Fors changes or drops: today betas it does not know, most error details and model IDs.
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

Developer machines get, through managed settings: `forceLoginMethod: "gateway"`, `forceLoginGatewayUrl`,
`parentSettingsBehavior: "merge"` and `allowedProviders: ["gateway"]` (Claude Code 2.1.285 or later), which makes Claude Code
refuse any other destination ([client-side managed settings](https://code.claude.com/docs/en/claude-apps-gateway-config#client-side-managed-settings),
[`allowedProviders`](https://code.claude.com/docs/en/settings-reference#allowedproviders)). Keep `allowedProviders` off the gateway host: `claude gateway` refuses to run on a machine
that sets it. Keep `forceLoginMethod` and `forceLoginOrgUUID` out of the policies in `gateway.yaml`, or a developer with an Anthropic API key on the
machine [cannot start Claude Code](https://code.claude.com/docs/en/claude-apps-gateway-config#set-gateway-sign-in-keys-in-a-managed-source), even when signed in.
Claude Desktop gets `bootstrapUrl` (`<public_url>/user/bootstrap`) in its managed configuration, and the
policy opts its users in with a `desktop` key. `bootstrapUrl` puts Desktop in third-party mode, but users can still
choose a Claude.ai sign-in at the login screen; `deploymentMode: "3p"` (Claude Desktop 4.16336.0 or later; for older
versions `disableDeploymentModeChooser: true`) removes that choice. Both are MDM keys ([Desktop configuration](https://claude.com/docs/third-party/claude-desktop/configuration#deploymentmode)).
See [connect Claude Desktop](https://code.claude.com/docs/en/claude-apps-gateway-config#connect-claude-desktop-to-a-claude-apps-gateway),
[Claude Desktop overlay](https://code.claude.com/docs/en/claude-apps-gateway-config#claude-desktop-overlay)).

**Claude seats need a device profile of their own**, if the organisation allows them. `allowedProviders: ["gateway"]` refuses a session that is
signed in to claude.ai, Cowork in Claude Desktop included, and adding `"anthropic"` to the list would let every machine with that profile go directly to
Anthropic ([`allowedProviders`](https://code.claude.com/docs/en/settings-reference#allowedproviders)). The seat profile has `allowedProviders: ["anthropic"]`, and
`forceLoginMethod: "claudeai"` with `forceLoginOrgUUID`, which refuses claude.ai logins to other organisations, private ones among them
([restrict login to your organization](https://code.claude.com/docs/en/authentication#restrict-login-to-your-organization)).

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

Fors’s own request path does not change. Compared with Anthropic’s [gateway compatibility guide](https://code.claude.com/docs/en/llm-gateway-protocol), Fors’s
`/v1/messages` has gaps that matter to any client using Anthropic’s protocol through Fors, and would matter to Claude Code
[in front of Fors](#in-front-of-fors-instead). They are not part of this plan:

- of the `anthropic-*` request headers only `anthropic-version` and the [betas that Fors knows](admin-api.md#anthropic-betas) are forwarded, while the
  guide asks for all ([request headers](https://code.claude.com/docs/en/llm-gateway-protocol#request-headers));
- [ProviderErrors](../src/Fors.Gateway/Requests/ProviderErrors.cs) keeps only `error_code` of `error.details` in client errors;
- an upstream `429` or `5xx` counts as transient, so once fallback is exhausted the client gets Fors’s
  `all_providers_failed` instead of the provider’s status and body.

## CI and agents without a person

The apps gateway has no service tokens: a person approves each sign-in in a browser. Anthropic’s advice is to
[point CI directly at the provider](https://code.claude.com/docs/en/claude-apps-gateway#ci-pipelines-and-remote-machines). In this plan those jobs go through Fors instead, as [another LLM
gateway](https://code.claude.com/docs/en/llm-gateway), so that each has a key, a budget and usage of its own. The cost is the protocol gaps [above](#what-is-shared-with-fors): pin the version of
Claude Code, and try a new one against Fors before the pipelines get it.

### Connect

```bash
export ANTHROPIC_BASE_URL=https://llm.example.org     # Fors, without /v1
export ANTHROPIC_API_KEY="$FORS_API_KEY"              # from the CI system's secrets
export CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1
claude --bare -p "Summarise README.md" --allowedTools "Read"
```

- **`--bare`** keeps the hooks and MCP servers that a repository brings from running ([bare mode](https://code.claude.com/docs/en/headless#start-faster-with-bare-mode)).
- **Models:** give the models or routes in Fors the IDs that Claude Code sends, such as `claude-sonnet-4-6`. Otherwise name Fors’s in
  `ANTHROPIC_MODEL`, and in `ANTHROPIC_DEFAULT_HAIKU_MODEL` for background tasks; Claude Code then guesses what the model can do
  ([unrecognized model IDs](https://code.claude.com/docs/en/llm-gateway-protocol#settings-for-unrecognized-model-ids)).
- **Agent SDK:** the same variables. In TypeScript `options.env` replaces the whole environment, so include `process.env` in it
  ([Agent SDK](https://code.claude.com/docs/en/llm-gateway-connect#agent-sdk)). A service for others uses a key, never a claude.ai login
  ([authentication and credential use](https://code.claude.com/docs/en/legal-and-compliance#authentication-and-credential-use)).
- **GitHub Actions:** set the variables in the step’s `env` and leave out the input `anthropic_api_key`, which overrides them
  ([GitHub Actions](https://code.claude.com/docs/en/llm-gateway-connect#github-actions)).
- **Cost per run:** `ANTHROPIC_CUSTOM_HEADERS="x-fors-run-id: <the run’s id>"` stores the id with the usage.
- **Other agents** use Anthropic’s or OpenAI’s SDK: [Call the gateway](calling-the-gateway.md). A platform that runs agents for several departments is an
  [integration](integrations.md), with a key and a budget for each.

### Keep the sign-in settings off the runners

`forceLoginMethod`, `forceLoginGatewayUrl` and `allowedProviders: ["gateway"]` are for developer machines only. Where `forceLoginMethod` is set,
Claude Code [exits at startup](https://code.claude.com/docs/en/errors#administrator-policy-requires-a-cloud-gateway-sign-in) when it finds an API key. To hold a runner to Fors, set `allowedProviders: ["customEndpoint"]` in its managed
settings, with `ANTHROPIC_BASE_URL` in the same file’s `env` ([roll out a gateway](https://code.claude.com/docs/en/llm-gateway#roll-out-a-gateway)).

On a developer’s machine it is the other way round: `claude -p` and the Agent SDK use the developer’s sign-in to the apps gateway, with its policy and
spend limits, and need no Fors key.

### The key

- **One for each pipeline or service**, with only the models and residencies it needs, and its client addresses if they are fixed.
- **Limits, since no one is watching:** a budget, *Tokens per minute* and *Requests at once*. When the budget is used up, Fors answers `402` with
  `x-should-retry: false`. Over a limit it answers `429`, which Claude Code [retries](https://code.claude.com/docs/en/errors#automatic-retries), up to 10 times by default.
- **Nothing that changes the body:** no request policy on the key or its team, and not *Redact* for [personal data](personal-data.md). Anthropic asks
  gateways to [inspect without modifying](https://code.claude.com/docs/en/llm-gateway-protocol#beta-header-and-body-field-pairs). Change the *On-prem* that a new key starts with too: it keeps a
  request with personal data from Claude in the cloud. *Block* also stops a run on a false positive.
- **Provider tools off**, unless web search is approved for the job. Claude Code’s `WebSearch` is then refused, so deny it in the
  [permissions](https://code.claude.com/docs/en/permissions).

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
  It does not turn off the WebFetch domain check, which still calls `api.anthropic.com`; `skipWebFetchPreflight: true`
  does ([traffic outside the gateway path](https://code.claude.com/docs/en/llm-gateway-connect#turn-off-traffic-outside-the-gateway-path), [data usage](https://code.claude.com/docs/en/data-usage)).
  A policy reaches only clients that have signed in, and Claude Code sends startup events to Anthropic before that: also put
  `DISABLE_TELEMETRY=1` in the `env` of the machines’ managed settings ([client analytics](https://code.claude.com/docs/en/gateways#configure-separately-from-the-gateway)).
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
- A CI job with a Fors key completes a `claude -p` run with tool calls, and stops when its budget is used up.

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

If developer traffic must pass Fors’s controls (PII blocking, one budget system per department, provider credentials
only in Fors), the apps gateway can use Fors as its upstream: a [`provider: anthropic` upstream](https://code.claude.com/docs/en/claude-apps-gateway-config#anthropic-api) whose `base_url` is Fors,
with a Fors key as `api_key`. This needs, in Fors:

1. The protocol gaps [listed above](#what-is-shared-with-fors) closed: betas that Fors does not know
   (without them, requests that use their fields fail with `400`; [beta header and body field pairs](https://code.claude.com/docs/en/llm-gateway-protocol#beta-header-and-body-field-pairs)),
   and the provider’s own `429` and `5xx` passed through
   ([automatic retry and error forwarding](https://code.claude.com/docs/en/llm-gateway-protocol#automatic-retry-and-error-forwarding)).
2. Provider tools: Claude Code’s server-side tools (web search, web fetch, tool search) are refused unless the key has
   *Allow provider tools* ([ProviderFeaturePolicy](../src/Fors.Domain/Providers/ProviderFeaturePolicy.cs)). Tool search
   recovers by itself: Claude Code 2.1.305 or later retries without it after a `400` whose cause it does not recognise
   ([retry without tool search](https://code.claude.com/docs/en/llm-gateway-protocol#retry-without-tool-search)). For the others, allow provider tools on the key or deny
   those tools in the policy.
3. Aliases for the Claude model IDs Claude Code sends.
4. Keys without body-rewriting policy (no PII redaction, request-policy system prompt or overrides).
5. Attribution per team: register the apps gateway as an [integration](integrations.md) with one credential key, and
   give each group [its own upstream](https://code.claude.com/docs/en/claude-apps-gateway-config#send-each-team-to-its-own-upstream) with the static header `x-fors-on-behalf-of: <the team’s assigned key>`, so Fors’s
   team budgets apply. Make sure each developer is in exactly one of those groups, since the apps gateway [fails over
   between upstreams](https://code.claude.com/docs/en/claude-apps-gateway-config#multiple-upstreams) on `401`, `403`, `404`, `429` and `5xx`. Per-developer attribution in Fors would need a change to
   ADR 003.

The cost is that compatibility work and a dependency on every Claude Code release.

## Open questions

- Whether the commercial terms for the chosen upstream cover this use ([terms and licence](#4-terms-and-licence)).
- How Claude Desktop presents a refused request (spend limit, model). For Claude Code it is documented: a spend limit
  answers `429` with `error.type: billing_error` and `x-should-retry: false`, Claude Code shows the message as is,
  `admin.blocked_message` included, and warns at 75 % and 95 % of the cap ([how enforcement works](https://code.claude.com/docs/en/claude-apps-gateway-spend-limits#how-enforcement-works)).
- How to import usage into Fors later. The admin API’s `/effective` gives each user’s period-to-date spend per period
  ([`/effective`](https://code.claude.com/docs/en/claude-apps-gateway-spend-limits#effective)); history per request comes only from telemetry.
- Whether an older gateway binary runs against a database a newer one has migrated, for rollback.

## Not yet verified

- The configuration sketch has not been run; its keys come from Anthropic’s configuration reference.
- Anthropic’s documentation was read on 2026-12-16, and for CI, seats and subscriptions on 2027-01-01. Read it again before the pilot: the gateway changes with
  Claude Code’s releases.
- The Azure test layout is a translation of Anthropic’s AWS and Google Cloud examples, not a layout Anthropic documents.
- Claude Code and the Agent SDK have not been run against Fors, nor is it known that Claude Code stops at once on Fors’s `402`: Anthropic calls
  `x-should-retry` [one input](https://code.claude.com/docs/en/llm-gateway-protocol#response-headers) to that decision.
- Nothing in this plan has been tested.

## Sources

Anthropic’s documentation, read on 2026-12-16 (the parts on CI, seats and subscriptions on 2027-01-01):

- [Run Claude Code through a gateway](https://code.claude.com/docs/en/gateways): choosing a gateway, subscriptions, and what is configured elsewhere.
- [Claude apps gateway](https://code.claude.com/docs/en/claude-apps-gateway): what it is, prerequisites, connecting developers and Claude Desktop, what is enforced,
  what the organisation can see, availability and limitations.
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
- [Run Claude Code programmatically](https://code.claude.com/docs/en/headless), [authentication](https://code.claude.com/docs/en/authentication) and the [error reference](https://code.claude.com/docs/en/errors): `claude -p`, restricted logins and retries.
- [Legal and compliance](https://code.claude.com/docs/en/legal-and-compliance): licence and [authentication and credential use](https://code.claude.com/docs/en/legal-and-compliance#authentication-and-credential-use).
