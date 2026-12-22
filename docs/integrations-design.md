# Integrations: design history

For maintainers. How the integrations feature was decided, built and measured. What it does today is in
[integrations](integrations.md); the decisions are ADR 020, 021 and 022 in [adr.md](adr.md).

## Status

Design accepted 2026-11-11. **Phases 1 to 3 are implemented**: integrations, credential and assigned
keys, `/v1/fors/context`, the model facts on `/v1/models`, the model output limit (phase 1); acting as an assigned key,
run metadata, the cost of streamed answers and the Data API fields (phase 2); the Integration API with usage and
budget status (phase 3). After the RAG platform's review: the credential key's residencies bound every key it acts
as, the scope `organisation.read`, the contract as an OpenAPI document, and department member groups; in 0.10.2 the organisation name and the
Integration API's address in the context, and provisioning from a manifest (on deploy, or from a preset in the admin
console); in 0.11.0 the sign-in provider in the context, manifests without an owner, and moving an integration to
another team with its credential keys; in 0.12.0 the rename to Fors (`/v1/fors/context`, `x-fors-*` headers, the
facts under `fors`; the old names were accepted up to 0.15). Webhooks (phase 4) are not planned yet. Decided by the gateway owner: a chatbot
(assistant) is configured with a gateway key of its own, set up in the gateway; gateway keys are reused on the
Integration API; settings are entered once; streamed cost is wanted. It replaces the delegation design kept in the
RAG platform's repository (`plans/gateway-changes/design.md` §5, draft ADR 020). The gateway still never depends
on a particular platform: every part is a generic feature.

## Before 0.10.0

| Surface | Credential | A RAG platform uses it for |
|---|---|---|
| Gateway `/v1` | `fors-sk-` keys of one team, one per residency level and service | every model call; all of it is one line under that team |
| Data API `/v1/catalog/*` | a separate `fors-dk-` key, `catalog.read` | departments and teams, providers, models and prices |

The platform also keeps by hand what the gateway does not hand out: a model's output limit and tool support.

## Data model

| Migration | Change |
|---|---|
| `Integrations` (phase 1, built) | table `Integrations`; `VirtualKeys`: `IntegrationId uuid NULL` (foreign key, indexed), `IntegrationRole varchar(20) NOT NULL DEFAULT 'None'`, `IntegrationScopes text[] NOT NULL DEFAULT '{}'`; `ModelDeployments.MaxOutputTokens integer NULL` |
| `UsageRunMetadata` (phase 2, built) | `UsageRecords`: `ViaKeyId uuid NULL`, `RunId varchar(100) NULL`, `Step varchar(100) NULL` (nullable columns: no table rewrite; not kept in monthly totals) |

`app-roles.sql`: the gateway reads `Integrations`, the admin API changes it (phase 1); `fors_data` reads the key
columns `IntegrationId` and `IntegrationRole` (phase 2). `UsageRecords` is granted whole to every role already.
No new budget scope, no change to the retention function, no new Redis keys.

## Request path cost

| Addition | Per request |
|---|---|
| `x-fors-on-behalf-of` | one header lookup; one frozen-dictionary lookup when present |
| Rate limit and budget | unchanged: the same counters as any key's request, in the same single round trip |
| Usage record | three nullable columns more in the batched COPY, off the request path |
| Stream cost | opt-in: one write after the last event |
| Discovery | not on the request path; 304 on an unchanged catalogue |

Phase 1 adds only two field checks to authentication and a join on a cold key load: the benchmarks' regression
`check` (2026-11-11) shows the same Postgres statements (9 on a key and catalogue cache miss, 0 warm) and Redis
commands (8) per request as the baseline, and no more allocations. Phase 2 (the header lookups, the run metadata
and the via key on the usage record) shows the same in its `check` run on 2026-11-12: 50.5 KB per warm chat, 0
Postgres statements and 8 Redis commands, as before.

## What a platform changes (Källa as the example)

| Today | With this |
|---|---|
| Organisation and model sync read the Data API with a Data API key | read `/v1/fors/context` and `/v1/models` with a credential key; the Data API key and network path go away |
| Per-level keys of the pilot team in each service | one credential key per service, with the residencies that service may ever reach (an upper bound); the ceiling header stays on every call |
| All traffic charged to the pilot team | an assistant, and a knowledge base for its indexing, has a gateway key chosen from the department's assigned keys; every call sends `x-fors-on-behalf-of` and checks the echo |
| Output limit and tool support typed in per model | read from the gateway |
| Own cost estimate from mirrored prices | the gateway's cost: `x-fors-cost-usd`, the stream comment, or `usage.read` |
| Budget per assistant: not possible | the key's budget in the gateway; 402 names the scope and the platform shows the assistant as unavailable |

The platform's own keys for its callers (which app may use which chatbot) stay in the platform. A public user's
browser never holds a gateway key.

## Phases

Each is additive and safe for a rolling update ([zero-downtime-updates.md](zero-downtime-updates.md)).

| Phase | Content | Done when |
|---|---|---|
| 1 Consolidate and share (built) | `Integrations`, key roles and scopes, admin UI, `MaxOutputTokens`, `/v1/models` facts, `/v1/fors/context`, ETag | a platform runs with gateway keys only, fills its pickers from the gateway, and the Data API can be switched off |
| 2 Keys per chatbot (built) | `x-fors-on-behalf-of`, echo, event 1006, run metadata, stream cost | two departments' chatbots show as their own keys in the usage report, and a key budget stops one of them with 402 |
| 3 Read back (built) | Integration API (`usage.read`) | the platform shows the gateway's cost and budget status per chatbot |
| 4 Later | webhooks | – |

## Open points

- A platform-wide cap: acted requests count against the assigned key's limits only. Not needed by Källa for now
  (knowledge bases have their own keys and the worker limits itself). If one is needed (so indexing cannot starve
  chat), the credential key's concurrency limit can be counted too, in the same script.
- Whether `pricing` on `/v1/models` should list every eligible target instead of the first (a fallback can cost
  differently; the actual cost is on the answer either way). Built: the first.
- `x-fors-stream-cost` with the Anthropic and Responses stream shapes: verify with the SDKs first.
