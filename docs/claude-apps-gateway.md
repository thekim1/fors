# Claude Code and Claude Desktop: Claude apps gateway beside Fors

**Status: proposal (2026-12-16).** Claude Code and Claude Desktop reach Claude through Anthropic’s
[Claude apps gateway](https://code.claude.com/docs/en/claude-apps-gateway), hosted by the organisation next to Fors. Fors
keeps every other kind of AI traffic, including applications that use Claude models. The two share identity provider,
provider accounts, database server, monitoring and deployment, but not the request path.

What it looks like to administrators and developers: [user flow](claude-apps-gateway-user-flow.md). Routing a developer’s
Claude subscription through Fors was considered and is not pursued: [Claude Code subscriptions](claude-code-subscriptions.md).

Based on Anthropic’s documentation read on 2026-12-16 ([overview](https://code.claude.com/docs/en/claude-apps-gateway),
[configuration](https://code.claude.com/docs/en/claude-apps-gateway-config), [rollout](https://code.claude.com/docs/en/llm-gateway-rollout))
and the source of Fors at `e038e13`. Nothing here has been tested.

## Which traffic goes where

| Client | Route | Paid by |
|---|---|---|
| Claude Code (terminal, IDE) and Claude Desktop, centrally managed | Claude apps gateway → Foundry or Anthropic API | The organisation’s provider account |
| Claude Team or Enterprise seats, if the organisation allows them | Directly to Anthropic, governed in the Claude admin console | The seats |
| Applications: Källa, chatbots, in-house agents, OpenAI-compatible clients, also when they use Claude models | Fors | The organisation’s provider accounts, through Fors budgets |
| Other coding tools that speak the OpenAI API | Fors | As above |

The split is by **client**, not by model: an application that uses Claude stays in Fors with its budgets, residency
rules and PII rules. The apps gateway cannot carry a subscription (“[a gateway sign-in takes the place of a Claude for Teams
or Enterprise login](https://code.claude.com/docs/en/claude-apps-gateway)”), so seat usage never passes through either gateway.

```mermaid
flowchart LR
    subgraph Developers
        CLI[Claude Code]
        DT[Claude Desktop]
    end
    subgraph Applications
        K[Källa]
        A[Other applications]
    end
    IdP[(Identity provider)]
    CLI -->|SSO token| AG[Claude apps gateway]
    DT -->|SSO token| AG
    K -->|Fors key| F[Fors]
    A -->|Fors key| F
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
  postgres_url: ${CLAUDE_GATEWAY_DATABASE_URL}     # own database on Fors's PostgreSQL server
upstreams:
  - provider: foundry
    name: foundry-eu
    resource: org-ai-swedencentral                 # the resource Fors's Claude deployments use
    auth: { api_key: ${FOUNDRY_KEY_CLAUDE_APPS} }  # a key of its own, not Fors's
admin:
  admin_groups: [ai-gateway-admins]
pricing:
  overrides: []                                    # Fors's catalogue prices, so spend agrees
managed:
  policies:
    - match: { groups: [ai-developers] }
      code: {}                                     # models, permissions, environment
telemetry:
  forward_to:
    - url: https://otel.example.org                # the collector Fors exports to
```

Developer machines get, through managed settings: `forceLoginMethod: "gateway"`, `forceLoginGatewayUrl`,
`parentSettingsBehavior: "merge"` and `allowedProviders: ["gateway"]` (Claude Code 2.1.285 or later), which makes Claude Code
refuse any other destination ([client-side managed settings](https://code.claude.com/docs/en/claude-apps-gateway-config#client-side-managed-settings),
[`allowedProviders`](https://code.claude.com/docs/en/settings-reference#allowedproviders)). Keep `allowedProviders` off the gateway host: `claude gateway` refuses to run on a machine
that sets it. Claude Desktop gets `bootstrapUrl` (`<public_url>/user/bootstrap`) in its managed configuration, and the
policy opts its users in with a `desktop` key ([connect Claude Desktop](https://code.claude.com/docs/en/claude-apps-gateway-config#connect-claude-desktop-to-a-claude-apps-gateway),
[Claude Desktop overlay](https://code.claude.com/docs/en/claude-apps-gateway-config#claude-desktop-overlay)).

## Compatible with Fors

What the two share, and what Fors delivers for it:

| Shared | How | Fors delivers |
|---|---|---|
| Identity provider | The one Fors’s admin console uses (Keycloak, Entra ID, AD FS with OIDC), a separate client registration ([`oidc`](https://code.claude.com/docs/en/claude-apps-gateway-config#oidc)) | Documentation; for Keycloak a client in the realm export (`deploy/keycloak`) |
| Groups | The same group names for the apps gateway’s policies and spend limits as for Fors’s department member groups | Documentation |
| Provider accounts | The same Foundry resources and regions as Fors’s Claude deployments, separate keys | Documentation |
| Prices | [`pricing.overrides`](https://code.claude.com/docs/en/claude-apps-gateway-config#pricing) set from Fors’s catalogue | Later, optionally: an admin export of Fors’s Claude prices as that YAML |
| PostgreSQL | A separate database and role on Fors’s server; the gateway runs its own migrations and needs DDL rights on its schema ([`store`](https://code.claude.com/docs/en/claude-apps-gateway-config#store)) | A script like `deploy/postgres/add-keycloak-database.sql` |
| Deployment | An optional Compose profile and Kubernetes overlay next to Fors’s, with a `gateway.yaml` template | `deploy/` files; the image is built at deploy time around Anthropic’s binary, which Fors does not ship |
| Monitoring | The same OpenTelemetry collector and SIEM destination ([`telemetry`](https://code.claude.com/docs/en/claude-apps-gateway-config#telemetry)) | An example in `deploy/otel` |
| Reverse proxy and TLS | The same proxy, its own host name | An example in `deploy/proxy` |
| Reports | Telemetry in the same BI as Fors’s Data API | Later, optionally: import the apps gateway’s usage as external usage in Fors’s reports |

Fors’s own request path does not change. Two independent improvements remain worth doing for other clients that use
Fors’s `/v1/messages`: forwarding `anthropic-*` request headers ([request headers](https://code.claude.com/docs/en/llm-gateway-protocol#request-headers)), and keeping `error.details` in
[ProviderErrors](../src/Fors.Gateway/Requests/ProviderErrors.cs) for Anthropic-format errors.

## Plan

1. **Decide and agree.** Confirm the use of the provider account (Foundry or Anthropic API) and the data processing with
   the organisation. Check that [Anthropic’s terms](https://code.claude.com/docs/en/legal-and-compliance#license) allow building a container image around the `claude` binary at
   deploy time. Decide whether Claude seats are allowed beside the gateway.
2. **Prepare.** Register the OIDC client; create the groups (developers, gateway admins, per department if spend is
   split that way); create the Foundry or Anthropic key for the gateway; create the database and role.
3. **Pilot.** Run the gateway in a test environment with one group and one upstream. Roll out managed settings to the
   pilot machines, Claude Desktop’s opt-in included. Verify the checks below.
4. **Deliver in Fors’s repository.** The Compose profile, Kubernetes overlay, database script, `gateway.yaml` template,
   collector and proxy examples, a runbook section and a note in [Introduction](introduction.md) on which traffic goes
   where.
5. **Roll out** by group, with spend limits set before each group starts.
6. **Later, if wanted:** Fors’s price export and imported usage in Fors’s reports.

### Pilot checks

- Sign-in through the device flow, `/status` showing the gateway sign-in, and renewal after `session.ttl_hours`.
- A disabled identity-provider account loses access at the next renewal.
- A model outside the policy is refused (`400`); a group’s spend limit stops its members.
- Claude Desktop’s Claude and Code tabs go through the gateway.
- Telemetry arrives in the shared collector, without prompt content.
- Spend in the apps gateway agrees with the provider’s invoice and with Fors’s prices.
- Fors’s traffic and reports are unchanged.

## Operations

- **Upgrades:** the gateway is part of the `claude` binary and follows Claude Code’s release cadence. Pin its version,
  and pin client versions with `requiredMaximumVersion` or `DISABLE_UPDATES` so clients do not run ahead of the gateway
  ([plan Claude Code version upgrades](https://code.claude.com/docs/en/llm-gateway-rollout#plan-claude-code-version-upgrades)).
- **Personal data:** the apps gateway stores email, display name and groups (`identity_retention_days`, 90 by default),
  spend (`spend_retention_months`, 13) and audit (`audit_retention_days`, 365), and its telemetry names users. Record it
  in the organisation’s processing records and align the retention with Fors’s ([`admin`](https://code.claude.com/docs/en/claude-apps-gateway-config#admin)).
- **Availability:** with `allowedProviders: ["gateway"]` Claude Code has no fallback; plan the gateway’s availability
  like Fors’s.

## In front of Fors instead

If developer traffic must pass Fors’s controls (PII blocking, one budget system per department, provider credentials
only in Fors), the apps gateway can use Fors as its upstream: a [`provider: anthropic` upstream](https://code.claude.com/docs/en/claude-apps-gateway-config#anthropic-api) whose `base_url` is Fors,
with a Fors key as `api_key`. This needs, in Fors:

1. Forwarding `anthropic-*` request headers on the native `/v1/messages` passthrough; without it, Claude Code requests
   that use beta fields fail with `400` ([beta header and body field pairs](https://code.claude.com/docs/en/llm-gateway-protocol#beta-header-and-body-field-pairs)).
2. Keeping `error.details` in Anthropic-format error bodies, which Claude Code’s recovery reads ([automatic retry and error
   forwarding](https://code.claude.com/docs/en/llm-gateway-protocol#automatic-retry-and-error-forwarding)).
3. Aliases for the Claude model IDs Claude Code sends.
4. Keys without body-rewriting policy (no PII redaction, request-policy system prompt or overrides).
5. Attribution per team: register the apps gateway as an [integration](integrations.md) with one credential key, and
   give each group [its own upstream](https://code.claude.com/docs/en/claude-apps-gateway-config#send-each-team-to-its-own-upstream) with the static header `x-fors-on-behalf-of: <the team’s assigned key>`, so Fors’s
   team budgets apply. Make sure each developer is in exactly one of those groups, since the apps gateway [fails over
   between upstreams](https://code.claude.com/docs/en/claude-apps-gateway-config#multiple-upstreams) on `401`, `403`, `404`, `429` and `5xx`. Per-developer attribution in Fors would need a change to
   ADR 003.

The cost is that compatibility work and a dependency on every Claude Code release.

## Open questions

- Whether Anthropic’s terms allow redistributing or building images of the `claude` binary in this way.
- How the apps gateway presents a refused request (spend limit, model) in Claude Desktop.
- Whether the apps gateway can export usage per user other than through telemetry, for a later import into Fors.

## Sources

Anthropic’s documentation, read on 2026-12-16:

- [Claude apps gateway](https://code.claude.com/docs/en/claude-apps-gateway): what it is, prerequisites, connecting developers and Claude Desktop, what is enforced,
  what the organisation can see, availability and limitations.
- [Claude apps gateway configuration](https://code.claude.com/docs/en/claude-apps-gateway-config): `listen`, `oidc`, `session`, `store`, `upstreams`, `admin`, `pricing`,
  `managed`, `telemetry` and client-side managed settings.
- [Roll out a gateway](https://code.claude.com/docs/en/llm-gateway-rollout): distributing configuration and planning Claude Code version upgrades.
- [Other LLM gateways](https://code.claude.com/docs/en/llm-gateway): [subscriptions and gateways](https://code.claude.com/docs/en/llm-gateway#subscriptions-and-gateways).
- [Gateway compatibility guide](https://code.claude.com/docs/en/llm-gateway-protocol): the protocol a gateway in front of Claude Code must keep.
- [Connect Claude Code to a gateway](https://code.claude.com/docs/en/llm-gateway-connect): surfaces, and traffic outside the gateway path.
- [Settings reference: `allowedProviders`](https://code.claude.com/docs/en/settings-reference#allowedproviders).
- [Legal and compliance](https://code.claude.com/docs/en/legal-and-compliance): licence and [authentication and credential use](https://code.claude.com/docs/en/legal-and-compliance#authentication-and-credential-use).
