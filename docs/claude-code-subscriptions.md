# Can Fors use a developer’s Claude subscription?

> **Status: not pursued (2026-12-16).** The plan is to run Anthropic’s Claude apps gateway beside Fors for Claude Code
> and Claude Desktop, paid by the organisation’s provider account: [Claude apps gateway beside Fors](claude-apps-gateway.md).
> This page is kept for its analysis of subscription forwarding and of Claude Code’s gateway protocol.

**Yes, for the organisation’s own Claude Code users on the unmodified CLI, with a small built-in route in Fors that is
off by default.** Today Fors requires a virtual key and sends the configured provider’s credentials upstream. A
signed-in Claude Code client pointed at Fors with only `ANTHROPIC_BASE_URL` fails authentication, and no provider
setting changes that.

| What the user wants | Recommendation | Whose usage applies |
|---|---|---|
| Interactive Claude Code or Claude Desktop under central SSO | Run Anthropic’s [Claude apps gateway beside Fors](claude-apps-gateway.md). | The organisation’s provider account |
| Headless CI (`claude -p`), Claude Agent SDK services or standalone agents | Use a Fors virtual key (`fors-sk-…`) against Fors’s `/v1/messages` ([standalone agents](claude-apps-gateway.md#standalone-agents-ci-claude--p-and-the-claude-agent-sdk)). Subscription OAuth cannot be used for CI or Agent SDK products. | The configured provider account, through Fors budgets |
| Use their own plan in Claude Code today | Sign in directly to Claude Code if organisational policy allows it. This bypasses Fors controls. | The signed-in Claude account |
| Use their organisation seat in Claude Code through Fors | Not pursued; would require the subscription route analysed below, for Team or Enterprise seats of the organisation only. | The signed-in Claude account, including any applicable paid usage |
| Use Claude Desktop through Fors directly | Only on the API-backed route: with a Fors key in Desktop’s gateway configuration ([Claude Desktop](#claude-desktop)), or through Anthropic’s [Claude apps gateway](claude-apps-gateway.md). | The configured provider account |
| Use Claude from Källa, an OpenAI-compatible client, or a multi-tenant agent platform | Keep Fors’s API-backed route and [Integrations](integrations.md). | The configured provider account, through Fors budgets |

This is a review of the source of Fors at `e038e13` and of Anthropic’s documentation, both on 2026-12-16. No live
subscription or billing test was performed.

## What Anthropic documents

**The gateway may forward the login.** When a gateway credential (`ANTHROPIC_AUTH_TOKEN`, `ANTHROPIC_API_KEY`,
`apiKeyHelper`) or a company gateway sign-in is active, requests carry that credential in place of any saved `claude.ai`
login on the machine, and the subscription is neither used nor charged. With **only** `ANTHROPIC_BASE_URL` set (and no
gateway credential or company sign-in), requests go to the gateway while “a saved claude.ai login remains the active
credential, so its usage limits and billing apply”. Gateways that pass this traffic on to Anthropic “must forward
`Authorization` and the OAuth capability in `anthropic-beta`”. Any of these replaces the login, in this order:
`ANTHROPIC_AUTH_TOKEN`, an approved `ANTHROPIC_API_KEY`, `apiKeyHelper`, `CLAUDE_CODE_OAUTH_TOKEN` and profile
credentials; a company gateway sign-in also replaces it. In `/status`, a `Login method` line naming a claude.ai account
confirms the subscription is in use. See [`gateways#subscriptions-and-gateways`](https://code.claude.com/docs/en/gateways#subscriptions-and-gateways),
[`llm-gateway#subscriptions-and-gateways`](https://code.claude.com/docs/en/llm-gateway#subscriptions-and-gateways) and
[authentication precedence](https://code.claude.com/docs/en/authentication).

**The wire protocol is strict.** The [gateway compatibility guide](https://code.claude.com/docs/en/llm-gateway-protocol) requires:

- `POST /v1/messages`, sent as `/v1/messages?beta=true`; `/v1/messages/count_tokens` is optional (without it Claude
  Code estimates from characters). `HEAD /api/hello` at startup may be refused.
- `anthropic-version` and `anthropic-beta` forwarded verbatim: “don’t allowlist individual values”. More generally, “pass
  `anthropic-*` request headers and request body fields through unchanged”. Stripping the OAuth value fails with `401`;
  stripping a beta header but keeping its body field, or the reverse, fails with `400`.
- An unmodified body: the `system` array exactly as received with its first block first, `tools`, earlier `messages`,
  `cache_control` and `metadata.user_id`. “A gateway that rewrites or redacts request bodies for content inspection
  breaks the pairing … so inspect without modifying.” `safeguards` can add about 1 MB to a request.
- An unbuffered stream that keeps SSE `ping` events and delivers every event through `message_delta` (which carries
  `safeguard_results`) and `message_stop`.
- Upstream error bodies unmodified. Claude Code’s recovery (dropping a rejected beta value, earlier thinking or tool
  search) matches their wording; a gateway’s own envelope breaks it even with the right status code.
- `anthropic-ratelimit-unified-*` on every response, which Claude Code uses to show plan usage and to tell a plan limit
  from a throttle; `x-should-retry` unchanged; `retry-after` in integer seconds.

**A base URL is not complete oversight.** The fast-mode availability check and the WebFetch domain check call
`api.anthropic.com` directly. Organisation policy is [not fetched with a custom base URL](https://code.claude.com/docs/en/llm-gateway#keep-dynamic-workflows-off-in-gateway-sessions),
so set restrictions such as `disableWorkflows` in managed settings. Managed `allowedProviders: ["customEndpoint"]` with the
gateway URL in the managed `env` block makes Claude Code refuse any other destination (Claude Code 2.1.285 or later).

## Terms: limit it to the organisation’s own seats

Anthropic’s [authentication and credential rules](https://code.claude.com/docs/en/legal-and-compliance#authentication-and-credential-use)
say developers “may not collect, store, or intermediate Claude.ai credentials or session tokens”, and may not “route
requests through Free, Pro, Max, or Ultra plan credentials on behalf of their users”. The gateway documentation, on the
other hand, describes forwarding the login of a request Claude Code has already authenticated. No page addresses an
organisation’s internal gateway directly.

- Restrict the route to Team or Enterprise seats of the organisation. Enforce this with managed `forceLoginOrgUUID`,
  which makes Claude Code exit when the login belongs to another organisation. It also ties the Claude account to the
  organisation, which the Fors key alone cannot do.
- Hold the token only for the lifetime of a request. Never store, log or reuse it.
- Do not offer the route to other organisations, as a hosted service or through an Agent SDK product.
- **Confirm the deployment with Anthropic before piloting with real accounts.** A client-supplied header cannot prove
  which program sent it. Ask too whether Anthropic’s [Claude apps gateway](claude-apps-gateway.md), which is API-billed,
  is the recommended alternative.

## Where the current request fails

1. **At the gateway.** [KeyAuthenticator.ExtractKey](../src/Fors.Gateway/Authentication/KeyAuthenticator.cs) reads a bearer
   token before `x-api-key` or `api-key`. A Claude OAuth token fails [VirtualKeyHasher.LooksLikeKey](../src/Fors.Domain/Keys/VirtualKeyHasher.cs),
   so [RequestStages.AuthenticateAsync](../src/Fors.Gateway/Requests/RequestStages.cs) returns `401 invalid_api_key`.
   A Fors key in `x-api-key` alongside the bearer does not change that precedence.
2. **At the provider.** [GatewayRequestHandler](../src/Fors.Gateway/Requests/GatewayRequestHandler.cs) uses a
   [credential cached per provider](../src/Fors.Gateway/Routing/ProviderCredentials.cs). [ProviderCall](../src/Fors.Infrastructure/Providers/ProviderCall.cs)
   carries no incoming headers, and [ProviderAuth](../src/Fors.Infrastructure/Providers/ProviderTransport.cs) applies the
   stored credential and a fixed `anthropic-version`. The user’s bearer, beta values and query string are lost.
3. **On the way back.** [ProviderFailure](../src/Fors.Infrastructure/Providers/ProviderResult.cs) treats an upstream 401 or
   403 as a configuration error and falls back to another deployment, and a 429 as transient, which puts the deployment
   on cooldown for every user. [ProviderErrors](../src/Fors.Gateway/Requests/ProviderErrors.cs) rewrites the error body.
   A developer at a personal plan limit needs the original 429, body and headers.

### Protocol support on the ordinary API-backed route

Fors’s native `/v1/messages` and `/v1/messages/count_tokens` endpoints now forward `?beta=true`, client `anthropic-*`
headers (`anthropic-beta`, `anthropic-version`), `retry-after`, `x-should-retry`, `anthropic-ratelimit-*` and sanitized
`error.details` using the configured provider account’s credential, so headless `claude -p`, the Claude Agent SDK and
standalone API-token agents work directly against Fors without `CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS=1`. Subscription
forwarding still cannot use the ordinary route because the ordinary route authenticates a Fors virtual key and replaces
`Authorization` / `x-api-key` with the provider’s stored API credential, and treats upstream `429` as a deployment quota
for multi-provider fallback rather than an individual user’s plan limit.

## Proposed design

### A built-in route, off by default

The route is part of Fors, not something an administrator builds from catalogue rows. A catalogue provider would have
nothing to configure (the address is fixed, there is no credential and the price is zero), and every place that handles
providers would need an exception: the admin API’s required `BaseUrl`, model discovery, price lists, provider status,
circuit display, config import and export, and ordinary route selection. A hand-kept model list would also break
developers whenever a Claude Code release changes its default model.

- **One switch in Settings**, off by default, stored in [GatewaySettings](../src/Fors.Domain/Entities/GatewaySettings.cs),
  audited, and published to the gateway like the other settings. While it is off, the route answers `404`. Turning it on
  is a gateway administrator’s decision: it sends content to Anthropic outside the residency rules of the catalogue, and
  it should wait for the confirmation of terms above.
- **Models:** any model ID starting with `claude-` by default, so a new Claude model works without an administrator.
  Anthropic refuses IDs it does not know. The setting can narrow this to a list, and a key’s `AllowedModels` still applies.
- **Two endpoints** in [GatewayEndpoints](../src/Fors.Domain/GatewayEndpoints.cs), for example `/claude-code/v1/messages`
  and `/claude-code/v1/messages/count_tokens`, mapped in [GatewayRoutes](../src/Fors.Gateway/GatewayRoutes.cs) to the new
  handler instead of `GatewayRequestHandler`.

### A separate handler, not a mode of the pipeline

Running subscription traffic through [GatewayRequestHandler](../src/Fors.Gateway/Requests/GatewayRequestHandler.cs) would need
an exception in almost every stage: routing rules, translation, retries, fallback, circuit breaking and cooldowns, budget
reservations in two places, cost headers and stream comments, reconciliation, PII redaction, request policy and error
rewriting. One missed branch either sends the user’s token somewhere else or charges API spend, and every future feature
would have to remember the exception.

The new handler shares no routing or provider code with the ordinary endpoints, whose behaviour stays unchanged by
construction:

1. **Authenticate** the Fors key from `x-fors-api-key`. Reuse key status, ownership, IP and throttle checks by letting
   `AuthenticateAsync` take the presented key instead of calling `ExtractKey`.
2. **Check** the model, request and token rate limits (`AcquireRateLimitAsync`), the attachment policy
   ([AttachmentScanner](../src/Fors.Domain/ContentGuard/AttachmentScanner.cs)) and provider tools
   ([ProviderFeaturePolicy](../src/Fors.Domain/Providers/ProviderFeaturePolicy.cs), which only inspects `/v1/messages`).
3. **Forward** to `https://api.anthropic.com`, a constant in code (configurable only in tests).
4. **Relay** the answer unchanged, counting tokens with the existing `AnthropicAdapter.Passthrough`.
5. **Record** usage once through [RequestAccounting](../src/Fors.Gateway/Requests/RequestAccounting.cs) with `knownCostUsd: 0`.

There is no catalogue row for ordinary routing to reach, no Foundry endpoint that also reports `ProviderType.Anthropic`,
no change to `ProviderCall` or the catalogue cache, no shared cooldown and no reservation to exclude.

### Keys

A new flag on [VirtualKey](../src/Fors.Domain/Entities/VirtualKey.cs), for example *Claude Code subscription*, makes a key
usable on this route and nowhere else: the ordinary endpoints refuse it, and the route refuses keys without it. A pilot key
therefore cannot buy API usage, and if it leaks it is useless without a valid Claude login of the organisation.

The handler has no stages that rewrite or call out, so it refuses requests from a key whose effective team and key policy
needs one: PII redaction or on-prem-only routing, a request policy (system prompt, overrides, output caps), the content
guard, or allowed residencies without `External`. The admin API checks the same when the flag is set, so the administrator
learns it early; the handler’s check covers a team policy changed later. Routing rules do not apply to the route. PII
blocking could be added later, since it only inspects.

### Client configuration

The following is a **proposed** configuration; Fors does not recognise this route or header today.

```bash
export ANTHROPIC_BASE_URL="https://gateway.example.org/claude-code"
export ANTHROPIC_CUSTOM_HEADERS="x-fors-api-key: ${FORS_VIRTUAL_KEY}"
```

Deliver the base URL, `allowedProviders: ["customEndpoint"]`, `forceLoginOrgUUID` and `disableWorkflows` through managed
settings, and each developer’s Fors key through managed secret distribution, never repository settings. Remove
`ANTHROPIC_AUTH_TOKEN`, `ANTHROPIC_API_KEY` and `apiKeyHelper` from the environment and settings files. The developer
signs in through Claude Code as usual. [LiteLLM uses the same two-credential pattern](https://docs.litellm.ai/docs/tutorials/claude_code_max_subscription).

| Credential | Receiver and purpose |
|---|---|
| `x-fors-api-key` | Fors authenticates the key, attributes usage and enforces policy. Never forwarded. |
| `Authorization: Bearer …` | Anthropic authenticates the Claude login. Forwarded for this request only. |

Require exactly one of each. Refuse `x-api-key`, `api-key`, `x-fors-on-behalf-of`, a missing credential and a
malformed header. Add `x-fors-api-key` to `HiddenHeaders` in [RequestStages](../src/Fors.Gateway/Requests/RequestStages.cs) in
case it reaches an ordinary endpoint. Keep both secrets out of logs, telemetry, exception details, usage records and
test captures.

The documentation does not say whether Claude Code also sends custom headers on its direct calls to `api.anthropic.com`.
Assume the Fors key can leak there; the key flag above makes that harmless. Note also that when a gateway credential is
supplied only through `ANTHROPIC_CUSTOM_HEADERS` (with neither `Authorization` nor `x-api-key` resolved from a gateway
credential variable), Claude Code skips `GET /v1/models` gateway discovery (`[gatewayDiscovery] skipped`) and falls back
to its built-in model list ([model discovery](https://code.claude.com/docs/en/llm-gateway-protocol#model-discovery)).

### Request handling

- Match the path, keep the query string (`?beta=true`) and send the body bytes as received. Fors’s limit
  (`MaxRequestBodyBytes`, 16 MiB) leaves room for `safeguards`.
- Forward `authorization`, every `anthropic-*` header, `content-type`, `accept` and `user-agent`. Copy no other
  client header. The `x-claude-code-session-id` and agent headers are for the gateway; record the session ID if useful.
- Use a dedicated `HttpClient` with `AllowAutoRedirect = false`, `UseCookies = false` and no response compression on
  streams. [ProviderHttpClient](../src/Fors.Infrastructure/Providers/ProviderHttpClient.cs) disables redirects but keeps the
  default cookie container, which a shared client would share across users.
- No retries, no fallback, no circuit breaker. Cancel upstream when the client disconnects.
- Answer `HEAD /claude-code/api/hello` cheaply or refuse it.

### Response handling

- Return Anthropic’s status and body unchanged, for successes and errors, streamed or not. Flush each SSE event,
  including pings.
- Forward `content-type`, `request-id`, `retry-after`, `x-should-retry` and every `anthropic-*` response header,
  including `anthropic-ratelimit-unified-*`. Drop `set-cookie` and hop-by-hop headers.
- An upstream 401, 403 or 429 concerns only that user: it never affects another user.
- Fors’s own refusals use the Anthropic error shape and an `x-fors-*` header, so they are distinguishable. Test how
  Claude Code reacts to a refused Fors key: a `401` may look like an expired Claude login and prompt `/login`.

### Accounting

Record tokens, latency, outcome and Fors key once per request. Keep request, concurrency and token quotas; token
counting stays free. Fors spend is zero and the handler makes no budget reservation, so no cost header or stream cost
comment is written.

[UsageRecord](../src/Fors.Domain/Entities/UsageRecord.cs) needs no catalogue row: `ProviderAccountId` and
`ModelDeploymentId` stay empty, `ProviderName` gets a fixed label such as “Claude subscription”, and `Endpoint` holds one
of the two new endpoints. `Endpoint` is also kept in [monthly totals](../src/Fors.Domain/Entities/UsageMonthlyTotal.cs), so
the distinction survives retention. Reports and the usage dashboard read the provider fields; check that they show
these records under that label rather than as unattributed.

If useful, show an API-equivalent estimate separately, labelled as such: zero Fors spend says nothing about the user’s
actual bill. Anthropic controls [plan limits, usage credits and consumption-based plans](https://support.claude.com/en/articles/11647753-how-do-usage-and-length-limits-work).

## Claude Desktop

The subscription route is for Claude Code in a terminal. Claude Desktop does not read `ANTHROPIC_BASE_URL` or
`settings.json`; it routes through a gateway only with its [third-party inference configuration](https://claude.com/docs/third-party/claude-desktop/gateway)
(distributed by MDM, or entered in Developer mode). In that mode Desktop sends a gateway credential of its own, a static
key (`inferenceGatewayApiKey`), a single sign-on token or a credential helper’s output, as `Authorization: Bearer` or
`x-api-key`. The documentation does not describe Desktop forwarding a claude.ai login to a gateway, so Desktop cannot use
this route.

- **Desktop signed in to claude.ai without a gateway configuration** talks to Anthropic directly and bypasses Fors.
- **Desktop with a gateway configuration** could use Fors’s ordinary API-backed route, with a Fors key as
  `inferenceGatewayApiKey`, and the organisation’s API account pays. The documentation says the Claude and Code tabs then
  send their model requests to the gateway; Anthropic-hosted cloud environments and Remote Control are unavailable. This
  has not been tested live with Claude Desktop against Fors.
- **Through Anthropic’s Claude apps gateway**, Desktop opts in with `bootstrapUrl` and sends every enabled tab through
  it, with single sign-on instead of keys on laptops ([Claude apps gateway beside Fors](claude-apps-gateway.md)).
- Claude Code on the web and Claude Tag are not part of a gateway deployment.

## What would justify enabling it

1. **Gateway tests** in [GatewayTests](../tests/Fors.Gateway.Tests/GatewayTests.cs) with synthetic credentials and a
   controlled upstream: both endpoints, query, header and body fidelity, unknown beta values, tool calls, JSON, SSE pings,
   `safeguard_results`, cancellation, error bodies and rate-limit headers passed unchanged, the route answering `404`
   while the setting is off, and unchanged behaviour of the ordinary endpoints.
2. **Isolation tests**: two users concurrently with different bearers and cookies from upstream; a redirect; a revoked or
   disabled key; a subscription key on an ordinary endpoint; an ordinary key on the route; a key whose team policy
   redacts; upstream 401, 403, 429 and 5xx. Assert one destination, no retry, no effect on other users, no secret in
   logs, zero spend and one usage record per authenticated request.
3. **A client check** with the current Claude Code release: that it keeps the base URL’s path prefix, which credential
   `/status` shows, and how it presents a refused Fors key and a plan limit.
4. **A pilot**, after Anthropic and the organisation approve the terms and data handling: one eligible seat with
   non-sensitive input. Verify plan usage in Claude, attribution in Fors, no API charge, and sign-in renewal and
   revocation without capturing real tokens. Keep the setting off until these pass, and test again with each Claude Code
   release rather than relying on an observed header list.
