# Improvement plans

From a review of the whole repository at `eecbba7`, 2026-12-24. The structure was found sound; the faults are mostly in what happens when
something fails. The pull request that finishes a plan replaces its section here with one line in *Order*, and this file goes when all are done.

Marks: **[T]** shown with a test, **[R]** found by reading the code, not run.
Sizes: S = one small pull request, M = one ordinary pull request, L = several.

Every plan follows the repository's rules: draft pull request, `scripts/Test-BeforePush.ps1` before each push, docs and
`CHANGELOG.md` in the same pull request, benchmarks before and after when the request path changes.

## Order

| # | Plan | Size | Depends on | State |
|---|---|---|---|---|
| 1 | Account for every request | M | | |
| 2 | Handle providers that break or stall mid-answer | M | | |
| 3 | Defined behaviour when Postgres or Redis is down | M | 1 | |
| 4 | Usage writer: no duplicates, no shared state, smaller parts | M (2 PRs) | | |
| 5 | OpenAI to Claude translation without silent loss | M | | |
| 6 | Safe simultaneous edits in the admin API and UI | L (2-3 PRs) | | |
| 7 | CI that covers releases and does not fail at random | S (2 PRs) | | |
| 8 | Admin UI: one form pattern, smaller views | M (2-3 PRs) | 6 for the form part | |
| 9 | Maintainability clean-up | M (small PRs) | | |

---

## 1. Account for every request (M)

**Goal.** Every request that passes authentication ends in exactly one usage record, holds no budget afterwards, and gets a
JSON error, whatever fails. `docs/architecture.md` promises this already.

**Now.** The guard in `GatewayRequestHandler.cs:196-206` only covers the provider call. Between authentication (line 62) and
there, an exception escapes:
- [T] Redis fails after admission, key with a rate limit: 4020 micro-USD stay reserved, no usage record, empty 500.
- [T] The client disconnects while the content guard's model works, which is an ordinary event: same leftover, no record.
- [T] Redis fails, key without a rate limit: nothing is left reserved, but no record and an empty 500.
- [R] `RealtimeRequestHandler.cs:79-113` has the same gap.
- [R] An exception during or before authentication gives an empty 500: `Program.cs` has no exception handler.

The leftover reservation counts against the budget until the budget period's counter expires.

**Steps**
1. Move the pipeline after authentication into one method, and wrap that in the existing catch
   (`RequestRefusals.AccountUnexpectedAsync`). Let it take a missing snapshot. Do the same in `RealtimeRequestHandler`.
2. Add a small middleware for `/v1`, after `RequestIdMiddleware` and before `ClientAddressMiddleware`, that turns any other exception
   into the documented JSON error with the request id, if nothing was sent.
3. Remove the inner catches this makes unnecessary, so there is one place.

**Tests.** The three failures above; the same for live sessions; the in-flight slot is released too; an exception in each stage
(catalogue, guard, routing, circuits, reservation) gives one record and a zero balance.

**Done when**
- One test per pipeline stage shows one record and nothing reserved.
- No `/v1` answer has an empty 500 body.
- `check` shows no more Redis commands than the baseline, and allocations within 1 % of it.

## 2. Handle providers that break or stall mid-answer (M)

**Goal.** A provider that breaks is treated the same whether it breaks before, during or after the headers, and no provider can hold
a request forever or fill the memory.

**Now**
- [T] The connection breaks while a complete answer is read: 500 `internal_error`, no fallback to the route's second model, nothing
  counted for the circuit. `ProviderAdapterBase.ReadCompleteAsync` only catches timeouts. Streams do this correctly.
- [R] The same when an error body is read in `SendRawAsync`.
- [R] No idle limit once a stream has started, and no size limit on a complete answer.

**Steps**
1. In `ReadCompleteAsync`, map `IOException` and `HttpRequestException` to `ConnectionFailed`, as `OpenStreamAsync` does. In
   `SendRawAsync`, keep the status when the error body cannot be read.
2. `Gateway:StreamIdleTimeout`: end a stream without events for that long as `stream_interrupted`. Suggested default 10 minutes, since
   reasoning models can be quiet for long; 0 turns it off.
3. `Gateway:MaxResponseBodyBytes` for complete answers, suggested default 256 MB because of images. Beyond it: a provider failure.
4. Document both settings and what a fallback after a broken answer can cost (the first provider may bill it).

**Tests.** The broken answer above; a broken error body; a silent stream; an answer that is too large; the same through the Responses bridge
and the Claude adapter.

**Done when** a broken answer falls back, the failed attempt shows in the provider statistics, the circuit counts it, and `*Provider*` benchmarks are
unchanged within noise.

## 3. Defined behaviour when Postgres or Redis is down (M)

**Goal.** What works during an outage is decided, documented and tested, for each store.

**Now**
- [T] Postgres down: a key in constant use stops working after twice `KeyCacheSeconds` (60 s by default). A failed refresh does not
  extend the entry (`KeyAuthenticator.cs:223`). The docs say a database outage does not hold up requests.
- [R] Redis down: requests fail with whatever exception comes first; neither documented nor tested.
- [R] `RedisInvalidationBus` does nothing on reconnect, so a revocation sent while the connection was down is only noticed when the
  cache entry ages, up to 60 s later.
- [R] While Postgres is down after a configuration change, requests queue one by one to reload the catalogue.

**Steps**
1. Keep serving a cached key while the database cannot be reached, up to `Gateway:KeyStaleMinutes`, but only while Redis is connected.
   Without Redis, keep today's limit. See decision 1.
2. On `ConnectionRestored`, invalidate keys and configuration once.
3. Redis down: answer 503 `service_unavailable` with `Retry-After` at once (fail closed: no request without its budget check), and add
   the code to `docs/errors.md`.
4. After a failed catalogue load, keep the previous snapshot and try again after a short pause instead of on every request.
5. A table in the runbook: store, what still works, for how long, what the operator does.

**Tests.** A cached key outlives the outage; revocation reaches a gateway that lost Redis for a moment; Redis stopped and started under load; Postgres
stopped for longer than the cache time.

**Done when** the runbook table exists and each cell has a test.

## 4. Usage writer: no duplicates, no shared state, smaller parts (M, 2 PRs)

**Goal.** A request is stored once, whatever fails, and the class can be read in one sitting.

**Now**
- [T] `UsageWriter.cs:242` tries a batch; when that fails and the journal refuses it, line 260 starts again with `retry: false`, so
  records that were saved but not confirmed are saved again. Rare: it needs a lost commit answer and a full or missing journal.
- [R] `_lastUsedWritten` (a plain `Dictionary`) and `_lastPruned` are used by the writer loop and the journal loop at once.
- [R] 596 lines with queue, batches, journal, last-used times and alerts. 40 of its lines are not reached by any test, nearly all in
  failure paths.

**Steps**
1. PR A: pass `retry: true` when the batch was tried before. Give the last-used times one owner (a lock, or a small class of its own).
2. PR B, no behaviour change: split into the queue and writer loop, `UsageBatchStore` (one batch to Postgres), `UsageJournalLoop` and
   `LastUsedTracker`.

Not recommended: a unique index on `RequestId`. It is the largest table, and the deduplication on retry is enough.

**Tests.** A lost commit answer with a full journal; both loops writing at once; a cancelled shutdown with records in the queue.

**Done when** that record is stored once, no mutable state is shared without a lock, and the writer's throughput in `audit` is unchanged.

## 5. OpenAI to Claude translation without silent loss (M)

**Goal.** Each field and content part is translated or refused with 400 and its name. Nothing disappears, and malformed input is
never a 500.

**Now**
- [T] `response_format`, `reasoning_effort`, `parallel_tool_calls` and `n` are dropped without a word: a client that asks for JSON by
  schema gets free text and 200.
- [T] A picture in a tool result and messages with the role `function` disappear.
- [T] `{"role": 1}`, a numeric part type or a numeric image address give 500 instead of 400 (`GetValue<string>()`).
- [T] Tool arguments that are not an object are sent on as they are.
- No golden-file tests; `HANDOVER.md` lists this as open.

**Steps**
1. Write the table first: each Chat Completions field is mapped, refused or harmless to ignore (`user`, `seed`). See decision 2.
2. Map what the Messages API has: structured outputs for `response_format`, `disable_parallel_tool_use` in `tool_choice` for
   `parallel_tool_calls`, the effort setting for `reasoning_effort`, pictures in `tool_result`. Check exact names, schema limits and
   model support in Anthropic's documentation when implementing.
3. Refuse the rest with 400 `unsupported_parameter` or `unsupported_content`, naming the field.
4. Read text through one helper that reports the wrong type as 400.
5. Golden files for requests, answers and streams, in both directions.
6. The table goes into `docs/calling-the-gateway.md`.

**Done when** each row of the table has a test, malformed input gives no 500, and the golden files cover text, pictures, documents,
tools, structured output, errors and streams.

**Risk.** Requests that worked while ignoring a field can now be refused. Say so in the changelog and the upgrade guide.

## 6. Safe simultaneous edits in the admin API and UI (L, 2-3 PRs)

**Goal.** Nobody's change disappears without them knowing, and two administrators cannot create the same thing twice.

**Now**
- [T] Two administrators have the same provider open. One sets the timeout to 300; the other changes the display name and saves. Both
  get 200 and the timeout is 100 again.
- [T] Two simultaneous requests to create a routing rule with the same name: both were created in 19 of 20 attempts.
- [R] Model and alias names are compared without regard to case in code but with it in the database, so the same can happen there. The
  gateway copes (`DuplicateNames`), using the first.

**Steps**
1. PR A: a `Version` number on providers, models, routes, rules, keys, budgets and settings, raised by the admin API on each
   save, as EF's concurrency token. Do not use Postgres' `xmin`: the gateway updates `LastUsedAt` on keys, which would cause false conflicts.
2. Return `version` in the answers and accept it, optionally, in `PUT`. A mismatch is 409 `changed_meanwhile`. Without it, everything
   works as today, so scripts and integrations are not affected.
3. PR B: the forms send the version. On 409 they keep what was typed, say who changed it if the audit log knows, and offer to
   load the new values.
4. PR C: take one advisory lock in the transaction that creates or renames a provider, model, route or rule (the pattern in
   `SetupLock`). A unique index does not fit rules, whose owners are a list.

**Tests.** The lost update and the simultaneous creates above; an old client without `version`; the price job against an open form; a browser test for
the conflict.

**Done when** the lost update answers 409, 20 of 20 simultaneous creates give one 201 and one 409, and the migration is marked
**Rolling update: yes** after the rolling test.

## 7. CI that covers releases and does not fail at random (S, 2 PRs)

**Goal.** A release cannot go out without the deployment tests, and a failed run means a real fault.

**Now**
- [R] `release.yml` waits for `verify` and `browser-tests` but not `deploy-e2e`, which already can be called.
- [R] `deploy-e2e` does not run when `Fors.Gateway`, `Fors.AdminApi`, `Fors.Infrastructure` or migrations change, so rolling updates
  marked "yes" are not tested by the pull request that says so.
- [T] `RedisAdmissionTests` has a fixed seed but starts at the current time. Seed 1 misses an expected outcome at 12 of 600 start
  times within a minute (2 %). It failed once during this review.
- [R] The SDK version is written in five workflows; `Test-Deployment.ps1` pins an older one.
- [R] `compose.hardening.yaml` is said to be kept in sync with `compose.prod.yaml`, but lacks six of its sign-in settings
  (role, department, team and group claims, extra scope, viewer group). No workflow uses it.

**Steps**
1. PR A: start the seeded test at a fixed time.
2. PR B: `deploy-e2e` in the release's `needs`; run it on pull requests that change the migrations; a composite action holds the SDK and
   Node versions, and `Test-BeforePush.ps1` reads it from there.
3. Remove the older Aspire route from the docs and the repository, or test it. See decision 3.

**Done when** a release tag runs all three workflows, the seeded test passes for every start time, and the SDK version is in one place.

**Cost.** About 7 more Actions minutes per release and per pull request with a migration.

## 8. Admin UI: one form pattern, smaller views (M, 2-3 PRs)

**Goal.** Adding a field to a form is one change, not four.

**Now** [R]
- `ModelFormDrawer.vue` (465 lines) repeats about 17 fields as refs, in the snapshot for unsaved changes, in the reset and in the request.
  `components/keys/keyDraft.ts` already shows the better way. `ProviderFormDrawer.vue` (402 lines) was not read in full.
- `UsageView.vue` (474 lines) holds filters, lookup, export and two tabs.
- `stores/keys.ts` has its own loading code instead of `stores/loadable.ts`, without its protection against a late answer.
- ESLint runs without type information, so a forgotten `await` is not found.

**Steps**
1. `modelDraft.ts` and `providerDraft.ts` like `keyDraft.ts`: from the answer, to the request, equal. Include `version` from plan 6.
2. Split `UsageView` into the two tabs and a composable for the filters.
3. `stores/keys.ts` on `useLoadable`.
4. Turn on `no-floating-promises` and `no-misused-promises`, and fix what they find.

**Done when** each form field is named in one draft file and the template only, no view script is over 250 lines, the browser tests pass
unchanged, and lint runs with the two rules.

## 9. Maintainability clean-up (M, small independent PRs)

**Goal.** The largest mixed classes have one job each, and known slow paths are bounded. No behaviour change unless stated.

| Change | Why [R] |
|---|---|
| Split `RoutingRuleService` (619 lines) into changes, validation and dry run, and import | Mixes six jobs |
| Give `RuleBuildError` a field instead of `error.Message.Contains("owner")` (`RoutingRuleService.cs:428`) | Rewording a message changes the behaviour |
| One `IEntityTypeConfiguration` per entity instead of one method of about 340 lines | Every schema change touches it |
| One helper for the usage filters and one for local midnight | Written three times and twice |
| Data API security feed: move the cursor past rows that do not match | With rare matches, each poll reads all rows again. Behaviour change |
| Observe the other tasks when one fails in `RealtimeRelay.RunAsync` | The failure of the others is lost |
| Correct the outdated comments in `RequestAdmission.RateLimitFor` and `RouteResolver.cs` | Misleading |
| Minor package updates: OpenTelemetry, Testcontainers, WireMock, xUnit, MailKit | None urgent; none has a known vulnerability |

**Done when** no hand-written service class is over 400 lines without a reason, no code decides by the text of an error message, and the
feed's cost per poll does not grow with the number of rows that do not match.

---

## Decisions

Decided 2026-12-24, as recommended.

1. **How long may a cached key work while Postgres is down?** 60 minutes while Redis is connected. A revocation still
   arrives through Redis then, and expiry is checked on every request. Without Redis, today's 60 seconds.
2. **Parameters Claude does not support: refuse or ignore?** Map what can be mapped, refuse what changes the answer, ignore
   and document what does not.
3. **The older Aspire Compose route** (`deploy/generated` + `compose.hardening.yaml`): removed; `compose.prod.yaml` is the documented
   choice and the tested one.

## Not covered by the review

Browser and deployment tests and benchmarks were not run. Not read in full: `ProviderFormDrawer`, `ProvidersView`, the setup wizard, the browser
tests, the Kubernetes manifests, the routing expression engine, the Responses bridge, model replacement, budget administration, and most of the docs.
