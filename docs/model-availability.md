# Models a provider no longer offers

Providers retire models: OpenAI and Anthropic deprecate snapshots, GDM swaps its catalogue, a Foundry deployment is
deleted, an Ollama model is removed from the host. Fors notices this by comparing the provider's model list with the
models added for it, when an admin runs *Discover models* and once a night, and tells the admin console what it affects.
It never deletes anything, and it changes routing only when the provider's admin turned that on.

This page is the definition of the feature: code, tests and the other docs follow it. Change this page first when the
behaviour changes.

## Terms

- **Listing**: the provider's model list, as *Discover models* reads it (`/models`, Ollama's `/api/tags`, the Foundry
  project's deployments).
- **Unlisted model**: a model of the provider that the last conclusive listing did not contain. Its
  `UpstreamMissingSince` is set.
- **Working target**: a model that is enabled, not unlisted (or unlisted and acknowledged), of a provider that is
  enabled and not drained. This is what the gateway can send a request to and expect an answer from.

## What the gateway does with an unlisted model

Nothing changes on the request path: the flags are not read by the gateway. A request to a model the provider has
removed gets an upstream 404, which is a `ProviderConfig` failure: the gateway tries the route's next target and does not
count it against the provider's circuit. So a route with other working targets keeps answering, at the cost of one
wasted upstream call per request; a model called by name, or a route without another working target, fails. Disabling
the model removes the wasted call, because the gateway skips disabled models (`RouteSelector`).

## Which listings count

A listing is **conclusive** only when all of these hold:

1. The provider type can be listed. Azure OpenAI cannot (as for *Discover models*); its models are never flagged.
2. The call succeeded: a 2xx answer, parsed as a model list, within the 20 second timeout.
3. The list holds at least one model. An empty list is taken as a provider fault, not as every model being removed.
4. The list is complete: a Foundry project with more pages than discovery follows, or an Anthropic list that says it has
   more (`has_more`), is not conclusive.

Anything else is a **failed check**: no model changes state, and the provider's `ModelsCheckError` holds the reason (the
same message *Discover models* shows). A conclusive listing sets `ModelsCheckedAt` and clears `ModelsCheckError`.

## When a model counts as listed

A model is listed when one entry's `id`, `model` or `name` equals the model's upstream model, ignoring case and with
these allowances, so that the names admins type do not cause false alarms:

- An Ollama tag `:latest` is ignored on both sides (`llama3` matches `llama3:latest`).
- A dated snapshot matches its alias: the upstream model `claude-sonnet-4-5` is listed when the list holds
  `claude-sonnet-4-5-20250929`, and `gpt-4o` when it holds `gpt-4o-2024-08-06` (a suffix of `-YYYYMMDD` or
  `-YYYY-MM-DD`).
- For Foundry the entry is the deployment name; a deployment is unlisted when it is deleted, even if the model behind it
  still exists in the resource.
- GDM's `docling-advanced` has upstream model `docling`, so it follows `docling`.

## State changes

On a conclusive listing, for every model of the provider:

| Before | Listed now | After | Audit |
|---|---|---|---|
| listed | yes | `UpstreamLastSeenAt` = now | none |
| listed | no | `UpstreamMissingSince` = now | `availability`, `listed: false` |
| unlisted | no | unchanged (the first date stays) | none |
| unlisted | yes | `UpstreamMissingSince` and the acknowledgement cleared, `UpstreamLastSeenAt` = now | `availability`, `listed: true` |

One conclusive listing is enough to flag a model; failed checks never flag anything. A model that comes back is
unflagged by itself, but a model that was disabled stays disabled: the admin turns it on again.

The audit entries are written by the admin who ran *Discover models*, or by `system:model-check` for the nightly check,
with the entity type `Model`.

## What an unlisted model affects

For each unlisted model the admin API reports where it is used and how serious that is:

- **Routes** with the model as a target. A route *has no working target* when it is enabled and none of its targets is
  a working target.
- **Routing rules** that name the model in their targets or fallbacks, by any name that leads to it as the gateway
  resolves names: a name that a route has means the route, and a plain name several providers share means no model. A rule *has no
  working target* when it is enabled and none of its targets and fallbacks names a working target or a route that has
  one. Disabled routes and rules are listed but never make the model critical.
- **Keys**: how many keys that are not revoked name it in their allowed models.
- **Requests**: how many requests it served or failed in the last 7 days.

Severity:

| Severity | When | Shown |
|---|---|---|
| `Critical` | not acknowledged, and an enabled route or routing rule that uses it has no working target | Overview *Needs attention*, Catalog badge, Discover |
| `Warning` | not acknowledged, enabled, and used by an enabled route or rule, named by a key, or used in the last 7 days | Overview *Needs attention*, Catalog badge, Discover |
| `Notice` | everything else: disabled and unused, unused, or acknowledged | Catalog badge, Discover |

## What an admin can do

All of these are on the model in *Discover models* (section *No longer offered*) and from the Overview card.

- **Disable**: the gateway stops sending requests to it at once and uses the route's other targets.
- **Replace with another model**: pick a model of the same kind, already added to Fors (add it from the same dialog
  first if needed), that is a working target. In one transaction, every route target on the old model moves to the new one
  (a route that already has the new model just loses the old one), every routing rule target and fallback naming the old
  model names the new one (targets that become the same model are joined and their weights added; a rule that names a
  route with the old model's name is left alone), and the old model is disabled. Each changed route, rule and the model get their own audit
  entry. Keys' allowed models are not changed: keys are their owners'; the dialog says how many keys name the old model.
- **Acknowledge**: keeps the model as it is and drops the warning, for a provider that serves a model without listing it.
  It lasts until the model is listed again. It can be taken back.
- **Delete**: as before, refused while a route or routing rule uses the model.

## Disabling unlisted models automatically

Each provider has the setting **Disable models the provider no longer offers** (`disableUnlistedModels`), off by
default: whether a model may be switched off without a person deciding is the adopting organisation's policy.

When it is on, the **nightly check** (not *Discover models*, where the admin decides) disables an unlisted model when
all of these hold: it is enabled, not acknowledged, and every enabled route and routing rule that uses it still has a
working target without it. It never takes the last working target out of a route or rule. The change is audited as a
model `update` by `system:model-check`, and the gateways reload.

## The nightly check

`ModelAvailabilityCheck` in the admin API, on by default (`Admin:CheckModelAvailability`):

- Runs 5 minutes after the admin API starts and then every 24 hours; *Check now* in Settings starts a run at once.
- Several admin API instances may run; a database advisory lock lets one of them do a run.
- Lists every enabled provider that can be listed and has at least one model, one at a time, with the provider's stored
  credential, exactly as *Discover models* does but without prices or details. One provider failing does not stop the
  others.
- Settings → *Model availability* shows the last run of the instance that answered, and per provider the time
  of its last conclusive listing and the last failure.

## API

- `POST /api/providers/{id}/discover-models` → `{ models: DiscoveredModel[], unlisted: UnlistedModel[] }`. It records
  the listing as above.
- `GET /api/models/unlisted` → `UnlistedModel[]` for every provider, most severe first.
- `POST /api/models/{id}/acknowledge-unlisted` `{ acknowledged: boolean }` → `UnlistedModel` (409 when the model is
  listed).
- `POST /api/models/{id}/replace` `{ replacementId }` → `{ routes: string[], routingRules: string[] }`, the names changed.
- `POST /api/models/{id}/enabled` `{ enabled: boolean }` → `Model`.
- `GET /api/settings/model-availability`, `POST /api/settings/model-availability/run`.

`UnlistedModel = { id, name, publicName, providerId, providerName, upstreamModel, kind, isEnabled, unlistedSince,
acknowledged, severity, routes: Use[], routingRules: Use[], keys, requests7d }`, `Use = { id, name, isEnabled,
hasWorkingTarget }`. Details are in [admin-api.md](admin-api.md).
