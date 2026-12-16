# Gemini review: Claude apps gateway and subscription docs

**Reviewed on 2026-12-17** against branch `docs/claude-code-subscriptions` at `fc00a71`, Fors’s source and documentation, and Anthropic’s Claude Code LLM gateway / Claude apps gateway documentation:

- [README.md](../README.md)
- [docs/claude-apps-gateway.md](claude-apps-gateway.md)
- [docs/claude-apps-gateway-user-flow.md](claude-apps-gateway-user-flow.md)
- [docs/claude-code-subscriptions.md](claude-code-subscriptions.md)

## Summary

The core architectural decision—running Anthropic’s self-hosted `claude gateway` **beside** Fors as an isolated deployment for Claude Code and Claude Desktop, while keeping applications (Källa, chatbots, OpenAI-compatible tools) on Fors—is well-reasoned and aligns with Fors’s existing boundaries. Keeping these pages out of [`site/content.mjs`](../site/content.mjs) while linking the plan under maintainer docs in [`README.md`](../README.md) also matches the proposal status.

Below are what holds up well and six concrete gaps or discrepancies to tighten against Anthropic’s gateway documentation and Fors’s codebase.

## What holds up well

- **Alignment with Fors’s ADRs and trust boundaries.** Keeping per-developer identity, spend and session state in the apps gateway avoids breaking [ADR 003](adr.md) (metadata-only accounting) and the [integrations rule](integrations.md#run-metadata) (*ids only: no names, content or user ids*). Keeping `claude gateway` on its own host, network zone and PostgreSQL instance isolates MDM-equivalent client-policy risk from Fors’s provider credential store and decouples Fors’s rolling updates from Claude Code’s release cadence.
- **Accuracy on Anthropic’s gateway constraints.** The documents accurately capture:
  - that gateway single sign-on replaces a `claude.ai` Team or Enterprise login (subscriptions cannot ride through `claude gateway`);
  - version gates (`2.1.195` for `claude gateway`, `2.1.285` for `allowedProviders`, `4.23118.0` for Desktop spend-limit views);
  - `/login` requiring a host name that resolves to private addresses (RFC 1918, CGNAT `100.64.0.0/10`, IPv6 ULA, loopback) plus `CLAUDE_GATEWAY_ALLOW_LOOPBACK=1` for local loopback OIDC issuers;
  - keeping `allowedProviders` off the gateway host itself so `claude gateway` does not refuse to start;
  - `session.ttl_hours` (1 hour default), 256 concurrent upstream requests per replica, `load_test_mode`, `config.load` SHA-256 audit events, and pinning client versions (`requiredMaximumVersion`, `DISABLE_UPDATES`).
- **Root-cause diagnosis of subscription forwarding in Fors.** [claude-code-subscriptions.md](claude-code-subscriptions.md#where-the-current-request-fails) accurately traces why a signed-in Claude Code client fails against Fors today: [`KeyAuthenticator.ExtractKey`](../src/Fors.Gateway/Authentication/KeyAuthenticator.cs) prefers `Authorization: Bearer` over `x-api-key`, [`ProviderAuth.Apply`](../src/Fors.Infrastructure/Providers/ProviderTransport.cs) overwrites `Authorization` and hardcodes `anthropic-version: 2023-06-01`, [`ProviderFailure.KindForStatus`](../src/Fors.Infrastructure/Providers/ProviderResult.cs) classifies `401`/`403` as `ProviderConfig` (triggering fallback) and `429` as `Transient` (cooling down the deployment for all callers), and [`UsageMonthlyTotal`](../src/Fors.Domain/Entities/UsageMonthlyTotal.cs) indeed preserves nullable `ProviderAccountId`/`ModelDeploymentId` alongside `ProviderName` and `Endpoint`.
- **Internal links.** Every relative Markdown link, C# source path and heading anchor across all four touched files resolves cleanly.

## Findings

### 1. Fors’s `/v1/messages` route has four more `llm-gateway-protocol` gaps than the two named

Both [claude-apps-gateway.md](claude-apps-gateway.md#what-is-shared-with-fors) (and [In front of Fors instead](claude-apps-gateway.md#in-front-of-fors-instead)) and [claude-code-subscriptions.md](claude-code-subscriptions.md#a-gap-in-the-ordinary-route) describe `anthropic-*` request header forwarding and keeping `error.details` in [`ProviderErrors`](../src/Fors.Gateway/Requests/ProviderErrors.cs) as the protocol changes Fors needs for Claude Code on `/v1/messages`. Checking Fors’s pipeline against Anthropic’s [gateway compatibility guide](https://code.claude.com/docs/en/llm-gateway-protocol) shows four further incompatibilities (which strengthen the case for running the apps gateway *beside* Fors rather than in front of it):

1. **Incoming query string (`?beta=true`) is dropped.** Claude Code sends `POST /v1/messages?beta=true`, and the compatibility guide requires preserving `beta=true`. While noted for the separate `/claude-code` handler in [claude-code-subscriptions.md](claude-code-subscriptions.md#request-handling), Fors’s ordinary [`AnthropicAdapter`](../src/Fors.Infrastructure/Providers/Anthropic/AnthropicAdapter.cs) calls [`ProviderTransport.BuildUri`](../src/Fors.Infrastructure/Providers/ProviderTransport.cs), which preserves query strings on `Provider.BaseUrl` only and discards `http.Request.QueryString`.
2. **Upstream retry and rate-limit response headers are stripped.** Claude Code reads `x-should-retry` (`true`/`false`), `retry-after` (integer seconds) and `anthropic-ratelimit-unified-*` to decide whether to retry, back off or surface a hard limit. Today, [`GatewayRequestHandler`](../src/Fors.Gateway/Requests/GatewayRequestHandler.cs) forwards no upstream headers on error responses or in `StreamAsync`, and [`ProviderAdapterBase.ReadJsonResultAsync`](../src/Fors.Infrastructure/Providers/ProviderAdapterBase.cs) leaves `ResponseHeaders` null.
3. **`ProviderFeaturePolicy` breaks Claude Code’s automatic tool-search recovery.** `VirtualKey.AllowProviderTools` defaults to `false`. On `/v1/messages`, [`ProviderFeaturePolicy.IsAnthropicClientTool`](../src/Fors.Domain/Providers/ProviderFeaturePolicy.cs) allows only `custom`, `bash_*`, `text_editor_*`, `computer_*` and `memory_*`. If Claude Code sends `tool_search_*` (when `ENABLE_TOOL_SEARCH=true` or through an upstream policy) or `web_fetch_*`/`web_search_*`, Fors refuses the request with `GatewayError.ProviderFeatureNotAllowed` (Fors’s own wording) rather than Anthropic’s error wording. Because Claude Code’s automatic fallback matches Anthropic’s rejection text to drop `tool_search` and retry, Fors’s refusal prevents recovery. Note that this also applies to step 2 of the proposed handler in [claude-code-subscriptions.md](claude-code-subscriptions.md#a-separate-handler-not-a-mode-of-the-pipeline), which runs `ProviderFeaturePolicy` while assuming tool-search recovery works ([What Anthropic documents](claude-code-subscriptions.md#what-anthropic-documents)).
4. **Upstream `429` and `5xx` bodies never pass through `ProviderErrors`.** Keeping `error.details` in [`ProviderErrors.ClientBody`](../src/Fors.Gateway/Requests/ProviderErrors.cs) only affects `FailureKind.ClientError` (`400`, `422`, …). [`ProviderFailure.KindForStatus`](../src/Fors.Infrastructure/Providers/ProviderResult.cs) classifies `429` and `>= 500` as `FailureKind.Transient`, so when retries/fallbacks are exhausted, [`GatewayRequestHandler`](../src/Fors.Gateway/Requests/GatewayRequestHandler.cs) calls `RejectAllFailedAsync` and replaces the upstream status and `error.details` with `502`/`503 all_providers_failed`.

**Suggested update:** Expand the numbered list in [In front of Fors instead](claude-apps-gateway.md#in-front-of-fors-instead) (and the note in [claude-code-subscriptions.md](claude-code-subscriptions.md#a-gap-in-the-ordinary-route)) to include `?beta=true` query forwarding, `x-should-retry` / `retry-after` / `anthropic-ratelimit-*` response header forwarding, `AllowProviderTools` (or `ENABLE_TOOL_SEARCH=false`), and `429` error pass-through.

### 2. `gateway.yaml` sketch: `managed.policies` keys, `desktop` opt-in and Foundry settings

In [claude-apps-gateway.md](claude-apps-gateway.md#configuration-sketch) (and [Claude Code security baseline](claude-apps-gateway.md#claude-code-security-baseline)):

- **`cli:` vs `code:` and missing `desktop: {}` + catch-all policy.** Anthropic’s [`managed`](https://code.claude.com/docs/en/claude-apps-gateway-config#managed) examples deliver Claude Code client settings under `cli:` (verify against the pinned `claude` binary version whether `cli:` or `code:` is used), evaluate policies top-to-bottom (*first match wins*, typically ending with a catch-all `match: {}`), and fail closed with `404` (`desktop_bootstrap.denied`) on `GET /user/bootstrap` unless the matched policy explicitly includes a `desktop` block (even `desktop: {}`). Including `desktop: {}` in the YAML sketch would match the prose right below it.
- **Microsoft Foundry upstream auth and deployment mapping.** Under `upstreams` (`provider: foundry`), Anthropic’s config supports `auth: { use_azure_ad: true }` (Managed Identity / Entra ID, usually preferred over static API keys in Azure) as well as `auto_include_builtin_models: true` and explicit `models:` mapping (`id`, `label`, `upstream_model`), which matters when Azure AI Foundry deployments use custom deployment names (see [Providers and models](providers-and-models.md#discovering-models)).

### 3. Claude Desktop managed settings need more than `bootstrapUrl`

[claude-apps-gateway.md](claude-apps-gateway.md#configuration-sketch) and [claude-apps-gateway-user-flow.md](claude-apps-gateway-user-flow.md#1-one-time-setup-administrators) list only `bootstrapUrl` for Claude Desktop’s MDM configuration. Per Anthropic’s [Claude Desktop gateway configuration](https://code.claude.com/docs/en/claude-apps-gateway-config#connect-claude-desktop-to-a-claude-apps-gateway), locking Desktop into gateway mode so developers cannot switch back to consumer `1p` (`claude.ai`) sign-in also uses:

```json
{
  "deploymentMode": "3p",
  "inferenceProvider": "gateway",
  "bootstrapUrl": "https://claude-gateway.example.org/user/bootstrap",
  "disableDeploymentModeChooser": true
}
```

### 4. Direct egress to `api.anthropic.com`: name the two settings that turn it off

[claude-apps-gateway.md](claude-apps-gateway.md#claude-code-security-baseline), [claude-apps-gateway-user-flow.md](claude-apps-gateway-user-flow.md#outside-this-setup) and [claude-code-subscriptions.md](claude-code-subscriptions.md#what-anthropic-documents) note from [traffic outside the gateway path](https://code.claude.com/docs/en/llm-gateway-connect#turn-off-traffic-outside-the-gateway-path) that background traffic, fast-mode checks and the `WebFetch` domain safety check call `api.anthropic.com` directly, **but omit the documented settings that disable them**:

- `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1` (turns off background checks, release notes and telemetry outside the gateway path).
- `"skipWebFetchPreflight": true` (required separately because `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1` does **not** turn off the `WebFetch` preflight domain check to `api.anthropic.com`).

Naming both in [Claude Code security baseline](claude-apps-gateway.md#claude-code-security-baseline) makes the egress item directly actionable for municipal / OSL deployments.

### 5. Two open questions are already partially answered by Anthropic’s documentation

In [claude-apps-gateway.md](claude-apps-gateway.md#open-questions):

- **Spend-limit refusal shape** (*"How the apps gateway presents a refused request (spend limit, model) in Claude Desktop"*, and the sequence diagram in [claude-apps-gateway-user-flow.md](claude-apps-gateway-user-flow.md#3-every-request) which only notes `400`): [spend limits](https://code.claude.com/docs/en/claude-apps-gateway-spend-limits) and the [gateway compatibility guide](https://code.claude.com/docs/en/llm-gateway-protocol) specify that hitting a spend limit returns HTTP `429` with `error.details.error_code: "spend_limit_reached"`, and clients (`2.1.284+` / Desktop `4.23118.0+`) read `used_usd`, `limit_usd` and `period` natively. Verifying Desktop’s exact banner UX during the pilot still makes sense.
- **Usage export outside telemetry** (*"Whether the apps gateway can export usage per user other than through telemetry, for a later import into Fors"*): [spend limits](https://code.claude.com/docs/en/claude-apps-gateway-spend-limits) documents the gateway’s Admin API `GET` endpoints (authenticated via `admin.read_keys` / `admin.write_keys` or an `admin.admin_groups` session token) for reading current per-user/per-group spend windows, while OTLP remains the source for per-request historical import.

### 6. Minor wording consistency in the user flow

Step 4 of [claude-apps-gateway-user-flow.md](claude-apps-gateway-user-flow.md#1-one-time-setup-administrators) instructs administrators in the present tense to *"Deploy the apps gateway from the standalone example in `deploy/claude-apps-gateway/`"*, whereas `deploy/claude-apps-gateway/` does not exist yet (it is step 5 of the [Plan](claude-apps-gateway.md#plan)). Marking `deploy/claude-apps-gateway/` as *(planned)* in the user flow avoids readers looking for a directory that has not been added yet.
