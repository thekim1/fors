# Claude Code subscriptions through Fors: user flow

How the [proposed subscription route](claude-code-subscriptions.md) would look to an administrator and to a developer.
**Nothing here exists in Fors yet**: the route, the `x-fors-api-key` header and the “Claude subscription” provider are
proposals. Claude Code settings named here are from Anthropic’s documentation as of 2026-12-16.

## The parts

| Part | Owned by | Role |
|---|---|---|
| Claude Team or Enterprise organisation | The organisation’s Claude admin | Seats, plan limits and billing. Each developer has a seat and signs in with it. |
| Claude Code on the developer’s machine | The developer, configured by managed settings | Sends every request to Fors with the Claude login and the Fors key. |
| Fors subscription route (`/claude-code`) | Fors admin | Checks the Fors key and policy, forwards to Anthropic, records usage. |
| Anthropic API (`api.anthropic.com`) | Anthropic | Checks the Claude login, runs the model, counts against the seat’s plan. |

## 1. One-time setup (administrators)

1. **Agree the terms.** Confirm the deployment with Anthropic and the organisation’s data-handling approval before any
   real account is used.
2. **Fors catalogue.** Add the “Claude subscription” provider with zero-price deployments for the approved Claude models,
   and turn on the subscription route.
3. **Fors keys.** Create one key per developer, allowed only the “Claude subscription” provider, with request and token
   limits as needed. Its team and key policy must not redact, inject a system prompt or use routing rules; Fors refuses
   such a key for the route when it is configured.
4. **Managed Claude Code settings** (MDM or server-managed settings), the same for every developer:
   - `env`: `ANTHROPIC_BASE_URL=https://gateway.example.org/claude-code`
   - `allowedProviders: ["customEndpoint"]`, so Claude Code refuses any destination other than Fors
   - `forceLoginOrgUUID`: the organisation’s Claude ID, so only the organisation’s seats can sign in
   - `disableWorkflows: true` and other restrictions, since organisation policy is not fetched through a gateway
5. **Per-developer secret.** Put each developer’s Fors key on their machine as
   `ANTHROPIC_CUSTOM_HEADERS="x-fors-api-key: <key>"` through managed secret distribution, never in a repository’s
   `.claude/settings.json`.

## 2. First start (developer)

1. Start `claude`. If not signed in, run `/login` and sign in with the organisation’s Claude account. Claude Code exits
   if the account belongs to another organisation.
2. Run `/status` and check:
   - **Anthropic base URL** shows the Fors address.
   - **Login method** names the organisation’s claude.ai account.
   - There is **no** `Auth token` or `API key` line. If there is, `ANTHROPIC_AUTH_TOKEN`, `ANTHROPIC_API_KEY` or
     `apiKeyHelper` is set somewhere and replaces the login: remove it.
3. Work as usual. Nothing else changes for the developer.

## 3. Every request

```mermaid
sequenceDiagram
    autonumber
    participant CC as Claude Code
    participant F as Fors (subscription route)
    participant A as api.anthropic.com
    CC->>F: POST /claude-code/v1/messages?beta=true<br/>Authorization: Bearer (Claude login)<br/>x-fors-api-key, anthropic-version, anthropic-beta
    F->>F: Check the Fors key (status, owner, IP)<br/>model allowed, rate limits, attachments, provider tools
    alt Fors refuses
        F-->>CC: Error from Fors (x-fors-* header), nothing sent to Anthropic
    else Fors accepts
        F->>A: POST /v1/messages?beta=true<br/>Authorization and anthropic-* headers, body unchanged<br/>(x-fors-api-key removed)
        A-->>F: Status, anthropic-ratelimit-unified-* headers, SSE stream
        F-->>CC: Same status, headers and events, as they arrive
        F->>F: Record tokens, latency, outcome and key<br/>Fors spend 0, no budget reservation
    end
```

- The Claude login token is used for this request only. Fors does not store or log it, and never sends it anywhere but
  `api.anthropic.com`.
- Fors never retries, falls back to another provider or switches to an API key. If Anthropic refuses, the developer
  sees Anthropic’s answer.
- `count_tokens` takes the same path and is recorded without consumption.

## 4. What the developer sees

| Situation | Who answers | What happens |
|---|---|---|
| Normal use | Anthropic, relayed by Fors | Answers stream as usual; Claude Code shows plan usage from the rate-limit headers. |
| Plan limit reached | Anthropic (429) | Claude Code shows the plan limit and its reset time. Fors does not retry, and other users are unaffected. |
| Claude login expired or revoked | Anthropic (401) | Claude Code asks the developer to sign in again with `/login`. |
| Fors rate or token limit reached | Fors (429) | A Fors error naming the limit and when to retry. |
| Fors key revoked, expired or disabled | Fors | A Fors error naming the key problem. How Claude Code presents it is to be tested (a 401 could look like an expired Claude login). |
| Model not approved, provider tool or attachment refused | Fors | A Fors error naming the refused model, tool or file type. |
| Fors unavailable | — | Requests fail. Claude Code cannot fall back to Anthropic directly, because of `allowedProviders`. |

## 5. Day to day (administrators)

- **Usage in Fors:** reports show the traffic under the “Claude subscription” provider, per key and team, with tokens
  and zero Fors spend. An API-equivalent estimate, if added, is labelled as such.
- **Plan usage and billing:** in the Claude admin console, not in Fors. Zero Fors spend says nothing about the
  organisation’s Claude bill.
- **Removing access:** revoking the Fors key stops the route at once. Removing the Claude seat stops the login. When
  someone leaves, do both.

## What does not go through Fors

- The fast-mode availability check and the WebFetch domain check call `api.anthropic.com` directly.
- Remote Control is disabled while the base URL points at a host other than Anthropic.
- Claude Code on the web, Claude Tag and the Desktop app (which has its own gateway configuration) are not covered by
  this setup.
