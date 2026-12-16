# Anthropic’s Claude apps gateway and Fors

How Anthropic’s [Claude apps gateway](https://code.claude.com/docs/en/claude-apps-gateway) relates to the
[proposed Claude Code subscription route](claude-code-subscriptions.md) and to Fors’s ordinary API-backed route. Based on
Anthropic’s documentation read on 2026-12-16 ([overview](https://code.claude.com/docs/en/claude-apps-gateway),
[configuration](https://code.claude.com/docs/en/claude-apps-gateway-config), [rollout](https://code.claude.com/docs/en/llm-gateway-rollout)).
Nothing here has been tested with Fors.

**In short:** the Claude apps gateway cannot carry a developer’s Claude subscription, and a machine signed in through
it cannot use the subscription route. It can sit **in front of** Fors’s ordinary route, which gives single sign-on,
per-group Claude Code settings and Claude Desktop coverage, with Fors keeping residency routing, budgets, PII rules and
accounting. That path is paid by the organisation’s API accounts, not by the seats.

## What it is

- **Self-hosted, shipped by Anthropic.** It is part of the `claude` binary (`claude gateway --config gateway.yaml`), runs
  only on Linux, typically as a container, and needs PostgreSQL 11 or later (device sign-in, rate-limit counters, spend
  and audit tables). Claude Code 2.1.195 or later on the server and every developer machine.
- **Single sign-on.** Developers sign in through the organisation’s OIDC identity provider (Entra ID, Okta, Google
  Workspace, Keycloak and others; not SAML or LDAP) and get short-lived gateway tokens. They need no Claude account,
  subscription or API key.
- **The organisation’s upstream credentials.** Upstreams can be the Anthropic API, Amazon Bedrock, Claude Platform on
  AWS, Google Cloud, or Microsoft Foundry, with failover between them. The gateway holds the credential.
- **Controls:** models and Claude Code settings per identity-provider group, pushed to clients; per-user and per-group
  spend limits; telemetry (token counts, model, user, latency; no prompt or completion content); an audit log.
- **Surfaces:** Claude Code in the terminal, and Claude Desktop with an opt-in (`bootstrapUrl` in Desktop’s managed
  configuration), after which Desktop “sends model requests from every enabled tab through the gateway”. Not available
  through it: server-side web search, Remote Control, `/design-sync`, `/import`, and CI service tokens.

## It does not forward subscriptions

“A gateway sign-in takes the place of a Claude for Teams or Enterprise login.” Every upstream uses the credential
configured in the gateway, so seat usage never reaches Anthropic through it.

The `anthropic` upstream accepts an `oauth_token`, but that is one token, read at startup, used for every developer.
Putting a subscription login there would pool one seat across many users, which Anthropic’s
[credential rules](https://code.claude.com/docs/en/legal-and-compliance#authentication-and-credential-use) forbid. Do not do it.

## It cannot be combined with the subscription route

The two need opposite managed settings on the developer’s machine:

| | Subscription route through Fors | Claude apps gateway |
|---|---|---|
| Credential sent | The claude.ai login, plus the Fors key in `x-fors-api-key` | The gateway’s single sign-on token |
| Sign-in setting | `forceLoginOrgUUID` | `forceLoginMethod: "gateway"` and `forceLoginGatewayUrl` |
| Destination setting | `allowedProviders: ["customEndpoint"]` | `allowedProviders: ["gateway"]` |

Anthropic’s rollout page also warns against combining `forceLogin*` keys with gateway credentials. A device is in one
mode or the other; an organisation can run both for different groups of devices.

Putting Fors **in front of** a Claude apps gateway is not described by Anthropic and has no benefit: the apps gateway
needs its own sign-in, and its upstream would still be paid by the organisation.

## In front of Fors’s ordinary route

The configuration reference allows a `provider: anthropic` upstream whose `base_url` is “a proxy you run”. Pointed at
Fors, the apps gateway sends its upstream key as `x-api-key`, which Fors accepts as a virtual key. An illustrative
configuration (check the key names against the configuration reference):

```yaml
upstreams:
  - provider: anthropic
    name: fors
    base_url: https://gateway.example.org   # Fors's ordinary /v1/messages
    auth:
      api_key: ${FORS_VIRTUAL_KEY}
    forward_user_identity: true             # adds x-claude-gateway-user-id and -email
```

```mermaid
flowchart LR
    CLI[Claude Code] -->|SSO token| AG[Claude apps gateway]
    DT[Claude Desktop] -->|SSO token| AG
    AG -->|x-api-key: Fors key<br/>x-claude-gateway-user-*| F[Fors ordinary route]
    F --> P1[Foundry EU]
    F --> P2[Anthropic API]
    F --> P3[On-prem models]
```

The division of work:

| Concern | Claude apps gateway | Fors |
|---|---|---|
| Developer sign-in | Single sign-on, short-lived tokens | One key per apps-gateway upstream |
| Claude Code and Desktop settings | Per identity-provider group | — |
| Models offered to developers | Per group | Catalogue, aliases and the key’s allow-list |
| Residency, providers, fallback | — | Residency rules, routing, fallback between deployments |
| PII and content rules | — | Per key, but only those that do not rewrite the body (below) |
| Spend | Per user and per group, at its own prices | Budgets at the catalogue’s prices |
| Usage records | Telemetry export | Usage records, reports, Data API |

### What has to be true

1. **Fors forwards `anthropic-beta`.** Today it does not ([the gap in the ordinary route](claude-code-subscriptions.md#a-gap-in-the-ordinary-route)),
   so Claude Code requests that use beta body fields fail with `400`. Until it is fixed, set
   `CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS=1` through the apps gateway’s policy.
2. **The key’s policy does not rewrite the body.** Claude Code requires the `system` array, tools and earlier messages
   unchanged. PII redaction, request-policy system prompts and overrides break it; detecting or blocking does not.
3. **Fors serves the model IDs Claude Code sends**, through deployments or aliases named like `claude-…`, or the apps
   gateway maps them with `models[].upstream_model`.
4. **One place for spend limits.** Both gateways can enforce spend. Keep budgets in Fors, which knows the providers’
   real prices, and leave the apps gateway’s limits off, or use its limits only per user if Fors cannot attribute per user.

### Attribution

Every request reaches Fors with the apps gateway’s key, so by default Fors sees one caller.

- **Per team, without changes to Fors:** the apps gateway can send each identity-provider group to its own upstream
  (`groups` on an upstream, Claude Code 2.1.314 or later). Give each group its own upstream with its own Fors key, and
  Fors attributes usage and enforces budgets per team. Give each group exactly one upstream, so a refused request is not
  retried on another team’s key: the apps gateway fails over on `401`, `403`, `404`, `429` and `5xx`.
- **Per developer, with a change to Fors:** with `forward_user_identity`, the apps gateway adds
  `x-claude-gateway-user-id` and `x-claude-gateway-user-email`. Fors could record them on the usage record, trusted only
  from keys marked as an apps gateway’s. `x-fors-on-behalf-of` does not fit: the apps gateway sends only fixed headers.
  Fors does not receive the `x-claude-code-*` headers in this setup.

### Cost of running it

A second service to run and upgrade with Claude Code’s release cadence: a Linux container, a PostgreSQL database, an
OIDC client registration, TLS and a public URL for the device sign-in flow. The organisation’s identity provider can be
the one Fors already uses for its admin console, with a separate client registration.

## Choosing

| Goal | Setup | Who pays | Terminal | Desktop |
|---|---|---|---|---|
| Use the Team or Enterprise seats already paid for | [Fors subscription route](claude-code-subscriptions.md) | The Claude seats | Yes | No |
| Central control everywhere, with single sign-on and no Fors keys on laptops | Claude apps gateway in front of Fors’s ordinary route | API accounts through Fors | Yes | Yes |
| The simplest central control | Fors’s ordinary route with a key per developer | API accounts through Fors | Yes | With Desktop’s own gateway configuration; untested |

Anthropic’s documented, supported way to govern Claude centrally is API-billed; forwarding a subscription appears only in
the general note on [subscriptions and gateways](https://code.claude.com/docs/en/llm-gateway#subscriptions-and-gateways).
When the organisation asks Anthropic about the subscription route, it should also ask whether the Claude apps gateway is
the recommended alternative.

## Open questions

- Whether anything may sit in front of a Claude apps gateway; the documentation only describes a proxy behind it.
- How the apps gateway passes `anthropic-beta` and the body to an `anthropic` upstream that is a proxy: the documentation
  implies unchanged, as for the Anthropic API, but does not say.
- How Claude Desktop behaves through the apps gateway with Fors behind it (model IDs, attachments, Fors refusals).
