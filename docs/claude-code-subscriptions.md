# Can Fors use a developer’s Claude subscription?

**Yes, for the organisation’s own Claude Code users on the unmodified client, with a small new handler in Fors.**
Today Fors requires a virtual key and sends the configured provider’s credentials upstream. A signed-in Claude Code
client pointed at Fors with only `ANTHROPIC_BASE_URL` fails authentication, and no provider setting changes that.

| What the user wants | Recommendation | Whose usage applies |
|---|---|---|
| Use their own plan in Claude Code today | Sign in directly to Claude Code if organisational policy allows it. This bypasses Fors controls. | The signed-in Claude account |
| Keep Claude Code traffic under Fors controls today | Use a Fors virtual key and an API-backed Claude deployment. Set `CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS=1` until Fors forwards `anthropic-beta` ([below](#a-gap-in-the-ordinary-route)). | The configured provider account |
| Use their organisation seat in Claude Code through Fors | Pilot the subscription route described below, for Team or Enterprise seats of the organisation only. | The signed-in Claude account, including any applicable paid usage |
| Use Claude from Källa, an OpenAI-compatible client, or a third-party agent product | Keep the existing API-backed route. | The configured provider account |

How it looks to administrators and developers: [user flow](claude-code-subscriptions-user-flow.md).

This is a review of the source of Fors at `e038e13` and of Anthropic’s documentation, both on 2026-12-16. No live
subscription or billing test was performed.

## What Anthropic documents

**The gateway may forward the login.** With only `ANTHROPIC_BASE_URL` set, requests go to the gateway but “a saved
claude.ai login remains the active credential, so its usage limits and billing apply”. Gateways that pass this traffic
on to Anthropic “must forward `Authorization` and the OAuth capability in `anthropic-beta`”. Any of these replaces the
login, in this order: `ANTHROPIC_AUTH_TOKEN`, an approved `ANTHROPIC_API_KEY`, `apiKeyHelper`, `CLAUDE_CODE_OAUTH_TOKEN`
and profile credentials. A company gateway sign-in also replaces it. In `/status`, a `Login method` line naming a
claude.ai account confirms the subscription is in use. See [Subscriptions and gateways](https://code.claude.com/docs/en/llm-gateway#subscriptions-and-gateways)
and [authentication precedence](https://code.claude.com/docs/en/authentication).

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
  which program sent it.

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

### A gap in the ordinary route

The same header loss affects the API-backed route today. Fors sends no client `anthropic-beta`, so a Claude Code request
whose body uses a beta field fails with `400`. Forwarding `anthropic-*` request headers on the native `/v1/messages` and
`count_tokens` passthrough to a direct Anthropic deployment is a small, independent fix, and the same rule the
subscription route needs. Until then, `CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS=1` works around it.

## Proposed pilot

### A separate handler, not a mode of the pipeline

Running subscription traffic through [GatewayRequestHandler](../src/Fors.Gateway/Requests/GatewayRequestHandler.cs) would need
an exception in almost every stage: routing rules, translation, retries, fallback, circuit breaking and cooldowns, budget
reservations in two places, cost headers and stream comments, reconciliation, PII redaction, request policy and error
rewriting. One missed branch either sends the user’s token somewhere else or charges API spend, and every future feature
would have to remember the exception.

Instead, add a small handler for the two POST paths of a dedicated route. It shares no routing or provider code with the
ordinary endpoint, whose behaviour stays unchanged by construction:

1. **Authenticate** the Fors key from `x-fors-api-key`. Reuse key status, ownership, IP and throttle checks by letting
   `AuthenticateAsync` take the presented key instead of calling `ExtractKey`.
2. **Check** the model allow-list, request and token rate limits (`AcquireRateLimitAsync`), the attachment policy
   ([AttachmentScanner](../src/Fors.Domain/ContentGuard/AttachmentScanner.cs)) and provider tools
   ([ProviderFeaturePolicy](../src/Fors.Domain/Providers/ProviderFeaturePolicy.cs), which only inspects `/v1/messages`).
3. **Forward** to `https://api.anthropic.com`, a constant in code (configurable only in tests), never a catalogue URL.
4. **Relay** the answer unchanged, counting tokens with the existing `AnthropicAdapter.Passthrough`.
5. **Record** usage once through [RequestAccounting](../src/Fors.Gateway/Requests/RequestAccounting.cs) with `knownCostUsd: 0`.

This removes most of the hard cases: no Foundry endpoint that also reports `ProviderType.Anthropic`, no change to
`ProviderCall`, `ProviderAccount` or the catalogue cache, no shared cooldown, no reservation to exclude.

### Client configuration

The following is a **proposed** configuration; Fors does not recognise this route or header today.

```bash
export ANTHROPIC_BASE_URL="https://gateway.example.org/claude-code"
export ANTHROPIC_CUSTOM_HEADERS="x-fors-api-key: ${FORS_VIRTUAL_KEY}"
```

A path prefix on the existing gateway host is enough; a dedicated origin is optional. Deliver the base URL, the header
and `allowedProviders: ["customEndpoint"]`, `forceLoginOrgUUID` and `disableWorkflows` through managed settings, and the
Fors key through managed secret distribution, never repository settings. Remove `ANTHROPIC_AUTH_TOKEN`,
`ANTHROPIC_API_KEY` and `apiKeyHelper` from the environment and settings files. The developer signs in through Claude
Code as usual. [LiteLLM uses the same two-credential pattern](https://docs.litellm.ai/docs/tutorials/claude_code_max_subscription).

| Credential | Receiver and purpose |
|---|---|
| `x-fors-api-key` | Fors authenticates the key, attributes usage and enforces policy. Never forwarded. |
| `Authorization: Bearer …` | Anthropic authenticates the Claude login. Forwarded for this request only. |

Require exactly one of each. Refuse `x-api-key`, `api-key`, `x-fors-on-behalf-of`, a missing credential and a
malformed header. Add `x-fors-api-key` to `HiddenHeaders` in [RequestStages](../src/Fors.Gateway/Requests/RequestStages.cs) in
case it reaches the ordinary endpoint. Keep both secrets out of logs, telemetry, exception details, usage records and
test captures.

The documentation does not say whether Claude Code also sends custom headers on its direct calls to `api.anthropic.com`.
Assume the Fors key can leak there, which is one reason to make pilot keys useless elsewhere (next section).

### Catalogue and keys

Register a catalogue provider for the route, for example “Claude subscription”, of a new provider type with no
credential and no adapter, with zero-price deployments for the approved Claude model IDs. The handler uses it only to
check the requested model and to attribute usage; it never reads its URL or credential. Existing reports by provider
then show subscription traffic separately at zero Fors spend, without a schema change. The admin API’s provider
validation may need an exception for a provider without base URL or credential.

- Exclude the new type in [RouteSelector](../src/Fors.Domain/Routing/RouteSelector.cs), so ordinary requests never reach it.
- Give pilot keys `AllowedProviders` containing only that provider, so they cannot buy API usage on the ordinary endpoint.
- Refuse, when a key is configured, pilot keys whose team or key policy rewrites or calls out: PII redaction or
  on-prem-only routing, request policy (system prompt, overrides, output caps), routing rules and the content guard.
  Checking at configuration time keeps the handler free of those stages. PII blocking could be added later, since it
  only inspects.

### Request handling

- Match the path, keep the query string (`?beta=true`) and send the body bytes as received. Fors’s limit
  (`MaxRequestBodyBytes`, 16 MiB) leaves room for `safeguards`.
- Forward `authorization`, every `anthropic-*` header, `content-type`, `accept` and `user-agent`. Copy no other
  client header. The `x-claude-code-session-id` and agent headers are for the gateway; record the session ID if useful.
- Use a dedicated `HttpClient` with `AllowAutoRedirect = false`, `UseCookies = false` and no response compression on
  streams. [ProviderHttpClient](../src/Fors.Infrastructure/Providers/ProviderHttpClient.cs) disables redirects but keeps the
  default cookie container, which a shared client would share across users.
- No retries, no fallback, no circuit breaker. Cancel upstream when the client disconnects.
- Answer `HEAD /api/hello` cheaply or refuse it.

### Response handling

- Return Anthropic’s status and body unchanged, for successes and errors, streamed or not. Flush each SSE event,
  including pings.
- Forward `content-type`, `request-id`, `retry-after`, `x-should-retry` and every `anthropic-*` response header,
  including `anthropic-ratelimit-unified-*`. Drop `set-cookie` and hop-by-hop headers.
- An upstream 401, 403 or 429 concerns only that user: it never affects another user or deployment.
- Fors’s own refusals use the Anthropic error shape and an `x-fors-*` header, so they are distinguishable. Test how
  Claude Code reacts to a refused Fors key: a `401` may look like an expired Claude login and prompt `/login`.

### Accounting

Record tokens, latency, outcome and Fors key once per request. Keep request, concurrency and token quotas; token
counting stays free. Fors spend is zero and the handler makes no budget reservation, so no cost header or stream cost
comment is written. If useful, show an API-equivalent estimate separately, labelled as such: zero Fors spend says
nothing about the user’s actual bill. Anthropic controls [plan limits, usage credits and consumption-based plans](https://support.claude.com/en/articles/11647753-how-do-usage-and-length-limits-work).

## What would justify enabling it

1. **Gateway tests** in [GatewayTests](../tests/Fors.Gateway.Tests/GatewayTests.cs) with synthetic credentials and a
   controlled upstream: both endpoints, query, header and body fidelity, unknown beta values, tool calls, JSON, SSE pings,
   `safeguard_results`, cancellation, error bodies and rate-limit headers passed unchanged, and unchanged behaviour of
   the ordinary endpoint.
2. **Isolation tests**: two users concurrently with different bearers and cookies from upstream; a redirect; a revoked or
   disabled key; a pilot key on the ordinary endpoint; an ordinary key on the subscription route; upstream 401, 403, 429
   and 5xx. Assert one destination, no retry, no effect on other users, no secret in logs, zero spend and one usage
   record per authenticated request.
3. **A client check** with the current Claude Code release: that it keeps the base URL’s path prefix, which credential
   `/status` shows, and how it presents a refused Fors key and a plan limit.
4. **A pilot**, after Anthropic and the organisation approve the terms and data handling: one eligible seat with
   non-sensitive input. Verify plan usage in Claude, attribution in Fors, no API charge, and sign-in renewal and
   revocation without capturing real tokens. Keep the route off until these pass, and test again with each Claude Code
   release rather than relying on an observed header list.
