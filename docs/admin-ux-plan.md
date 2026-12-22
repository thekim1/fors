# Plan: easier models, routing rules, keys and warnings in the admin UI

Status: **approved** 2026-12-21, with decision 3 changed. Checked against `origin/main` 2bbc1c3.
This page is what the implementation is checked against. If the work needs to differ from it, this page is changed and
approved first. It is removed when the last work package is merged.

## Goal

> An admin can add, change, replace and retire a model, and look after keys and rules, without breaking a client by
> surprise, and sees what needs action before users notice it.

The goal is met when all of these are true:

| # | Check | Today |
|---|---|---|
| G1 | Before a model or provider is disabled, renamed or deleted, the admin sees the routes, rules, keys and 7-day traffic it affects | Only for models the provider no longer lists |
| G2 | No action in the admin UI or API leaves a rule pointing at a name that does not exist | Three ways to do it (B1, B2, B3) |
| G3 | A model with a known retirement date is on the Overview at least 30 days before | Never shown |
| G4 | A key that expires within 14 days is on the Overview and can be renewed from there | Never shown |
| G5 | A discovered model with a price is added switched on, one without a price switched off, and it can be priced, put in a route and switched on without leaving the flow | Goes live when added, also without a price |
| G6 | A key is created with team, name and models on one screen (1440 x 1000), without scrolling | 17 fields, 2,572 px in a 1,000 px window |
| G7 | A common rule is built without typing an expression, and tested before it is saved | Typed code; only saved rules can be tested |

### Not in scope

- The gateway request path. No work package changes it, so no benchmark is needed; one that turns out to need it stops
  for a new decision.
- Email or webhook notifications, a new design or navigation, bulk editing of keys, changes to Källa.
- Automatic replacement or disabling on a retirement date. An admin always decides.

## Findings

**Run** = reproduced in the running app on a disposable, seeded database. **Code** = read in the code, not run.

### Bugs

| # | Bug | Evidence |
|---|---|---|
| B1 | Deleting or renaming a model is allowed while a rule uses it as `provider/model`. The rule stays on and its requests fail | Run: delete 204, then `503 no_eligible_provider`. Deleting a provider has the same check (Code) |
| B2 | Renaming a provider breaks rules that use `provider/model` and keys limited to that provider | Run: rule target missing; key went from 200 to `403 model_not_allowed` |
| B3 | Adding a model whose name exists at another provider breaks the plain name for clients and rules | Run: client went from 200 to `400 model_ambiguous`, the rule to 503. No warning |
| B4 | Same cause as B3: a key that allows the plain name can also use the new provider's model | Code: `ResolvedModel.IsAllowedFor` accepts the plain name |
| B5 | *Discover models* erases a model's output limit when an existing model is saved | Run: 4096 became empty. *Update* has the same omission (Code) |
| B6 | *Replace* rewrites a rule that points at a **route** with the model's name, so the rule loses the route's fallbacks | Run |
| B7 | *Replace* leaves the same target twice when the rule already had the new model | Run: also repeated as a fallback |
| B8 | Models tab says "No models yet" and "Models (0)" while models load | Run, with a delayed response. Also a flaky-test risk: `ready()` accepts that state |
| B9 | Wording: "tecken" in English errors; "Create it under Routing" names a page that does not exist; a rule template mentions `x-ume-route` | Run and Code. The template still works |

### Usability

| # | Finding | Evidence |
|---|---|---|
| U1 | Disabling the only target of a route gives no warning; its requests get 503 at once | Run |
| U2 | A rule that points at a disabled model shows no problem, but its requests get 503 | Run |
| U3 | Deleting a model that a key allows succeeds silently; the key keeps the dead name | Run |
| U4 | After *Replace*, a key limited to the old model stops working. The dialog gives a number of keys, not which | Run: 503. By design in `model-availability.md` |
| U5 | "The model is used in a route." does not say which | Run |
| U6 | The key list has no expiry column. A key that expires tomorrow looks like any other, also on the Overview | Run |
| U7 | Rotating copies the old expiry date, so rotating a key that expires tomorrow gives one that also expires tomorrow | Code: `KeyRotation.Rotate` |
| U8 | Rotation has "Revoke old key now" selected | Run |
| U9 | *Discover models* is only in the provider's drawer; added models are on at once, with or without a price | Run and Code |
| U10 | Conditions are typed as code; *Test a request* cannot test an unsaved rule | Run and Code |

### Retirement dates: what the providers publish

| Source | Field | Use |
|---|---|---|
| Anthropic `GET /v1/models` | `lifecycle`, `deprecated_at`, `retires_at` | Yes. Anthropic says `lifecycle` decides; a passed date alone does not mean retired |
| OpenAI `GET /v1/models` | `shutdown_date` (optional) | Yes |
| GDM model status | `lifecycle`, `retiresAt` | Yes. Fors already reads both and shows neither |
| Azure OpenAI and Foundry | A deprecation object exists on Azure's model list, which Fors does not read | No: the admin enters the date |
| models.dev | `status: deprecated`, no date | No: without a date it is only a hint |

None of the fields above names a replacement, so Fors does not suggest one.

GDM lists **`gpt-oss-120b` as retiring 2026-12-27**. OpenAI's page lists `gpt-4o`, `gpt-4o-mini`, `gpt-4.1` and
`gpt-4.1-mini` for 2027-01-14. Check whether production uses them; that cannot wait for this plan.

## Work packages

One pull request each, in this order. Each starts as a draft and contains its tests, docs and changelog entry.

### WP1. Fix the bugs (B1 to B9)

- One shared lookup of the names a model has, used by delete, rename, provider delete and *Replace*. It resolves names as
  the gateway does: a route wins, and a shared plain name belongs to no model.
- Provider rename: rules and keys follow to the new name in the same transaction, each change audited (decision 1).
- A name that becomes shared: the API refuses with a machine-readable code unless the admin confirms. On confirm, rules
  and keys that used the plain name get `provider/model`, so they mean the same as before.
- Discover sends the output limit. B7 removes duplicates and adds their weights together.

**Accepted when**
- [ ] Each of B1 to B8 has a test that fails on 2bbc1c3 and passes after the fix.
- [ ] A rule using a route with the same name as a model is unchanged by *Replace*, delete and rename of that model.
- [ ] A key that allowed a plain name cannot use the second provider's model after it is added. Exception, found while
      building it: when a route has the plain name, the key keeps it (it allows the route), and the gateway then also
      allows every model of that name. Closing that needs a change in the gateway, which this plan leaves out.

### WP2. Show what is affected before a change (G1, G2, U1 to U3, U5)

- `Impact` works for any model, not only unlisted ones, and gives key names within what the admin may see.
- The model drawer gets *Used by*. Disable, rename and delete open a confirmation with the affected items, saying which
  are left without a working target. With no impact, disable stays one click.
- Routes and rules show a disabled target as a problem.
- Added while building: draining a provider asks the same question, and a rule that stops *through* a route is listed.

**Accepted when**
- [ ] Disabling a route's only target says that the route stops working, before it happens.
- [ ] Every refusal names all routes and rules in the way, with links.
- [ ] The severity rules in `model-availability.md` give the same results as before.

### WP3. Replace any model (U4)

- *Replace…* on every model, with a preview of each route, rule and key.
- A choice, off by default: *Also let these N keys use the new model* (decision 2). Each key change is audited.

**Accepted when**
- [ ] The preview and the result list the same items.
- [ ] With the choice off, no key changes. With it on, a key limited to the old model can call the new one.

### WP4. Retirement dates (G3)

- Additive migration: nullable retirement date and its source on the model. Read from Anthropic, OpenAI and GDM by
  Discover and the nightly check; an admin can set or override it, and the check never overwrites an admin's date.
- Shown in the models list and drawer, with a *Retiring* filter.
- Decided while building: two columns, the provider's date and the admin's, instead of one date and its source. The check
  cannot overwrite the admin's date, and removing it brings the provider's back. *Discover models* shows the date too.

**Accepted when**
- [ ] A date that the provider moves or removes is updated or cleared; an admin's date stays.
- [ ] A passed date changes text only; nothing is disabled.
- [ ] An older admin API or gateway runs against the migrated database (rolling update).

### WP5. Keys: expiry and rotation (U6 to U8, G4)

- *Expires* column, sorting, and filters for expiring within 14 days, expired and unused for 90 days, kept in the address.
- Expired keys are found with the *Status* filter that was already there; the new filters are *Expires* and *Used*.
- Rotation defaults to 24 hours of overlap, adds 7 days, and asks for the new key's expiry when the old key has one. The
  API default stays `RevokeImmediately`, so scripts behave as before.

**Accepted when**
- [ ] A key that expires tomorrow can be rotated into one with a later date in the same dialog.
- [ ] Both overlap lengths end when the dialog says; the old key is refused afterwards.

### WP6. One "Needs attention" list (G3, G4)

- One admin API answer with severity, text and a link to the fix: circuits, models that are unlisted or retiring, budget
  alerts, keys that expire, broken or ownerless rules, enabled models without a price.
- The admin UI writes the text and the link for each kind of item, since it knows its own pages and formats dates. Routes
  without a working target are included. Models are one item per provider where they are fixed together (unlisted, no
  price), so 30 unpriced models are one card.
- The Overview shows the most severe and *Show all (N)*. Department admins see only their own keys and budgets.

**Accepted when**
- [ ] Every item links to the place where it is fixed, and disappears when it is fixed.
- [ ] Nothing hides without a count: the total always matches the list.
- [ ] A department admin sees no other department's items (API test).

### WP7. Add a model in one flow (G5, U9)

- *Discover models* on the Models tab, with a choice of provider.
- A model with a price is added switched on, one without a price switched off (decision 3); the list says which before
  adding, and the admin can change it. Afterwards: price, route, switch on; each step can be skipped.
- The shared-name warning from WP1 is shown before adding.

**Accepted when**
- [ ] A model added with a price can be called at once; one added without a price cannot until it is switched on.
- [ ] A model without a price shows that its cost is not counted, before it is switched on.

### WP8. Shorter key form (G6)

- Team, name, expiry and models (with search) first; everything else in *Advanced*, closed, with a summary of what
  differs from the defaults. *Duplicate* copies the settings, never the secret.
- No presets in this version: what "sensitive data" means is each organisation's policy.

**Accepted when**
- [ ] G6 holds. An error in a closed section opens it and moves focus to the field.
- [ ] Creating with only the first fields gives the same key settings as today.

### WP9. Build and test rules without code (G7, U10)

- Rows of *field, comparison, value* joined by AND, which write the same expression text as today. A condition the rows
  cannot show opens in the code view, unchanged.
- *Test* in the form evaluates the unsaved rule together with the saved ones. Nothing is stored.

**Accepted when**
- [ ] Opening and saving an existing rule without edits never changes its condition, for every example and template.
- [ ] A draft test gives the same answer as saving the rule and testing it.

## Tests that do not become flaky

1. **Lowest level that proves it.** Rules and names: API tests. Forms: Vitest. Browser: at most one journey per package.
2. **Own data only.** Unique names, and assertions on the test's own rows. Never a total count, "first row" or an empty
   list, because the admin API tests share one database.
3. **No waiting on time.** No sleeps. Browser tests wait for a response or a visible result; gateway changes are polled as
   in the existing specs. Expiry, overlap and retirement use a fixed clock, with dates well away from midnight.
4. **No outside calls.** Provider answers come from the existing fakes (`ProviderLists`, FakeLlm).
5. **`ready()` waits for real data** once B8 is fixed, so no browser test starts on an empty page.
6. **Proof.** Each new or changed test class runs 20 times in a row, and each browser spec 10 times, before *ready*. One
   failure means the cause is found and fixed; no retries and no `Flaky` label for new tests.
7. Secrets: no trace, screenshot or video in the specs, as today.

CI does not run the browser tests, so each package also runs the full browser suite locally and reports it in the pull
request. Existing `journeys.spec.ts` expects "Revoke old key now" to be selected; WP5 changes that on purpose.

Baseline: 410 of 410 admin UI unit tests pass on 2bbc1c3. Backend and browser suites have **not** been run yet; that is
the first step of WP1. Known flaky test: #124 (AudioTests), not touched here.

## Done, for every work package

- [ ] Its *Accepted when* list is ticked in the pull request, with the test that proves each line.
- [ ] `scripts/Test-BeforePush.ps1` passes with CI's SDK, 10.0.403 (not installed on this machine yet).
- [ ] Checked by hand in the running app: light, dark and Lumen, phone width, keyboard only.
- [ ] `CHANGELOG.md`, `docs/admin-ui.md`, `docs/admin-api.md` and, for WP2 to WP4, `docs/model-availability.md` first.
- [ ] Changes to shared components are offered to Källa (#130).
- [ ] The diff is compared with this page: nothing missing and nothing extra.

## Decisions (2026-12-21)

| # | Question | Decision |
|---|---|---|
| 1 | Renaming a provider: update rules and keys along with it, or refuse while they use the name? | **Update them.** Their meaning does not change. Clients that call `provider/model` must still change, and the dialog says so |
| 2 | May *Replace* also change keys? Today it deliberately does not | **Yes, as a choice that is off by default.** Otherwise limited keys stop working |
| 3 | Are discovered models added switched off by default? | **On when they have a price, off when they do not.** Unpriced models do not go live by accident |

## Sources

- [Anthropic: list models](https://platform.claude.com/docs/en/api/http/models/list.md)
- [OpenAI: list models](https://developers.openai.com/api/reference/resources/models/methods/list.md) and
  [deprecations](https://developers.openai.com/api/docs/deprecations.md)
- [Azure OpenAI: list models](https://learn.microsoft.com/rest/api/azureopenai/models/list)
- [GDM model status](https://ai.gdm.se/api/model-status), [models.dev](https://models.dev/api.json)
- [Primer: confirmation dialogs](https://primer.style/product/components/confirmation-dialog/guidelines) (search summary
  only: state the consequences and the context)
