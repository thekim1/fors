# Local development

Windows: the .NET SDK in [`.github/actions/toolchain/action.yml`](../.github/actions/toolchain/action.yml), Aspire 13.6, Docker 28+, Node 24.15+ recommended.
Use PowerShell 5.1 and run commands separately (or chain with `;` and exit-code checks).

```powershell
Set-Location src\admin-ui
npm ci
Set-Location ..\..
.\scripts\Start-Dev.ps1          # with demo data (default)
.\scripts\Start-Dev.ps1 -Empty   # empty database, only the Keycloak login users
```

The script wraps `aspire start` + `aspire wait admin-ui`; you can still run those directly
(demo data is then on unless `Seed__Enabled=false` is set in the environment).

## Demo data or an empty environment

Seeding (`Seed:Enabled`) runs in the migration service and **only when the database has no
departments**. Demo data is fictional förvaltningar, teams, providers, models, prices, routes and
a dev key and three example routing rules (see [Routing rules](routing-rules.md)). In the empty variant you sign in with a Keycloak test user (`gateway-admin`) and create
everything yourself. To switch an existing local environment, stop the stack, delete the
AppHost's Postgres Docker volume (`docker volume ls`, then `docker volume rm <name>`; or the
volume named in `DevelopmentVolumes:Postgres`) and start again.

## Fake LLM toggle

The fake provider (`fake-llm`) starts with the AppHost by default. Set `"FakeLlm:Enabled": false`
in the AppHost user secrets (or `FakeLlm__Enabled=false` in the environment) to skip it. The admin UI
badge shows **Development** or **Production** from the admin API's environment.

**Embeddings.** Without a size the fake returns the same 8 values per text as before (from SHA-256, so existing tests
are unaffected). To develop against real-sized vectors, send the OpenAI `dimensions` parameter (1–4 096; outside → 400
like OpenAI) or give the model a name ending in `-<n>`, for example `fake-embed-1024`, so a client that never sends
`dimensions` (a local `bge-m3` profile) still gets 1 024 values. Those vectors are L2-normalised and similar texts get
similar vectors (feature hashing of words and character trigrams), the same on every machine, so retrieval code can be
tested without a model. `encoding_format: "base64"` returns little-endian float32 bytes, as several OpenAI SDKs ask
for by default. The gateway passes `dimensions` and `encoding_format` on unchanged.

By default the fake LLM answers instantly. To make chat, responses and messages answers behave like a real provider,
set `FakeLlm:Latency` in the AppHost user secrets (or `FakeLlm__Latency__*` on the fake LLM itself). All values
default to 0 (off):

| Setting | Effect | Example |
|---|---|---|
| `FirstTokenMs` | Wait before the first token (non-streamed answers wait for the whole answer) | `400` |
| `PrefillMsPer1kInputTokens` | Extra wait before the first token per 1 000 input tokens (long prompts take longer to read) | `60` |
| `TokenIntervalMs` | Wait between streamed words | `25` (about 40 words/s) |
| `JitterPercent` | Random ± variation on every wait | `30` |
| `AnswerWords` | Pad answers to this many words | `200` |
| `StallProbability`, `StallMs` | Chance per word of an extra pause, and its length (a content filter releasing a batch) | `0.01`, `1500` |

With `stream_options.include_usage`, the fake LLM's chat chunks carry `"usage":null` as OpenAI's do.

## Running from Visual Studio

1. Install Visual Studio 2022 17.14+ (or newer) with the .NET 10 SDK, Docker Desktop (running), Node 24+, and run `dotnet dev-certs https --trust` once.
2. Open `Fors.slnx`, set `Fors.AppHost` as startup project, profile **https**.
3. Right-click the AppHost project > **Manage User Secrets** and paste the dev secrets JSON
   (`Parameters:*` for pepper, dev-key, OIDC secret, dev user password, Redis and **Postgres**
   passwords, plus `DevelopmentVolumes:Postgres`). Keep them stable: the Postgres volume stores the
   password it was created with, and the key pepper hashes all virtual keys, so changing either
   later breaks the existing data. With these set, data survives restarts and `git pull`
   (migrations run automatically). Aspire generates the passwords itself if you skip this step.
4. `"Seed:Enabled": false` = empty environment; `true` or omitted = demo data. It only takes effect on
   an empty database (delete the Postgres Docker volume to switch).
5. Press F5. The Aspire dashboard opens; click the `admin-ui` endpoint. Keycloak test users are
   created from `dev/keycloak`; the shared dev password is the `dev-user-password` secret.

The original development secret-store ID is preserved. When migrating an existing
checkout, set `DevelopmentVolumes:Postgres` (and `DevelopmentVolumes:Ollama`, if used)
in AppHost user secrets to the previous Docker volume names before starting, so existing
development data is reused. These optional overrides apply only in local run mode.

## Environments (dev / test / production)

There is no separate "test" configuration; the mode decides the environment:

| Environment | How | Identity | Data |
|---|---|---|---|
| Development | `aspire start` / `Start-Dev.ps1` (run mode, `Development`) | Keycloak test realm (optional: set `Oidc:Authority` in AppHost user secrets to use an existing provider), FakeLlm, optional Ollama | Demo or empty, see above |
| Test (production-shaped) | `deploy/Test-Deployment.ps1` (`compose.prod.yaml`, isolated, throw-away) | Test-only secrets | Empty, never seeded |
| Production | `deploy/compose.prod.yaml` after `deploy/init-deployment.sh` (`ASPNETCORE_ENVIRONMENT=Production`) | External HTTPS OIDC | Never seeded (`Seed__Enabled=false`); no Keycloak or FakeLlm |

Production inputs (OIDC authority/client, certificates, secrets, provider endpoints) are
generated or prompted for by `deploy/init-deployment.sh` (see [Production setup](production-setup.md)) and
described in [the runbook](runbook.md). Other settings can be overridden
with `Section__Key` environment variables (for example `Ollama__Enabled=true`, development only).

## Trying setup mode

`"Setup:Try": true` in the AppHost user secrets starts the admin API without `Oidc__Authority` and `Oidc__ClientSecret`
and with a generated `Setup__Secret` (parameter `setup-secret`), so [setup mode](identity-and-roles.md#setup-mode) opens and
the admin API prints the setup code in its console log in the dashboard. A database whose setup is already done (any
earlier run with the AppHost's sign-in values marked it completed) stays closed: also set `"Setup:Reopen"` to a new value,
which the AppHost passes on. In the wizard, the bundled Keycloak's realm (`http://localhost:<keycloak port>/realms/fors`,
allowed over http in Development), the client `fors-admin` and the `oidc-client-secret` parameter are the values to test.
Remove both settings to go back.

The wizard's browser test is `tests/e2e/specs/setup.spec.ts`. The simplest way to run it is
`tests/e2e/run-on-trial-stack.sh --setup` ([Browser tests](#browser-tests)). With Aspire: on a stack in setup mode with a fresh database
(`Setup__Try=true`, `Seed__Enabled=false`, `DevelopmentVolumes__Postgres=<a throwaway volume>`, then `aspire start` and
`aspire wait admin-ui`), run `npx playwright test specs/setup.spec.ts` in `tests/e2e`. It reads the setup code with
`aspire logs adminapi` and the provider's address with `aspire describe` (both need `aspire` on the `PATH`), enters the
bundled Keycloak's values, tests as `viewer` and `gateway-admin`, saves and signs in, with the axe and target-size checks on
every step. Saving closes setup, so each run needs a fresh database; on any other stack the file is skipped. When the admin
UI is not on port 5173 (another program holds it), set `ADMIN_UI_URL` to its address and add that address's `/signin-oidc`
to the `fors-admin` client's redirect URIs in the bundled Keycloak.

## Admin UI code

`src/admin-ui` is Vue 3 + Pinia + Vue Router with Reka UI primitives and Tailwind CSS v4, built from the design prototype in
`Design prototype/` (tokens in `src/admin-ui/src/styles/tokens.css`, Tailwind config in
`tailwind.config.cjs`). The UI is English only, with light, dark and Lumen themes
(`data-theme`, remembered in `localStorage`). Reusable building blocks live in
`src/components/ui` (buttons, tables, drawers, dialogs, form fields, meters; [the UI kit](admin-ui.md#the-ui-kit) shared with
Källa), what only Fors's pages share in `src/components/shared`, the page shell in
`src/components/layout`, and pages in `src/views`. Icons are a subset of Material Symbols; after
adding an icon name run `python src/admin-ui/scripts/subset-icons.py` (it needs the Python package `fonttools[woff]`).

### Admin UI API types

`src/admin-ui/src/api/generated.ts` is written from the admin API's OpenAPI document. After changing a request or response record, run

```powershell
.\scripts\Update-ApiTypes.ps1
```

and commit the file. It needs Docker, like the backend tests; one of them (`ApiTypesTests`) fails when the file is out of date.

- A `<param>` comment on the C# record becomes the field's comment, in the file and in the API reference (`/scalar`).
- `types.ts` gives the types the names the UI uses. Write a type there only when it is narrower than the API declares, or when the
  document leaves it out: sign-in and setup, list filters and error bodies.
- `Sent<T, 'field'>` in `types.ts` keeps a field required that the API has a default for. Use it for updates: leaving `isActive` out of
  one would switch the item on.

## Build and test

The UI is `https://localhost:5173`. Local Keycloak test users/roles are provisioned by
the realm import; get development passwords through Aspire's secret store without
printing them, enabling transcripts or saving browser auth state. Ollama is opt-in:
set `Ollama__Enabled=true` before starting. FakeLlm is the default test provider.
Stop **this exact AppHost** before backend/AppHost edits or builds:

```powershell
aspire stop --apphost src\Fors.AppHost\Fors.AppHost.csproj --non-interactive
dotnet build Fors.slnx -v q -nologo
dotnet test --solution Fors.slnx
Set-Location src\admin-ui
npm run lint
npm run typecheck
npm test
```

`npm run lint` fails on warnings, exactly like CI (`npm run lint:fix` fixes most). To catch it before
pushing, enable the pre-commit hook once per clone: `git config core.hooksPath .githooks`.
Debug builds of the admin API (Visual Studio, F5) also run the lint and show problems as a build warning
(skipped when `node_modules` is missing or `CI=true`).

### Tests that do not flake

Each backend test project shares one fixture (Postgres, the gateway or admin API host, the mock provider) across all
its test classes, and xUnit runs the classes in parallel. A test that passes alone can therefore fail in CI, where two
CPUs make every race wider. The rules that keep them stable:

- **Make your own data.** Create the key, team or route the test needs, and find your requests by a unique marker
  (a `Guid` in the prompt), never by "the latest" or "the only" row. Do not assert on global state another class may
  change (settings, global routing rules); if a test must change it, restore it in `finally`.
- **Wait for asynchronous effects, do not sleep.** The mock provider logs a request only after answering it: read it
  with `fixture.UpstreamRequestsAsync` / `UpstreamBodyAsync`, never `Upstream.LogEntries`. Usage records:
  `fixture.UsageAsync` (flushes the writer). Changes that reach the gateway over Redis (revocation, rotation, budgets):
  retry the request until it has the expected status, as `WaitForStatusAsync` does.
- **Stay inside one time window.** Rate limits count per calendar minute and budget periods start at midnight in
  Stockholm. Call `TestClock.InOneRateLimitMinuteAsync()` before a test that needs several requests in the same minute
  (the fixtures already keep every test away from midnight). Use a `FakeTimeProvider` where the code takes one.
- **Do not count on the clock going forward.** WSL's steps back by a second now and then. Vue ignores an event that looks
  older than its handler, so admin UI specs failed at random; `src/admin-ui/src/test/setup.ts` keeps `Date.now()` from
  going back in specs.

### CI and Actions minutes

CI runs each check once per change: on the pull request, and again on the release tag before anything is published. The
reason is time: a run takes six minutes or more, and all runs share the account's limit on simultaneous jobs. The minutes
cost nothing while the repository is public and uses GitHub's standard runners; in a private repository every job counts
against the plan, rounded up to a whole minute. Merging to `main` builds nothing (only the website is published), because the pull request was
already verified on its merge with `main`; a merge followed by a tag therefore runs *Verify* twice, not three times.

| Workflow | Runs on | Not on |
|---|---|---|
| *Verify* (about 6 min) | ready pull requests (their merge with `main`), release tags | draft pull requests; pushes to `main`; changes to Markdown, `docs/`, `site/`, `benchmarks/compare/` or the design prototype only |
| *Deploy end to end* (about 7 min) | ready pull requests that change `deploy/`, ServiceDefaults or the migrations; release tags; or by hand | drafts |
| *Browser tests* (about 7 min) | ready pull requests that change the admin UI, the admin API or `tests/e2e`; Mondays; release tags; or by hand | drafts |
| *Website* (1 min) | pull requests and pushes to `main` that change the site, `docs/`, the CHANGELOG, the design tokens or the logo (on `main` it builds and publishes in one job) | drafts |
| *Handbook* (1 min) | ready pull requests that change `handbook/`, `docs/` or `scripts/handbook/` | drafts |
| *Release* | `v*.*.*` tags: runs *Verify*, *Browser tests* and *Deploy end to end* on the tag, then builds and publishes | |
| *Flake hunt* | Mondays, or by hand (also scans the base image for new CVEs) | |

Within *Verify*, the SPDX SBOM is only generated for releases; the base image scan runs every time. A newer push to a
pull request cancels its run in progress.

Habits that keep it that way:

- **Run the checks before pushing:** `.\scripts\Test-BeforePush.ps1` runs what *Verify* and *Website* run: a Release build
  with warnings and unnecessary usings as errors, the tests, the vulnerability audits, the admin UI checks and the website's build
  (`-Quick` skips the backend tests, `-NoUi` the UI and the website). It warns when your .NET SDK is not the one CI uses
  (`dotnet-version` in `.github/actions/toolchain/action.yml`, the one place with the versions): another SDK reports other unnecessary usings, and a build that passes locally
  then fails in CI.
- **Open pull requests as drafts** (agents too, see [AGENTS.md](../AGENTS.md)) and push as often as you like; mark the pull request *Ready for review* when it is
  done, which runs CI once. Push follow-up fixes together rather than one commit at a time: a newer push cancels the
  run in progress and starts over.
- **Merge with squash**, and tag right after merging if it is a release: the tag is the only build of `main`. A push
  straight to `main` is not verified until the next tag, so go through a pull request.
- **`[skip ci]`** in a commit message skips every workflow for that push.

A branch without a pull request, and `main` itself, is not verified automatically: open a draft pull request and mark it
ready, or run *Verify* from the Actions tab on the branch.

To hunt for flakes, run the workflow *Flake hunt* (Actions tab): it runs the backend tests on a CI runner several times
and lists every test that failed. It also fails when the tests could not run. It runs once a week too.

**Known flakes stay out of the pull request pipeline.** A test that has failed intermittently because of timing or a race
is marked `[Trait(TestCategory.Name, TestCategory.Flaky)]` (`tests/Fors.TestKit/TestCategory.cs`) with a comment
saying why. *Verify* runs `dotnet test ... --filter-not-trait "Category=Flaky"`; locally `dotnet test` runs every
test, and *Flake hunt* runs the marked ones too, so they are still watched. Run only the pipeline's set with
`dotnet test --solution Fors.slnx --filter-not-trait "Category=Flaky"`, or only the flaky ones with
`--filter-trait "Category=Flaky"`. The trait is a to-do, not a home: fix the test and remove it. Marked now:

| Test | Why |
|---|---|
| `RealtimeTests.A_session_is_closed_when_its_budget_runs_out` | Timing of the periodic budget check (2 of 5 flake-hunt runs, 2026-10-19) |
| `AudioTests.Pii_policy_redacts_the_prompt_field` | Reads the shared mock provider's log (failed in CI 2026-10-13 and 2026-10-16) |
| `HotPathTests.Expired_key_is_served_while_it_refreshes_and_revocation_drops_it` | Races the background key refresh (CI, 2026-10-15) |
| `GatewayTests.Requests_in_flight_are_limited_per_key` | Needs a slow request still in flight 300 ms later on a busy runner |

**Who may call an endpoint is listed** in `EndpointAccess.txt` in the admin API's and the Data API's test projects. A test
fails when an endpoint is added or its access rule changes. When that is intended, run `EndpointAccessTests` with the
environment variable `UPDATE_ENDPOINT_ACCESS=1` and commit the file; `ANYONE` in it means no sign-in at all.

**Actions are pinned to commits**, with the version in a comment. Dependabot proposes newer ones in one pull request a
month (`.github/dependabot.yml`); a new action is pinned the same way.

## Browser tests

Browser tests (`tests\e2e`, Playwright) need a running stack. Use the separate test database so your
development data is never touched:

```powershell
.\scripts\Start-E2E.ps1          # own Docker volume (fors-e2e-postgres), reset on every start, demo data, fake LLM on
Set-Location tests\e2e
npm ci
npx playwright install chromium
npx tsc --noEmit
npx playwright test
Set-Location ..\..
.\scripts\Start-E2E.ps1 -Stop    # stops the stack and removes the test database
```

The test stack uses the same ports as the dev stack, so stop the dev stack first.

**As CI runs them**, with Docker only and much faster (about 4 minutes instead of 40, because the stack accepts more admin
requests a minute): build the images, then run the script, which starts a stack of its own on other ports and removes it
afterwards. It takes Playwright's arguments, such as `specs/keyForm.spec.ts`. The setup wizard needs a stack in setup mode:
`--setup`.

```bash
deploy/tests/build-images.sh gateway adminapi migrations fake-llm     # again after a change
tests/e2e/run-on-trial-stack.sh
tests/e2e/run-on-trial-stack.sh --setup
```

The tests cover sign-in, Help (beside a page, as pages and in a form), keys
(show-once secret, rotation, revocation), organisation, usage, audit, budgets, the demo scenario, routing
rules (create, validate, test, reorder, disable, delete, team and department deletion and reassignment, key rotation, `budget_used`/`tokens_used`, with real gateway
requests) and accessibility (axe at WCAG 2.2 AA on every page and tab in the three themes at 1 280 and 390 px, with no
Content-Security-Policy violation; drawers and dialogs, the ⋯ menus and their phone sheet, filter chips and the save bar
while open, and Help; reflow, keyboard, forced colours, target size). The pages are `pages` in `tests/e2e/helpers.ts`; the admin
UI's `router/a11yPages.spec.ts` fails when a routed page is missing from it. They do not save screenshots, videos, traces or storage state.
No manual screen reader testing is planned; open follow-ups are listed in [HANDOVER.md](../HANDOVER.md).

To regenerate the routing screenshots in `docs/images` after a UI change, run
`npx playwright test -c playwright.docs.config.ts screenshots` in `tests\e2e` against the test stack. The script builds the
two routing examples through the UI, so it changes the (disposable) test database only.

## Website

`site/` builds the public website (<https://thekim1.github.io/fors/>): the product page, Getting started, Benchmarks
and every documentation page listed in `site/content.mjs`, rendered from the Markdown files in `docs/`. The workflow
`.github/workflows/pages.yml` builds it on every pull request that touches the site or the docs, and publishes it to
GitHub Pages on `main`. To add a page, write the Markdown file in `docs/` and add it to `DOCS` in `site/content.mjs`.

The website follows `main`, so it is ahead of the latest release. Mark what a reader of the latest release does not have
with `*From 0.18.0*` (the next version), alone under a heading or in a sentence: the website shows it as *not released yet*
until the CHANGELOG has that version. The build fails when the release turns out to have another number.

```powershell
Set-Location site
npm ci
npm run serve        # builds into site/dist and serves http://localhost:4321/
```

The build fails on a link to a page, file or heading that does not exist, and when `docs/errors.md` lacks a code that the
gateway answers with. Links between Markdown files and to `docs/images`
and `docs/reports` become site links; links to other repository files go to GitHub.

The colours, the logo and the icons come from the admin UI (`tokens.css`, `forsMark.ts` and `public/`), so change them there.

The admin UI pictures on the website (`site/public/screenshots`, one per theme) come from the real UI. To regenerate them,
start the test stack and run `npx playwright test -c playwright.docs.config.ts website` in `tests\e2e`. Only demo data
appears; the secret in the key dialog is masked and the keys the script creates are revoked.
