# Claude Code and Claude Desktop through the Claude apps gateway: user flow

How the [plan](claude-apps-gateway.md) looks to administrators and developers. **Nothing here is deployed yet.** Settings
named here are from Anthropic’s documentation as of 2026-12-16.

## The parts

| Part | Owned by | Role |
|---|---|---|
| Identity provider | The organisation’s IT | Signs developers in; its groups decide who may use Claude and with which settings and limits. The same one Fors’s admin console uses. |
| Claude apps gateway | Gateway administrators, deployed separately from Fors | Signs developers in, pushes Claude Code and Desktop settings, enforces models and spend limits, calls the provider. |
| Provider account (Foundry EU or Anthropic API) | The organisation | Runs the model and bills the organisation. |
| Claude Code and Claude Desktop | The developer, configured by managed settings | Send every interactive request to the apps gateway with a short-lived sign-on token. |
| Fors | Gateway administrators | Serves applications (Källa), multi-tenant agent platforms ([Integrations](integrations.md)), headless CI (`claude -p`), Claude Agent SDK services and standalone API-token agents, including for Claude models. |

## 1. One-time setup (administrators)

1. **Identity provider:** register an OIDC client for the apps gateway, and create the groups: developers allowed to use
   Claude, gateway administrators, and, if spend is split per department, one group per department with the same names
   Fors uses for department membership.
2. **Provider:** create a key for the apps gateway on the Foundry resource (or Anthropic account) that Fors’s Claude
   deployments use. It is separate from Fors’s key, so the two show separately in the provider’s costs.
3. **Infrastructure:** a host or container environment of its own, its own PostgreSQL instance, and a network zone with
   an internal load balancer and a host name that resolves to private addresses for developer machines.
4. **Deploy** the apps gateway from the standalone example in `deploy/claude-apps-gateway/` (planned, step 5 of the
   [plan](claude-apps-gateway.md#plan)) with a `gateway.yaml` from the template: identity provider, upstream, models per group, prices aligned with Fors’s catalogue, telemetry to the
   shared collector.
5. **Spend limits:** in Claude Desktop, as a member of the gateway-admin group, set limits per group and, if wanted, per
   user ([`admin`](https://code.claude.com/docs/en/claude-apps-gateway-config#admin)).
6. **Managed settings for developer machines** (MDM or configuration management;
   [client-side managed settings](https://code.claude.com/docs/en/claude-apps-gateway-config#client-side-managed-settings)):
   - Claude Code: `forceLoginMethod: "gateway"`, `forceLoginGatewayUrl: https://claude-gateway.example.org`,
     `parentSettingsBehavior: "merge"`, `allowedProviders: ["gateway"]`, kept off the gateway host, where `claude gateway` refuses to run with it
   - Claude Desktop: `bootstrapUrl: https://claude-gateway.example.org/user/bootstrap`, and `deploymentMode: "3p"`
     (`disableDeploymentModeChooser: true` before Desktop 4.16336.0) so users cannot choose a Claude.ai sign-in instead
     ([Desktop configuration](https://claude.com/docs/third-party/claude-desktop/configuration#deploymentmode))
     ([connect Claude Desktop](https://code.claude.com/docs/en/claude-apps-gateway-config#connect-claude-desktop-to-a-claude-apps-gateway))
   - Pinned client versions, so clients do not run ahead of the gateway
     ([plan Claude Code version upgrades](https://code.claude.com/docs/en/llm-gateway-rollout#plan-claude-code-version-upgrades)).

No secret is distributed to laptops: developers sign in with their work account.

## 2. First start (developer)

1. Start `claude` and run `/login`. Claude Code shows a code and opens the gateway’s sign-in page; sign in with the
   work account in the browser and approve ([quickstart steps](https://code.claude.com/docs/en/claude-apps-gateway#steps)).
2. Run `/status`: it shows the gateway sign-in. A `Login method` naming a claude.ai account, or an `API key` or
   `Auth token` line, means a setting is missing or something overrides it.
3. Claude Desktop signs in through the same browser step on first start and then uses the gateway for its Claude and
   Code tabs ([connect Claude Desktop](https://code.claude.com/docs/en/claude-apps-gateway#connect-claude-desktop)).
4. Work as usual. The sign-in renews itself while the work account is valid.

## 3. Every request

```mermaid
sequenceDiagram
    autonumber
    participant CC as Claude Code / Desktop
    participant AG as Claude apps gateway
    participant P as Foundry EU / Anthropic API
    CC->>AG: POST /v1/messages<br/>Authorization: Bearer (gateway sign-in token)
    AG->>AG: Token valid? Group allowed?<br/>Model in the group's policy? Spend limit left?
    alt Refused
        AG-->>CC: Error (400 for a model outside the policy, 429 at a spend limit)
    else Accepted
        AG->>P: Request with the organisation's provider key
        P-->>AG: Streamed answer
        AG-->>CC: Streamed answer
        AG->>AG: Spend per user and group<br/>telemetry to the shared collector
    end
```

Fors takes no part in this request. An application’s request to Fors is unchanged.

## 4. What the developer sees

| Situation | What happens |
|---|---|
| Normal use | Answers stream as usual. |
| Model outside the group’s policy | The model picker does not offer it; a request for it is refused with `400` ([what’s enforced on developers](https://code.claude.com/docs/en/claude-apps-gateway#whats-enforced-on-developers)). |
| Spend limit reached (user or group) | Claude Code warns at 75 % and 95 % of the cap. At the cap, requests are refused with `429` and the administrators’ message until the period resets (UTC) or the limit is raised ([spend limits](https://code.claude.com/docs/en/claude-apps-gateway-spend-limits#how-enforcement-works)). How Claude Desktop shows it is to be tested. |
| Work account disabled or removed from the group | Access ends at the next renewal of the sign-in (within `session.ttl_hours`, one hour by default; [`session`](https://code.claude.com/docs/en/claude-apps-gateway-config#session)). |
| Provider overloaded or failing | The apps gateway tries another upstream if one is configured for the group ([multiple upstreams](https://code.claude.com/docs/en/claude-apps-gateway-config#multiple-upstreams)); otherwise the error reaches Claude Code, which retries. |
| Apps gateway unavailable | Requests fail. Claude Code cannot fall back to another destination, because of [`allowedProviders`](https://code.claude.com/docs/en/settings-reference#allowedproviders). |
| A feature not available through the gateway | Server-side web search, Remote Control, `/design-sync` and `/import` are unavailable ([availability and limitations](https://code.claude.com/docs/en/claude-apps-gateway#availability-and-limitations)). |

## 5. Day to day (administrators)

- **Onboarding:** add the developer to the identity-provider group. Nothing to install or hand out beyond managed
  settings.
- **Offboarding:** disable the account or remove it from the group; no key to revoke.
- **Spend:** per user and group in the apps gateway (Claude Desktop’s admin view, or its spend API); telemetry in the
  shared collector and BI next to Fors’s usage. The provider’s invoice shows the apps gateway’s key separately from
  Fors’s.
- **Applications:** unchanged in Fors: keys, budgets, reports and the Data API.
- **Upgrades:** upgrade the apps gateway first, then raise the pinned client version.

## Outside this setup

- **Unattended CI (`claude -p`), deployed Claude Agent SDK services and standalone API-token agents** cannot sign in to the
  apps gateway (which requires the browser device flow and offers no service tokens). Leave `forceLoginMethod` and
  `forceLoginGatewayUrl` **off** CI runners and agent containers, issue each pipeline or agent its own Fors virtual key
  (`fors-sk-…`, or an Integration assigned key for multi-department agent platforms) and point it at Fors’s `/v1/messages`
  or `/v1/chat/completions` ([Standalone agents, CI and the Claude Agent SDK](claude-apps-gateway.md#standalone-agents-ci-claude--p-and-the-claude-agent-sdk)).
  *(By contrast, local `claude -p` or Agent SDK runs started on a developer’s own signed-in laptop automatically reuse
  that laptop’s gateway sign-in and policies; setting `ANTHROPIC_API_KEY` on a laptop with `forceLoginMethod: "gateway"`
  makes `claude` exit at startup.)*
- **Claude Team or Enterprise seats**, if the organisation allows them, go directly to Anthropic and are governed in the
  Claude admin console. A machine signed in through the apps gateway (or sending a gateway credential to Fors) neither uses
  nor charges a saved `claude.ai` subscription ([subscriptions and gateways](https://code.claude.com/docs/en/gateways#subscriptions-and-gateways)),
  and seat holders need a separate MDM profile because `allowedProviders: ["gateway"]` blocks `claude.ai` Desktop Cowork
  sessions.
- **Claude Code on the web and Claude Tag** are not part of a gateway deployment
  ([cloud sessions, Claude Tag and Remote Control](https://code.claude.com/docs/en/llm-gateway-connect#cloud-sessions-claude-tag-and-remote-control)).
- **Direct calls from Claude Code:** background traffic, the fast-mode availability check and the WebFetch domain check go
  to `api.anthropic.com` directly. The security baseline turns them off with `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1`
  and `skipWebFetchPreflight: true` ([traffic outside the gateway path](https://code.claude.com/docs/en/llm-gateway-connect#turn-off-traffic-outside-the-gateway-path); [security baseline](claude-apps-gateway.md#claude-code-security-baseline)).

## Sources

Anthropic’s documentation, read on 2026-12-16: [Claude apps gateway](https://code.claude.com/docs/en/claude-apps-gateway),
[its configuration](https://code.claude.com/docs/en/claude-apps-gateway-config), [spend limits](https://code.claude.com/docs/en/claude-apps-gateway-spend-limits), [Claude Desktop configuration](https://claude.com/docs/third-party/claude-desktop/configuration), [deployment and operations](https://code.claude.com/docs/en/claude-apps-gateway-deploy), [Roll out a gateway](https://code.claude.com/docs/en/llm-gateway-rollout), [Connect Claude Code to a gateway](https://code.claude.com/docs/en/llm-gateway-connect) and the
[settings reference](https://code.claude.com/docs/en/settings-reference#allowedproviders). The plan lists them by topic: [Sources](claude-apps-gateway.md#sources).
