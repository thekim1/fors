# Changelog

## Unreleased

- **Claude Code, the Agent SDK and Anthropic's SDK work better through `/v1/messages`.** No migration. **Rolling update: yes.**
  - `anthropic-beta`, `anthropic-version` and `?beta=true` are sent on to Anthropic and Azure AI Foundry; they were dropped, so a request that needed a beta failed. Only [betas that the gateway
    knows](docs/admin-api.md#anthropic-betas) are, and those of provider tools and storage only for keys that allow them. `x-fors-ignored` names the others.
  - The answer has the provider's `anthropic-ratelimit-*`, `retry-after` and `x-should-retry`, never the ids of the organisation or workspace. The gateway's own errors on Anthropic's endpoints have
    `x-should-retry`, so that a client does not repeat a request that cannot succeed.
  - `all_providers_failed` has `Retry-After`, on every endpoint, when the providers said how long to wait.
  - Errors of `/v1/messages/count_tokens` have Anthropic's shape, and refusals of both endpoints have `error.details.error_code`.
  - **Fix: streams in which Claude used tools that Anthropic runs were charged too little.** The input and cache tokens that the last events of such a stream report are now counted. Costs that are already
    recorded do not change.
  - Claude Code's session id keeps a conversation on one server, as `x-fors-session` does.
  - `x-fors-ignored` is also there when a provider refuses the request.
- **Tighter limits and safer defaults.** No migration. **Rolling update: yes.** Some defaults change: read the [upgrade guide](docs/upgrade-guide.md#next-release) first.
  - *Providers*: link-local addresses, and in production loopback ones, are refused as a provider's address, also when a name resolves to them. `FORS_PROVIDER_ALLOWED_HOSTS` names the
    allowed hosts, and `FORS_PROVIDER_ALLOW_PRIVATE=false` refuses private addresses. A refused call has the error code `provider_address_not_allowed`, and the admin API
    names the enabled providers that are refused in its log when it starts. Model discovery reads at most 16 MB of an answer, 1 MB of the details of a model and 64 MB in all. One event of a
    stream may be as large as a complete answer (`Gateway:MaxResponseBodyBytes`).
  - *Requests*: the memory for request bodies has a limit for all requests together (`Gateway:MaxBufferedBodyBytes`), and a key that is over its limits is refused before a large body is read.
    Embeddings to Amazon Bedrock and Google have at most 2048 texts. A WAV file with an impossible size no longer gives an error 500. Files uploaded as a form lose their Windows folders too.
  - *Keys*: a gateway that has lost Redis asks the database about a key every 5 seconds, so a revoked key stops working there too. A connection that dies silently is noticed after about
    20 seconds instead of a minute. Saving in the console waits at most a second for Redis. The secrets of keys are encrypted apart from the providers' credentials, and shown only when they
    are the key's own. An assigned key takes no
    client address list, since it had no effect: set it on the integration's credential key.
  - *Roles*: only gateway admins change which providers a key may use and rotate an integration's credential key. Viewers can no longer read budgets and alerts through the API. An integration's owner is
    named only to those who see its team.
  - *Client addresses*: only complete addresses are accepted: `010.0.0.1` is refused in lists and in `X-Forwarded-For`, and the latter no longer takes `10.1` either. The console warns about networks
    as trusted proxies. The rate limit of the setup pages counts each client behind a trusted proxy and not the proxy.
  - *Sign-in and Data API*: `FORS_ADMIN_SIGNIN_HOSTS` names the hosts a sign-in may start on, the setup wizard's test included. A sign-in that the provider does not answer leads back to the sign-in page instead of an error 500. The Data API serves its OpenAPI contract only with `FORS_DATA_PUBLISH_API_REFERENCE=true`; it is also in the repository, as `docs/openapi/data-api.json`.
  - *Content guard*: most of your own blocked patterns now take a short time whatever the text is. One with a lookaround, a backreference or a long bounded gap still has the limit of 250 ms.
  - *Installation*: every environment but `Development` needs the Data Protection certificate.
- **Fix: advanced document conversion is never charged at the standard price.** GDM bills `quality=advanced` as the model `docling-advanced`, so the gateway refuses it on plain `docling`. Two
  ways passed it by: the request policy of a key or team could ask for it, and an application could send `quality` twice. GDM then converted the pages as advanced, and the cost in Fors was too low.
  - What a policy asks for is now left out for plain `docling` and named in `x-fors-ignored`, so the conversion is a standard one. For advanced conversion, let the key use `docling-advanced`.
  - An application that sends both values is refused, as when it asks for advanced only.
  - A policy that forces `"quality": "standard"` is now obeyed also when the application asks for advanced. Such requests were refused.

  Costs that are already recorded do not change. No migration. **Rolling update: yes.**
- **Fix: a budget that is turned on again counts what was spent while it was off.** The gateways count spend in Redis, and nothing was added while the budget was off or deleted. A budget that was
  turned on again, or made anew for the same owner and period, went on from the old count and let more through than its limit. It is now counted again from the usage records.
  Budgets that were turned on again before the update are right from their next period, or once you turn them off and on. No migration. **Rolling update: yes.**
- **Fixes in the admin console.** No migration. **Rolling update: yes.**
  - *Integrations*: an integration can be deleted, and counts its keys right, when the grace period of a rotated key has ended. A new integration needs an active owner team.
  - *Usage*: days are Swedish days, as on the dashboard; the summary cut them at midnight UTC. Days come in order, other groups with the highest cost first, and the CSV export is sorted.
  - *Routing rules*: *Change owners* no longer turns on a rule that is off, and says what is wrong when the rule cannot be turned on. *Test a request* shows an error at the field that has it, and
    takes the department from the team you choose.
  - *Providers & models*: the provider form says when no endpoint is chosen and what a name may hold; before, *Save* did nothing. Models of a drained provider say so, and *Replace model* offers only
    models whose provider is in use.
  - *Settings*: *Email notifications* asks for a port number. *Model prices* and *Model availability* say when another instance of the admin API did the last check, instead of zeros.
  - *Budgets*: alert levels are whole percentages; decimals were refused without saying why. *Create key* on a new team opens the form with the team chosen.
  - *Health & operations* marks drained providers, and shows versions as the releases are numbered.
  - Texts that said something else than what happens are corrected, among them: an open circuit does not stop requests to a provider, it puts it last; and a gateway admin can show an
    integration's keys again.
- **Data API: `security.read` also has requests refused because of a tool or provider storage** (`tool_not_allowed`, `storage_not_allowed`). Such requests from before the update are read only by a client
  that has not passed them. No migration. **Rolling update: yes.**

- **Fix: embeddings through the Gemini API are charged.** Google's OpenAI-compatible endpoint does not say how many tokens embeddings cost, so Fors recorded no tokens and a cost of 0, and
  budgets did not count them. The gateway now calls Google's own endpoint, which gives the same vectors and the tokens. `gemini-embedding-001` reports none there either: its tokens are estimated from
  the texts.
  - The answer has `usage`, and an `index` on every vector. Google left it out of the first one.
  - A request may have more than 100 texts: the gateway divides them into several calls.
  - Embeddings from any other provider that reports no tokens are charged by the size of the request instead of nothing, as reranking is.

  Costs that are already recorded do not change. No migration. **Rolling update: yes.**

## 0.17.1 - 2026-12-25

Patch release: **a setting that a model does not have no longer stops the request.** It is translated or left out, whether the application sent it or a
request policy added it, and a policy's `temperature` no longer stops embeddings. Claude's answers are no longer cut short when the application sets no
limit. No migration and no configuration change. **Rolling update: yes** from 0.17.0; from an older release, as for 0.17.0
([upgrade guide](docs/upgrade-guide.md#0171-settings-that-a-model-does-not-have)).

- **A setting that a Claude model does not have no longer stops the request.** It is translated to what comes closest, or left out, and the answer's new header
  `x-fors-ignored` names what was left out. This goes for applications, and for the request policies of keys and teams, where one such parameter made every request to Claude fail. The
  gateway now knows what each version of Claude takes ([table](docs/calling-the-gateway.md#claude-models-through-chat-completions)):
  - `temperature`, `top_p` and `top_k` are left out for Claude 4.7 and later, which refuse them. Up to 4.6, a `temperature` above 1 becomes 1, and `top_p` is left out beside a `temperature`.
  - The newest models cannot be forced to use a tool: for `tool_choice` `required` or a named function, the gateway asks the model to use it.
  - `reasoning_effort` becomes the closest level that the model has.
  - `response_format: json_object` becomes an instruction to answer with JSON.
  - Penalties, `logprobs`, `logit_bias`, `verbosity` and parameters that only another server knows are left out.
  - Only what asks for another kind of answer still goes to the alias's next target or is refused by name: `n` above 1, sound, `web_search_options`, `functions` and other types of tools.

  The same rule holds for Google's models and for Amazon Bedrock's through Converse. `/v1/messages` still goes on as the application wrote it, but without the parameters of a request policy
  that Claude does not take. The header also names what the gateway already left out for OpenAI's reasoning models. No migration. **Rolling update: yes.**
- **Fix: the request policy of a key or team no longer stops embeddings, pictures or speech.** Its parameters were added to every request, while OpenAI, Amazon Bedrock and Google take no
  `temperature` for embeddings, the setting that the form suggests. A parameter now goes only to the kinds of request that have it: `temperature` to chat and not to embeddings,
  `dimensions` to embeddings and not to chat. A name that the gateway does not know still goes to every request ([details](docs/admin-api.md#organisation)).
  - On `/v1/responses`, a policy's `reasoning_effort`, `verbosity` and `response_format` are put where that API has them, such as `reasoning.effort`. OpenAI refused every such request of a key
    with a forced `reasoning_effort`. What OpenAI has only in Chat Completions, such as `seed`, `stop` and penalties, is left out, and so is a `temperature` for its reasoning models.
  - On `/v1/messages`, a policy's `reasoning_effort` sets Claude's effort.
  - Embeddings on Amazon Bedrock and Google, and pictures with the Gemini API, go on without what a policy adds and they do not know.
  - `x-fors-ignored` names what was left out because of the model. What the application itself sends to these endpoints goes on as before.

  No migration. **Rolling update: yes.**
- **Claude's answers are no longer cut short at 4,096 tokens** when a Chat Completions request sets no limit. The Messages API requires one, and Claude 5 counts its thinking towards it. The
  limit is now 16,000 tokens for Claude 3.7 and later. Long answers can cost more; a request policy can set another limit. No migration. **Rolling update: yes.**

## 0.17.0 - 2026-12-25

**Amazon Bedrock, Google Vertex AI and the Gemini API** are provider types. What needs attention can be **emailed**, to your administrators
and to each department. **Budgets hold under load:** warnings no longer get lost, and a request that fails no longer keeps part of a budget.
Administrators can add **their own personal data filters**. In the admin console, filters and search find what you type, a form says when
someone else has changed the same thing, and there is a new logo. What happens when Postgres or Redis is away is decided and documented.
Large prompts, streamed answers and start-up cost less.

**Read before you upgrade** ([upgrade guide](docs/upgrade-guide.md#0170-amazon-bedrock-vertex-ai-and-gemini-and-email-notifications)): some Chat Completions
requests to Claude models are now refused instead of having parameters ignored, and the Compose files generated by Aspire are gone. Additive
migrations; no required configuration change. **Rolling update: yes** from 0.12.2 on; from anything older, upgrade to 0.15.1 first.

- **Amazon Bedrock, Google Vertex AI and the Gemini API are provider types.** Choose an AWS region, or a Google project and location, enter a credential,
  and *Discover models* lists what is offered there, with prices ([Amazon Bedrock](docs/providers-and-models.md#amazon-bedrock),
  [Google](docs/providers-and-models.md#google-vertex-ai-or-the-gemini-api)).
  - **Amazon Bedrock:** chat, Claude through `/v1/messages`, the Responses API for the GPT models that have it, and embeddings, with a Bedrock API key or an AWS access key. The AWS
    European Sovereign Cloud works too.
  - **Vertex AI:** chat with Gemini, Claude and open models, Claude through `/v1/messages`, and embeddings, with a service account's key.
  - **Gemini API:** chat, embeddings and image generation, with an API key.
  - What a model has no counterpart for goes to the alias's next target or is refused by name, as for Claude
    ([table](docs/calling-the-gateway.md#google-and-amazon-bedrock-models-through-chat-completions)).
  - A data residency that the region, location or inference profile contradicts cannot be saved, such as *EU* for a `global.` profile.
  - Tested against the providers' documentation, AWS's published test data and the providers' refusals of made-up credentials, **not yet with a real account**: try a new provider with
    *Discover models* and a few requests before others use it.

  No migration. **Rolling update: yes**, but add the first such provider only when every instance runs this release ([upgrade guide](docs/upgrade-guide.md)).
- **A conversation that began with a Gemini model can go on with another one.** Gemini puts a signature in its tool calls, which OpenAI and others refuse; the gateway then
  sends the request again without it. Google's own tools and stored context (`tools` and `cached_content` in `extra_body.google`) now need the same permissions on the key as
  other providers' do. No migration. **Rolling update: yes.**
- **Fix: budget warnings no longer get lost.** What is reserved for running requests counted as spent. With several requests at once, a warning could therefore
  fail to come at all, or come too early and with too high an amount. The gateway now adds up what was really spent before it warns, once per threshold and
  period however many instances run. A warning usually comes within a few seconds, and requests are as fast as before. **After the update**, a budget that has passed a
  threshold in the current period without a warning gets it at its next request. No migration. **Rolling update: yes.**
- **Fix: a budget no longer starts over when Redis restarts while a request runs.** The counter was then made anew from that request alone, so the budget's whole
  limit could be spent once more in the same period. It is now always rebuilt from the usage records. No migration. **Rolling update: yes.**
- **Fix: a key for *Images only* could send other files to Google's models.** They take any file in an `image_url` part, so a PDF or a video passed as an image. A file in the request now
  counts as what its data says it is ([Attached files](docs/attached-files.md)), and its size, not a picture's fixed 1 600 tokens, is reserved from the budget. No migration. **Rolling update: yes.**
- **Reasoning that a provider counts only in `total_tokens` is charged as output**, as Google and some versions of Grok do. It was free in the gateway before.
- **Newer versions of OpenTelemetry (1.21) and of the test tools** (xUnit, Testcontainers, WireMock, .NET test SDK). None of the old ones had a known
  vulnerability. No migration. **Rolling update: yes.**
- **Inside: routing rules, the database mapping and report filters are easier to change.** Saving, checking, trying out and importing routing rules have a
  class each, every table's mapping is in a class of its own under `Persistence/Configurations`, and all reports share one filter. Nothing works
  differently. No migration. **Rolling update: yes.**
- **Admin UI: provider and model forms, and the Usage page, rebuilt inside.** They look and work as before, with two corrections: a price typed for a new
  model counts as an unsaved change, so closing the form asks first, and an empty address no longer also asks for the provider's credential. No migration.
  **Rolling update: yes.**
- **People who change the same thing at the same time no longer overwrite each other.** If someone else saved a change while you had a form open, nothing is
  saved: the form says who changed it and when, keeps what you typed and offers to load the new values. For every form in the admin UI, *Settings* included.
  In the admin API, what these forms edit has a `version`; a `PUT` with an older one is answered 409 `changed_meanwhile`
  ([Simultaneous changes](docs/admin-api.md#simultaneous-changes)). `version` is optional, so scripts keep working. The migration `EditVersions` adds a column to thirteen
  tables, and the admin role may update those in `GatewaySettings` and `EmailSettings`. **Rolling update: yes.**
- **Fix: names are given out once.** Two simultaneous requests could create a model and a route with the same name, or save a rule for a model that was being deleted. A configuration import
  now matches names whatever their case; before, `GPT-4o` in the document could fail on, or duplicate, an existing `gpt-4o`. No nightly job can undo an
  administrator's change that was saved while it ran.
- **Nothing in a Chat Completions request to a Claude model is dropped silently.** `response_format` with a JSON schema, `reasoning_effort`,
  `parallel_tool_calls`, a tool's `strict` and pictures in tool results are translated; they used to disappear. What Claude has no
  counterpart for and would change the answer (`n: 2`, `logprobs`, penalties, `json_object`, `functions`, unknown parameters …) goes to the alias's
  next target, or is refused with 400 `unsupported_parameter` or `unsupported_content` and the field's name
  ([table](docs/calling-the-gateway.md#claude-models-through-chat-completions)). A field of the wrong type is 400 `invalid_request` instead of 500.
  An answer that filled the context window or stopped following its schema has `finish_reason: "length"`, not `stop`.
  **Requests that worked because a parameter was ignored can now be refused**: see the [upgrade guide](docs/upgrade-guide.md). No migration.
  **Rolling update: yes.**
- **Usage is not stored twice when the database's answer is lost.** If a batch of usage records was saved but the connection broke before the database could
  say so, and the usage journal was full or unavailable, the gateway saved the batch again. It now looks for records that are already there on every
  retry. The log at a shutdown that runs out of time also counts the records being written, not only those in the queue. No migration.
  **Rolling update: yes.**
- **Internal: the usage writer is three classes** instead of one of 574 lines (the queue, the writes to Postgres, the journal). Nothing works differently.
- **The Compose files generated by Aspire are gone** (`deploy/generated` and `compose.hardening.yaml`). They lacked settings that `compose.prod.yaml` has, among
  them six for sign-in, and no workflow tested them. If you deployed with them, move to `compose.prod.yaml` with a planned stop
  ([upgrade guide](docs/upgrade-guide.md)). `Test-Deployment.ps1` now verifies `compose.prod.yaml`, and runs on Linux too.
- **A release waits for the deployment tests**, besides the checks and browser tests, and pull requests with a migration run them. The workflows'
  .NET SDK and Node versions are in one file, `.github/actions/toolchain/action.yml`.
- **Fix: a Redis connection that breaks in the middle of a command is handled as Redis being away.** Some requests at that moment got 500 `internal_error`
  instead of 503 `service_unavailable` with `Retry-After`. In rare cases the gateway could also stop writing journaled usage to the database: the
  records stayed in the journal until it was restarted or another gateway took them over. No migration. **Rolling update: yes.**
- **Data API: the security feed no longer reads the same usage records at every poll.** The cursor of `/v1/security/requests` now also moves past requests
  that do not belong in the feed, and a page reads at most 50 000 records. A page can be empty while `hasMore` is true: go by `hasMore`
  ([Incremental feeds](docs/data-access.md#incremental-feeds)). Old cursors work as before. No migration. **Rolling update: yes.**
- **Live audio: when the periodic budget check of a session fails, the session is stopped before it is billed.** Before, audio could still pass while the
  usage was counted, and a second failure was lost. An upload form with too long headers now gets 400 `invalid_request` instead of an answer about the
  file's size. **Rolling update: yes.**
- **What works when Postgres or Redis is down is now decided, and in the runbook** ([table](docs/runbook.md#when-postgres-or-redis-is-down)).
  - Postgres away: keys the gateway has in memory work for up to 60 minutes instead of one (`Gateway:KeyStaleMinutes`, 0 turns it off), as long as Redis is
    connected, since revocations arrive that way. A changed configuration that cannot be loaded no longer stops requests. `/health/ready` answers 200
    `Degraded` instead of 503 once a gateway has its configuration, so a load balancer keeps it in service.
  - Redis away: requests are refused at once, since no budget can be checked, instead of failing after a timeout.
  - What cannot be served gets the new error 503 `service_unavailable` with `Retry-After` instead of 500 `internal_error`, and counts as `Rejected`, not as a
    provider error ([Error codes](docs/errors.md)).
  - A key revoked, or a setting changed, while a gateway had lost Redis is noticed when the connection is back, not up to a minute later.

  No migration. **Rolling update: yes.**
- **A provider that breaks in the middle of an answer no longer fails the request.** When the connection broke while a complete answer was read, the client got
  `internal_error`; now the route's next model is tried and the failure counts in the provider statistics and the circuit
  ([Fallback](docs/routing-rules.md)). A provider that hangs can no longer hold a request forever: a stream in which nothing at all arrives for 10 minutes ends
  as `stream_interrupted` (`Gateway:StreamIdleTimeout`, `00:00:00` turns it off). Complete answers over 256 MB are refused (`Gateway:MaxResponseBodyBytes`).
  No migration. **Rolling update: yes.**
- **Fix: a request that fails inside the gateway no longer locks part of a budget.** When Redis failed after a request was admitted, or the client left while
  the content guard worked, the reserved amount stayed counted until the budget's period ended, and the request was missing from Usage. Every request with a
  valid key now ends in one usage record and holds nothing, live sessions included. No migration. **Rolling update: yes.**
- **Every gateway failure has the documented JSON error.** Some, such as the database being away during authentication, were an empty 500; they are now
  `internal_error` with the `request_id` ([Error codes](docs/errors.md)). A body the client stopped sending is 400 `invalid_request`.
- **An answer the provider gave is charged when the client leaves before getting it**, also when it left while the content guard checked the answer; that was free
  before.
- **Departments choose who is emailed.** Under *Organisation*, department admins turn email notifications on or off for their department and enter
  its addresses. They are told about the department's own keys and budgets only ([Email notifications](docs/email-notifications.md#departments)). It needs
  a gateway admin to have turned email notifications on, which no longer takes a list of recipients under Settings. A wrong address in one department stops nobody
  else's emails. New API: `GET`/`PUT /api/departments/{id}/email`; `EmailFailing` in `GET /api/attention` can be about a department. The migration
  `DepartmentEmails` adds a table that only the admin role can read. **Rolling update: yes.**
- **Email notifications.** Gateway admins can have what needs attention emailed: providers, budgets, routes and routing rules, models, keys
  and prices. Under *Settings > Email notifications* they set the mail server (SMTP), the lists of recipients and what each list is told
  about, and send a test ([Email notifications](docs/email-notifications.md)). Each list gets one email with what is new, and is told once about each
  thing. If the mail server refuses, *Emails not delivered* shows on the Overview. Off until it is set up; requests through the gateway
  are not involved. New API: `GET`/`PUT /api/settings/email`, `POST /api/settings/email/test`; `GET /api/attention` has the new kind `EmailFailing`. New
  dependency: MailKit (MIT). The migration `EmailNotifications` adds two tables that only the admin role can read. **Rolling update: yes.**
- **PII incidents help tell a false positive, without showing the value.** Each incident says, for example, that the check digit is wrong,
  that a number could be a date and time, or that an address is a shared mailbox (`hints` in `GET /api/usage/pii-incidents`). The facts
  are a fixed list stored as one number, so nothing of the text is saved. The migration `PiiHints` adds a nullable column to
  `UsageRecords` without rewriting the table; earlier requests show no facts. **Rolling update: yes.**
- **Your own personal data filters.** Gateway admins can add patterns to look for, such as case numbers, and email addresses, domains
  and phone numbers that never count, under *Settings > Personal data* (`GET`/`PUT /api/settings/personal-data`). They apply to every key
  with a PII policy, either only recorded or by the key's policy, and can be tried on a text before saving. A personnummer cannot be
  excepted. A pattern that would slow requests down is refused when it is saved. In `GET /api/usage/pii-incidents`, `category` can now also
  be a filter's name. The migration `PersonalDataFilters` adds two columns to `GatewaySettings` and the admin role may update
  them. **Rolling update: yes**; filters take effect on each gateway once it is updated, so add them after the update.
- **Personal data: fewer false positives, and more ways to write a personnummer are found.** For keys with a PII policy
  (`docs/personal-data.md`):
  - Personnummer: everything found before is still found. New are `900101 - 1234`, `1990-01-01-1239`, a minus sign for the hyphen, and
    any mistyped number after a word such as *personnummer*. In tool call input and `metadata`, numbers, field names and fields such
    as `id` and `name` are now searched too.
  - Phone numbers: ordinary Stockholm numbers (`08-123 456 78`) were not found and now are. Dates, decimals, coordinates, article
    numbers and parts of longer ids no longer count.
  - Email: `icon@2x.png` and `git@github.com` no longer count.
  - Fix: if the check of a text ever took too long, *Redact* sent it on as it was; now the whole text is replaced.

  A key with *Block* may refuse requests it let through before, and the other way round. No migration. **Rolling update: yes.**
- **Looking for personal data costs less.** The detector reads the text once instead of once per kind of value, and ordinary characters
  such as `²` and long dashes no longer make it copy the text several times. A 64 KB document takes 0.12 ms instead of 0.40, a short
  message with numbers in it 0.9 µs instead of 3.3. It finds the same as before. Only keys with a PII policy are affected. No migration.
  **Rolling update: yes.**
- **The Usage dashboard loads faster**: 30 days with 2 million records in 2.3 s instead of 3.1. Its two database queries now run at the
  same time, so each load uses two database connections. No migration. **Rolling update: yes.**
- **Redis does less work per request**, so it can serve more gateway instances: 13 % less Redis CPU per message for a key with rate
  limits and three budgets. The script that checks limits and budgets reads everything at once; its decisions are the same. No migration.
  **Rolling update: yes.**
- **Fix: a budget counter can no longer stay in Redis forever.** One that disappeared while a request was running was created again
  without an expiry. No migration. **Rolling update: yes.**
- **Containers start faster.** The images are now precompiled. On 1 vCPU the gateway is ready in 0.98 s instead of 1.33 s and answers its
  first request in 248 ms instead of 405; the admin API and the migration job also start faster. Speed once warm is the same. Each
  image is about 30 MB larger unpacked. If you build the images yourself, add `--os linux --arch x64` (`docs/releasing.md`).
  No migration. **Rolling update: yes.**
- **Streamed answers cost the gateway less.** Events are passed on as the bytes the provider sent instead of being decoded and encoded
  again, and events that arrive together are sent to the client in one write. At full load that is 10 % less CPU per message and an 11 %
  lower median; with answers at normal speed 3 % less CPU. No token waits for another: the gateway sends what it has before it waits for
  the provider. The metric `fors.gateway.stream.max_write` now covers such a burst, not one event. No API change, no migration.
  **Rolling update: yes.**
- **Fix: a stream is no longer cut off when a provider splits an emoji over two events** as `\ud83d` and `\ude00`, as some servers do.
  The events are passed on as they are. Answers translated from Anthropic or the Responses API are not covered. No migration.
  **Rolling update: yes.**
- **Fix: live audio is billed at the price of the transcription model that transcribed it.** A client that changed the model right after
  an answer could be charged the new model's price for the audio before the change. No migration. **Rolling update: yes.**
- **Large prompts cost the gateway less.** It no longer copies the request body to new memory when it reads it and when it
  sends it. With 128 KB prompts that is 10 % less CPU per message, a 14 % lower median and almost no full garbage collections
  (0.25 per second instead of 28). Text now goes to the provider as UTF-8 (`å`) instead of escaped (`\u00e5`), which is the same JSON
  but smaller. No change for clients or administrators, no migration. **Rolling update: yes.**
- **Fix: an exported configuration imports again when two providers have a model with the same name.** The import answered 400 *The
  configuration has duplicates*, although a model's name only has to be unique per provider. No migration. **Rolling update: yes.**
- **Fix: text to speech that the client gives up waiting for is charged by its estimated length.** It was recorded with 0 seconds and no
  cost, so it did not count against the budget either. No migration. **Rolling update: yes.**
- **Fix: an answer withheld by the content guard no longer links to an API reference that is not published**
  (`Gateway:PublishApiReference=false`), like the gateway's other errors. No migration. **Rolling update: yes.**
- **Fix: pictures that the client gives up waiting for are charged for models priced per picture.** The request was recorded with 0
  images and no cost. No migration. **Rolling update: yes.**
- **Fix: *Discover models* keeps a model's price per picture.** The list did not show it, and saving another price of the model there
  set it to 0, so later pictures cost nothing. It is now a field of its own. Check the price of image models whose price was changed in
  that list. No API change and no migration. **Rolling update: yes.**
- **The gateway's request handler is split into smaller parts** (reading the request, usage estimates, provider calls), and what an
  endpoint is, is described by three enums instead of seven flags. No change for clients or administrators, no migration.
  **Rolling update: yes.**
- **The gateway's shared request stages are five classes instead of one** (for developers): `RequestAuthenticator`, `RequestAdmission`,
  `RequestRouting`, `ProviderOutcomes` and `RequestRefusals`. The same work per request as before, measured. No change for clients or
  administrators, no migration. **Rolling update: yes.**
- **A price is one type in the code** (`PriceRates`, in the admin API and in the admin UI) instead of the same ten fields written out in
  each place that copies or compares prices. No change for clients or administrators, no migration. **Rolling update: yes.**
- **The admin API resolves model names in one place** (`ModelNames`) for rules, routes, import and export, and the list of routing rules
  no longer loads every model twice. No API change, no migration. **Rolling update: yes.**
- **The admin UI's API types are generated from the admin API** (`scripts/Update-ApiTypes.ps1`), and a test fails when they are out of
  date. They were a hand-written copy, so a field could be missed. What the fields mean is now also shown in the admin API's reference
  (`/scalar`), which lists the provider capabilities too. No API change, no migration. **Rolling update: yes.**
- **Admin UI tooling without the postcss-selector-parser advisory** (GHSA-67xj-gfww-g738). Only the linter used it; the published admin
  UI does not contain it. **Rolling update: yes.**
- **New filters in the admin console: type to find them.** One box finds keys, models, teams, endpoints and every other filter by part of
  their name, and shows the ones that are set; before, each was a drop-down that could not be searched. Keys and teams show where they
  belong. On a phone the filters are in a sheet and the ones that are set stay on the page. Custom dates apply when you press *Use these
  dates*, and *Clear filters* leaves the period. On *Usage*, names in the summary table and in chart legends filter by themselves, and
  filters that leave nothing are named with a button to take each away. Addresses with filters work as before. UI kit 2.0.0. No API change,
  no migration. **Rolling update: yes.**
- **Fix: a period means the same on both tabs of *Usage*.** *Last 7 days* (and 30 and 90) counted back from the current time on the
  *Dashboard* but in whole days on *Requests and costs* and in the CSV export, so the tabs showed different costs. It is now whole days,
  today included, on both and on *Provider stability*. *Last 24 hours* is now exactly that in the request list, the export and *PII
  incidents* too, where it was yesterday and today. No API change, no migration. **Rolling update: yes.**
- **Fix: *Discover models* lists an Ollama server's models also when their details are slow.** When reading the capabilities and context
  windows took more than 20 seconds, the whole listing failed. The models are now listed without the details that did not come in time.
  No API change, no migration. **Rolling update: yes.**
- **Model discovery has one class per kind of provider** (`src/Fors.AdminApi/Catalog/Discovery/`), and the *Discover models* dialog is
  split into its list, rows and editor. No change for administrators, no migration. **Rolling update: yes.**
- **An upload with several pictures or documents takes much less of the gateway's memory.** Each file reserved a buffer for the whole form:
  16 pictures of 3 MB reserved about 660 MB, and now 64 MB. All files of an upload share one buffer. The code for audio, picture and
  document uploads is now the same, with one set of rules for each. No change for clients, no migration. **Rolling update: yes.**
- **Fix: a live session that changes its input transcription model is charged each model's own price.** All transcription in the session was
  charged at the price of the model chosen last, so changing to a cheaper one also made the earlier transcription cheaper. No migration.
  **Rolling update: yes.**
- **The code for live sessions is split into its parts** (connecting, the running session, its budget, its usage and the rules for its events).
  A session that breaks inside the gateway now also has its PII findings in the usage record. No change for clients, no migration.
  **Rolling update: yes.**
- **`:latest` moves only after a release has passed its smoke tests.** The images got the tag before the tests, so hosts that follow
  `:latest` could pull a release that then failed. No migration. **Rolling update: yes.**
- **The admin API's `/version` needs a signed-in user**, as the sign-in page already does not tell which version runs. The gateway's and
  the Data API's `/version` are unchanged. A monitor that reads it on the admin API gets a redirect to the sign-in instead: use
  `/health/ready`. No migration. **Rolling update: yes.**
- **Vulnerabilities can be reported privately** ([SECURITY.md](https://github.com/thekim1/fors/blob/main/SECURITY.md)). For developers:
  the CI actions are pinned to commits, a test lists who may call each endpoint of the admin API and the Data API, and *Flake hunt*
  fails when the tests could not run. A live audio test no longer fails now and then because of another test. **Rolling update: yes.**
- **The browser tests run in CI** (for developers): on pull requests that change the admin console or its API, every week and before a
  release, so a release that breaks the console is stopped. `tests/e2e/run-on-trial-stack.sh` runs them with Docker only, in about 4
  minutes instead of 40. The actions the workflows use are updated too. **Rolling update: yes.**
- **Fix: a database that is down at the nightly clean-up no longer stops the admin API.** The clean-up could not save its outcome, and
  that error stopped the whole admin API until it was restarted. It is now logged and the clean-up runs the next night. In *Settings*,
  *Run now* also says when the clean-up failed instead of *Old data removed*, and *Check now* follows a check that takes more than two
  minutes. The admin API's three scheduled jobs share one base (`ScheduledJob`). No API change, no migration. **Rolling update: yes.**
- **The key form in the admin console is split into its parts** (`src/admin-ui/src/components/keys/`): `keyDraft.ts` holds the rules without
  state, `useKeyChoices.ts` the providers and models to choose from. No change for administrators, no migration. **Rolling update: yes.**
- **Fixes from a review of every page in the admin console.** Tables wider than their place could not be scrolled, so columns were cut off
  (*PII incidents*, *Keys*, *Audit log* and others): they scroll now. *Organisation*: a team's *Keys* shows that team's keys, with a new
  filter *Team* on *Keys*. Deleting a key's budget asks first, and a key with a token quota can also get a cost budget for the same period.
  The links to failed requests cover the same 24 hours as the number they stand beside. *Routes* no longer says that requests land on
  disabled or drained targets. The *Catalogue* shows prices per minute, image or page instead of 0,00, and for an alias or model only the
  capabilities its kind is called for. *Overview* counts the whole first day of the daily spend, and compares this month's spend with the
  monthly budgets only. *PII incidents* counts what the category and action filters leave. *Audit log* can be filtered by integrations,
  alerts and keys. Viewers are no longer offered a key filter that finds nothing. Amounts and token limits can be typed as `10 000`. A
  changed filter on *Providers & models* starts from the first page, budgets show their meter on a phone, and the texts of the residency
  header and of an empty budget list say what applies. The admin API's `GET /api/catalog` has a new field `price` with every rate, and its
  `capabilities` are those of the model's kind. No migration. **Rolling update: yes.**
- **Search in the admin console finds keys, teams, models, routes and rules**, not only pages and settings. Type part of a name, or a
  key's prefix, in the search box (Ctrl K) and open the match. Only what your role may open is searched. No API change, no migration.
  **Rolling update: yes.**
- **The list of keys has pages of 25**, like models and providers. With hundreds of keys it was one long page, above all on a phone. The
  search, the filters and the counts still cover every key, and a new key's page opens by itself. In every list, the next page starts at
  its top. No API change, no migration. **Rolling update: yes.**
- **A pull request marked ready right after it was made keeps its CI runs** (for developers). The skipped run of the draft could cancel
  the real one, so the browser tests did not run. No change for clients or administrators.
- **Lists can be sorted on a phone.** *Keys*, *Providers* and *Models* have a *Sort by* field and a direction button above the rows, where
  the column headers do not fit. The keyboard no longer stops at the hidden headers. No API change, no migration.
  **Rolling update: yes.**
- **The audit log names what was changed.** It showed an id and internal types such as *VirtualKey*. It now shows the name the key, team,
  model or rule had when the entry was made (today's name when the entry has none), and a budget's owner. Ids, also the actor's, are under
  *Show*. The admin API's `GET /api/audit` has a new field `entityName`. No migration. **Rolling update: yes.**
- **A new routing rule starts switched off in the admin console.** It was on, for every request, as soon as it was saved. Test it, then
  switch it on in the form or the list. The form warns when a rule that is on applies to every request. The API's default is unchanged. No
  API change, no migration. **Rolling update: yes.**
- **An open key, an open request and the scope chosen in *Routing rules* are in the address**, so they can be shared and are still there
  after a reload (`/keys?key=…`, `/usage?tab=requests&request=…`, `/routing-rules?scope=Team`). The search, *Needs attention* and links to
  a key open that key instead of a list filtered by its name. No API change, no migration. **Rolling update: yes.**
- **The owner of a budget is found by typing** a part of its name, department, team or key prefix, instead of scrolling a drop-down with
  every key. The UI kit is version 2.1.0 (`PickField`, sorting on a phone, `reveal` in `useTableView`). No API change, no migration.
  **Rolling update: yes.**
- **A key shows who created it by name**, not by an id. The name is stored with the key (`createdByName` in the admin API); the migration
  `KeyCreatorName` adds a nullable column and fills it for existing keys from the audit log, where it has their creator. Earlier versions
  ignore the column. **Rolling update: yes.**
- **A cost too small for four decimals shows as `<0,0001 US$`** in the admin console, not as 0,00 US$, and counts in text are written like
  the others ("1 186 requests"). **Rolling update: yes.**
- **Models of a provider that is switched off say *Provider disabled*** instead of *Enabled*, *Capabilities* says *Not set* for a chat model
  without any (and a dash for other kinds) instead of *Unknown*, and *Health & operations* lists the providers that need attention first
  and those switched off last. **Rolling update: yes.**
- **Small layout fixes in the admin console:** times in *Requests*, *PII incidents* and the audit log take two lines at most; the filter of
  *Budgets* is as wide as on other pages; the phone's *Filters* button and *Health & operations* in the menu are no longer cut; a
  residency's symbol has a space after it; and why a department or team cannot be deleted is in its ⋯ menu, not always on the page.
  The UI kit is version 2.2.0 (`hint` on a `MenuItem`). **Rolling update: yes.**
- **The charts of *Provider stability* are easier to read:** a single hour or day with traffic is a clear dot, and choosing a provider in the
  legend brings its line to the front when lines cover each other. **Rolling update: yes.**
- **Fors has a logo, and the admin console shows it:** a stone cut by a river, where the river forms an F. It replaces the hub icon at the top
  of the menu, in the phone header and on the sign-in and setup pages, in the text colour of the theme or of the system's high-contrast
  mode. The browser tab has the same mark instead of the green F and follows the browser's light or dark mode, and a shortcut on a phone's
  home screen gets an icon. An organisation's own logo (*Settings > Branding*) is shown as before. The website has the same logo and icons,
  and its pictures of the admin console show it. **Rolling update: yes.**

## 0.16.0 - 2026-12-22

**Know when a provider stops working**: failed attempts are recorded with their cause, an account that rejects its key or is out of
credit is skipped, and alerts can go to **Teams or Slack**. **Costs can be checked and filled in** afterwards. In the admin console:
one list of what needs attention, routing rules without code, what a change affects before you make it, and models that retire or are no
longer offered. New users can **try Fors with one file and Docker**.

**Breaking: the names from before Fors are gone.** Keys that begin with `ume-` stop working, so look for them before you upgrade
([upgrade guide](docs/upgrade-guide.md#0160-alerts-in-teams-and-slack-and-the-names-from-before-fors-are-gone)). Additive migrations; no
required configuration change. **Rolling update: yes** from 0.12.2 up to 0.15.1; from anything older, upgrade to 0.15.1 first.

- **Alerts in Teams and Slack.** The alert webhook can write a message to a Teams or Slack channel instead of JSON, with the name of the
  department, team, key or provider and a link to the admin console: `FORS_ALERT_WEBHOOK_FORMAT=Teams` or `Slack`
  ([Alerts in Teams and Slack](docs/alerts.md)). *Settings > Alerts* shows whether alerts are on and sends a test alert. The JSON body of
  a budget alert has a new field, `scopeName`. No migration. **Rolling update: yes.**
- **Fix: *Discover models* scrolls properly.** The list of models scrolled inside a dialog that also scrolled. In a low window the list
  shrank to a few pixels and the dialog scrolled over empty space, and the dialog changed size while you searched. It now has
  the same height all the time and one scrolling area, with the title and *Add selected* always in view and, where there is room, the
  search too. No API change and no migration. **Rolling update: yes.**
- **Database grants always follow the image.** The `migrations` step applies the database grants at every start, in Compose, Portainer
  and Kubernetes, and nothing has to be run by hand. It read them from the stack or deployment files, though, so a Portainer
  stack that only re-pulls `:latest` images got the new version with the old grants. They are now part of the migrations
  image. A mounted `app-roles.sql` from another version is ignored, with a warning in the log. No migration. **Rolling update: yes.**
- **The alert webhook also tells when a provider's account stops working.** A rejected credential or an empty account was only
  shown in the admin console and in metrics, and is easy to miss while a fallback answers. The gateway now posts it to the
  webhook that already gets budget alerts: once per provider and cause in 24 hours, and again if a new credential fails too
  ([Alerting](docs/runbook.md#alerting)). New deploy variable `FORS_ALERT_WEBHOOK_URL`; until now the setting `Gateway:AlertWebhookUrl`
  was in none of the deploy files. A webhook that answers with an error is now logged, its address is kept out of logs and
  traces, and an invalid address stops the gateway at startup instead of at the first alert. Requests never wait for it. No
  migration. **Rolling update: yes.**
- **Costs missing from before a model had a price can be filled in.** Such requests were recorded as free for good. *Settings >
  Missing costs* shows them per model for a period and, after a confirmation, fills in the cost at the price that applied then or
  at the model's first price ([how it works](docs/providers-and-models.md#requests-from-before-a-model-had-a-price)). A cost that
  was already charged never changes, and budget limits do not count the added cost in the current period. Every run is in the audit
  log. API: `GET` and `POST /api/usage/missing-costs` (gateway-admin). Migration `FillMissingCosts` (a database
  function). **Rolling update: yes.**
- **A cost can be checked against what was billed.** Usage records now store the tokens written to the prompt cache, reasoning
  (thinking) tokens, audio input and output tokens and the number of generated images. Fors already charged for them, except that
  reasoning is part of the output, but kept only the totals, so the cost of a Claude request could not be checked afterwards.
  They are shown in a request's details under *Requests and costs* when they are not zero. No cost changes, and earlier requests
  show none of them. API: five new fields in `GET /api/usage/requests` and in the Data API's `/v1/usage/records`. Migration
  `UsageQuantities` (five columns with a default; no table rewrite). **Rolling update: yes.**
- **A stream that fails at once falls back.** Some providers accept a streamed request and then report an error as the first
  event, for example that they are overloaded. The client got that error, and Fors recorded a success. Fors now waits for the first
  event before it answers: an error, an empty stream or a broken connection there tries the next provider, counts in the provider's statistics
  and pauses an account that does not work, exactly as the same HTTP error does. An error later in a stream is still passed on, but is
  recorded as a provider error (`stream_interrupted`). New setting `Gateway:StreamStartTimeout` (off by default) also gives up a
  provider that has not sent its first event in time, while another provider can take over. The response headers of a stream now
  arrive with its first event, and `LeastLoaded` balancing compares the time to that event. No API change and no migration. **Rolling update: yes.**
- **The images have the fixed glibc (CVE-2026-136270).** Microsoft has rebuilt the .NET 10.0.16 base image, so it is pinned
  again and the exception in `.trivyignore.yaml` is gone. No API change and no migration. **Rolling update: yes.**
- **A provider whose account does not work is skipped, and you are told.** When a provider rejects the stored credential or is
  out of credit, requests fall back and the provider goes last for 5 minutes instead of costing every request a wasted call.
  *Needs attention* shows *Credential rejected* or *Out of credit* until a new credential is saved or the provider answers again.
  An empty account that a provider reports as an invalid request (Anthropic's "credit balance is too low", or a 402) now falls back;
  it used to be returned to the client. New setting `CircuitBreaker:AccountPauseDuration`.
- **Provider stability counts the failures a fallback saved, and says why.** A provider that failed every request looked healthy
  as long as another one answered. Failed attempts are now counted by cause (never the provider's error text), and provider status,
  availability and error rates include them, so **error rates can rise after the upgrade**. A rate limit that a fallback absorbed
  is listed but is not an error. New metric
  `fors.gateway.failed_attempts`. Successful requests do no extra work. API: `GET /api/ops/providers/stats` has `causes`, and
  `requests` and `providerErrors` include these attempts, there and in `GET /api/ops/health`. Migration `FailedAttempts` (a new
  table, a nullable column and the retention function). **Rolling update: yes.**
- **Try Fors with one file and Docker.** `compose.trial.yaml`, attached to every release from this one, starts the gateway,
  the admin console, a login with test users, demo data and a fake LLM on your own computer
  ([Try it on your computer](docs/try-it.md)). No domain, login provider or LLM key is needed. It is only for trying Fors:
  its passwords are public, so it listens on `127.0.0.1` alone. The release also has a `fake-llm` image, which only the
  trial uses. Existing installations are not affected. No API change and no migration. **Rolling update: yes.**
- **A new installation names no organisation.** The menu and the sign-in page showed *Umeå kommun* until someone changed it;
  now they show no name until you set one under *Settings > Branding*. An existing installation keeps the name it shows.
  The examples in the guides no longer use the name either, and the release's SBOM names Fors as the supplier. Migration
  `NoDefaultOrganisationName` changes only a column default. No API change. **Rolling update: yes.**
- **Documentation: from an empty Docker host to a first answer.** *Getting started* on the website begins with the Docker
  quick start, and every way in ends with a request. New pages: [Your first model, key and request](docs/first-request.md),
  [Call the gateway](docs/calling-the-gateway.md) (streaming, tools, embeddings and headers with the OpenAI and Anthropic
  SDKs) and [Error codes](docs/errors.md) (every code, its status and what to do). The website has full-text search, says
  which release is the latest and marks what is not released yet, and tables no longer break words and can be read on a
  phone. Notes for maintainers have moved to [Build and release](docs/releasing.md) and
  [Integrations: design](docs/integrations-design.md). Documentation only. **Rolling update: yes.**
- **The UI kit can be taken over by another application with one command.** `scripts/ui-kit-sync.mjs` in `src/admin-ui`
  copies the kit from a Fors checkout, follows later versions, refuses to overwrite a copy that was edited, and fails in CI
  when one was ([The UI kit](docs/admin-ui.md#the-ui-kit)). Källa's improvements to its copies are now in the kit. Nothing
  changes for admins except that a drawer's subtitle is in the normal font when it is a name. No API change and no
  migration. **Rolling update: yes.**
- **Usage: every filter changes every figure.** Key, model and provider now also limit the summary on *Requests and costs*,
  and *Export CSV* follows all the filters in the bar (it used to follow only the period). The totals are four tiles, and
  the outcome is chosen at the request list it belongs to. Also fixed: on the dashboard, *Outcome: All errors* gave an
  error, and *Provider: No provider (refused)* always showed nothing; and a slow answer could replace the figures of a
  filter chosen after it. API: `GET /api/usage/summary` and `/api/usage/export.csv` take `keyId`, `model` and `provider`
  (the export also `departmentId` and `teamId`), and `GET /api/usage/metrics` takes `errors=true`. No migration.
  **Rolling update: yes.**
- **The same filters everywhere, in one line.** Every page with filters now has the same bar: search, period, the filters
  used most, *Add filter* for the others, *Clear filters* and how many match, such as *3 of 104 keys*. A filter is as wide
  as what is chosen, not as its longest choice, and a set filter always shows. On a phone the filters are in a sheet behind
  *Filters (2)* instead of filling the first screen. Links to filtered pages work as before. No API change and no
  migration. **Rolling update: yes.**
- **Buttons, fields and filters in one size.** Controls that stand together are now equally high on every page: 36 px, and
  44 px on a phone, where some were too small to tap. The chart switch on *Usage* is the same control as elsewhere, and a
  grouped ⋯ menu on a phone is read as a list by a screen reader. The parts shared with Källa are now a listed UI kit
  (`src/admin-ui/ui-kit.json`) that a test keeps free of anything only Fors has. No API change and no migration.
  **Rolling update: yes.**
- **Build and test rules without code.** A rule's condition is built from rows of field, comparison and value, all of which
  must be true, such as *Prompt size* *is over* *20000*. *Write as code* shows the same condition as text and is where a
  condition the rows cannot show opens, unchanged. *Test* in the rule form tries the rule as it is in the form together with
  the saved ones, before anything is saved. Also fixed: the key and team lists of *Test a request* could be empty. API:
  `POST /api/routing-rules/test` takes `draft` and `draftId`. No migration. **Rolling update: yes.**
- **A shorter key form, and Duplicate.** *New key* asks for team, name, expiry date and models, which can be searched, on
  one screen. Everything else is under *Advanced*: closed, with a line that says what differs from the defaults, and opened
  by an error in it. A new key gets the same settings as before when nothing is changed there. Chosen models that the
  chosen providers do not have are named instead of silently removed. *Duplicate…* on a key's ⋯ menu makes a new key with
  the same settings and its own secret; budgets are not copied. No API change and no migration. **Rolling update: yes.**
- **Add a model in one flow.** *Discover models* is now also on the *Models* tab, where you choose the provider. A model
  with a price is added switched on; one without a price is added **switched off** (every model used to be added switched
  on), because the cost of its requests is not counted. The list says which before adding and lets you change it. The next
  step shows the added models with *Set price*, *Add as last fallback* of a route and *Switch on*. The model form also says
  when a model has no price. Also fixed: the links to failed requests on the *Overview* were too small to tap on a phone.
  No API change and no migration. **Rolling update: yes.**
- **One list of what needs attention.** The *Overview* now gathers everything that fails, will fail or waits for a
  decision, most severe first: open circuits, models no longer offered, routes and routing rules without a working target,
  budget alerts, keys that expire within 14 days, models that retire within 60 days, rules that are ignored, miss a model
  or need an owner, and enabled models without a price. It shows three and *Show all (N)*, each with a button to the place
  where it is fixed, and an item is gone once it is. Department admins see their own keys and budget alerts. API: new
  `GET /api/attention`. No migration. **Rolling update: yes.**
- **Key expiry in view, and safer rotation.** *Keys* has an *Expires* column with a mark from 14 days before, sorting, and
  filters for keys that expire within 14 days, have no expiry or have not been used for 90 days. *Rotate* now keeps the
  old key for 24 hours unless you choose otherwise (it used to revoke it at once), can keep it for 7 days, says when the
  overlap ends, and asks when the new key expires: until now it got the old key's date, so a key about to expire was
  replaced by another about to expire. API: `POST /api/keys/{id}/rotate` takes `Grace7Days`, `expiresAt` and
  `neverExpires`; without them it does what it did, `RevokeImmediately` included. No migration.
  **Rolling update: yes.**
- **See when a model retires.** *Discover models* and the nightly check now read the retirement dates that Anthropic,
  OpenAI and GDM publish. *Providers & models* shows them, as a warning from 60 days before, and the status filter
  *Retiring* lists these models. An admin can set a date of their own in the model, for example for a Foundry deployment;
  it wins over the provider's, and the check never changes it. Nothing is disabled on the date. API: `Model` has
  `retiresOn`, `retiresOnOverride` and `providerRetiresOn`, `DiscoveredModel` has `retiresOn`, and models are created and
  changed with `retiresOn`. Migration `ModelRetirementDates` adds two nullable columns to `ModelDeployments`, which
  earlier versions ignore. **Rolling update: yes.**
- **Replace any model, and see it first.** *Replace model…* is on every model's ⋯ menu, no longer only on models a
  provider stopped offering. Choosing the new model lists the routes, routing rules and keys it touches before anything is
  saved, and the result lists the same. Keys limited to the old model are named instead of counted, and *Also let these
  keys use …* (off by default) adds the new model to them; keys whose provider or data residency limits leave the new
  model out are listed and never changed. API: `POST /api/models/{id}/replace` takes `updateKeys` and `dryRun`, and
  answers `routes` and `routingRules` as `{ id, name }`, and `keys`. No migration. **Rolling update: yes.**
- **See what a change affects before you make it.** The model drawer has a *Used by* section with the routes, routing
  rules, keys and requests of the last 7 days that use the model, each with a link. Disabling, renaming or deleting a
  model or provider, and draining a provider, first shows the same list and says which routes and rules stop working;
  what nothing uses is still changed in one click. *Routes* and *Routing rules* now show a target that is disabled,
  drained or no longer offered, and say when all requests fail. A refused delete or rename names every route and rule in
  the way, with links, instead of the first one or none. API: new `GET /api/models/{id}/impact` and
  `GET /api/providers/{id}/impact`; route targets have `problem`, routing rules `unavailableModels`; these refusals have
  `code: in_use` with `routes` and `routingRules`. No migration. **Rolling update: yes.**
- **YamlDotNet 18.1.2** in the local development host (Aspire), for GHSA-r5w3-c3gf-w53h. No shipped service uses it.
- **Changing a model or provider name no longer breaks routing rules and keys.** Rules and keys name models in text, and
  several changes left them pointing at nothing, or at something else:
  - Deleting or renaming a model, or deleting its provider, is now also refused while a rule uses it as
    `provider/model`. A rule that uses a *route* of the same name no longer stands in the way.
  - Renaming a provider moves the rules (`provider/model`) and keys (allowed models and providers) that name it, each
    change audited. The form says that clients calling `provider/model` must change.
  - Adding a model whose name another provider already has makes clients name the provider. The console now asks first.
    Rules and keys that used the plain name then get `provider/model`, so they keep their model, and a key no longer
    comes to allow the new provider's model.
  - *Replace* leaves rules that use a route with the old model's name alone, and joins targets that become the same model
    by adding their weights.
  - *Discover models* no longer erases a saved model's output limit.
  - *Providers & models* shows that it loads instead of "No models yet".

  **API:** `POST /api/models`, `PUT /api/models/{id}` (on a rename) and `POST /api/ops/config/import` answer 409 with
  `code: model_name_shared` the first time a name gets a second provider; send `confirmSharedName: true` to go on.
  Condition errors say *character* instead of *tecken*. Migration `TemplateRuleHeader` changes `x-ume-route` to
  `x-fors-route` in the shipped example rule, if nobody has edited it. **Rolling update: yes.**
- **Admin UI specs no longer fail at random when the clock steps back**, as WSL's does. `parse5`, which only the specs
  use, is updated to 8.1.1 (GHSA-wp8c-jm64-5g84).
- **Models a provider no longer offers.** *Discover models* now also compares the provider's list with the models added
  for it, and the admin API does the same for every enabled provider once a night (`Admin:CheckModelAvailability`,
  default on). A model the provider no longer lists is flagged, never deleted: *Discover models* and *Providers &
  models* show it with the routes, routing rules and keys it affects and whether they keep a working target, and the
  Overview warns when one is used (*Requests fail* when a route or rule has no working target left). An admin can
  disable it, replace it (every route and routing rule moves to another model of the same kind in one change), or keep
  it as it is. A provider can opt in to *Disable models the provider no longer offers* (off by default): the nightly
  check then disables such a model while its routes and rules keep a working target. A failed, empty or incomplete list
  flags nothing; Ollama's `:latest` tag and dated snapshots of an alias (`claude-sonnet-4-5-20250929`) count as listed.
  Settings > *Model availability* shows the last check per provider. The behaviour is defined in
  [docs/model-availability.md](docs/model-availability.md). API: `POST /api/providers/{id}/discover-models` now
  answers `{ models, unlisted }` instead of an array; new `GET /api/models/unlisted`,
  `POST /api/models/{id}/acknowledge-unlisted`, `/replace` and `/enabled`, and `/api/settings/model-availability`.
  Migration `ModelAvailability` adds `ModelDeployments.UpstreamLastSeenAt`, `UpstreamMissingSince`,
  `UpstreamMissingAcknowledged` and `ProviderAccounts.DisableUnlistedModels`, `ModelsCheckedAt`, `ModelsCheckError`
  (all nullable or default false). **Rolling update: yes** (older instances ignore the columns).
- **The names from before Fors are gone** (accepted since the rename in 0.12.0 as old names; HANDOVER said "until
  0.13"). Refused now: keys `ume-sk-…` and `ume-dk-…`, the headers `x-ume-*` (no longer read or written),
  `/v1/ume/context`, the model facts under `ume`, the stream cost comment `: ume-cost-usd=…` and `UME_PROVIDER_*` in an
  imported configuration document. Removed from the deployment: the one-shot `roles` service that renamed the database
  roles, the Portainer bootstrap's copy of the `ume-certs`/`ume-secrets` volumes, `deploy/upgrade/` and the two 0.11.0
  upgrade tests in `deploy-e2e.yml`. `LegacyNameTests` becomes `OldNameTests`, which checks that each old name is
  refused. **Breaking:** look for old keys before upgrading, and from 0.12.1 or older upgrade to 0.15.1 first
  ([upgrade guide](docs/upgrade-guide.md)). No migration.
- **Documentation: the agentgateway comparison without its finished plan.** Its plan table (13 of 14 items done) is a
  short *What we took from it*; the one open item, golden-file tests for the OpenAI <-> Anthropic translation, is in
  the handover's open items. No code change.
- **Documentation: finished plans removed.** The admin UI layout audit (every step done), the performance improvement
  plan (items 1 to 5 done) and the Claude Code subscriptions analysis (not pursued, replaced by the Claude apps gateway
  plan) are removed. The streaming findings are now the *Streaming* section of the performance page, and the remaining
  work from both is under its *Not done (yet)*. No code change.
- **Documentation: Quick start with Docker.** A step-by-step page for running a release's prebuilt images with
  `compose.portainer.yaml` and Docker Compose, and `deploy/quick-start.env.example`, the smallest `.env` (only
  `FORS_DOMAIN`, the Data API commented out). No code change.
- **Usage: the chart tooltip is no longer covered by the next card.** In the Lumen theme the hovered chart's tooltip
  was drawn under the card to its right, which hid its values and total; the hovered card is now lifted above its
  neighbours. The *Show the failed requests* button on *Requests and costs* is 24 px high (WCAG 2.5.8 target size). No
  migration and no configuration change.
- **Security update: Vite 8.4.2 and semver 7.8.6 in the admin UI.** GHSA-p4f5-76q4-ffq7 (critical: the Vite development
  server let a network client run code; the served admin UI is a static build and was not affected) and a ReDoS in
  semver. Only `package-lock.json` changes.

## 0.15.1 - 2026-12-14

Patch release: **GDM prices from GDM's model status API**, with **Riksbanken's daily SEK/USD rate** as a per-provider
choice (off by default), **Settings laid out as in Källa** (one section at a time, the section in the address), and the
admin API and Data API no longer log SQL at Information. One additive migration (`ProviderRiksbankExchangeRate`); no
required configuration change. **Rolling update: yes** from 0.15.0.

- **GDM prices from the model status API, and Riksbanken's rate per provider.** The GDM catalogue is now read from
  GDM's JSON model status (`Admin:GdmCatalogUrl`, new default `https://ai.gdm.se/api/model-status`, still no key)
  instead of the public page's Next.js payload; a configured `https://ai.gdm.se/` keeps working. A GDM provider can turn
  on *Convert SEK prices at Riksbanken's daily rate* (`riksbankExchangeRate`, off by default): its SEK list prices are
  then converted at Riksbanken's latest SEK/USD rate (SWEA series `SEKUSDPMI`, `Admin:RiksbankRateUrl`, no key, read at
  most every 12 hours) instead of `Admin:GdmSekPerUsd`. A rate outside 1 to 100, older than 14 days or more than 20% from
  the last one is refused and the last good one kept; a model's price changes only when the conversion moves it 2% or
  more, and its source names the rate and date (`GDM public list: gdm/<model> at 10.49981 SEK/USD (Riksbank
  2026-12-14)`). Settings shows the rate. Migration `ProviderRiksbankExchangeRate` adds
  `ProviderAccounts.RiksbankExchangeRate` (default false). The admin API needs outbound HTTPS to `api.riksbank.se` for
  providers that use it. **Rolling update: yes** (older instances ignore the column).
- **Admin API and Data API: no SQL in the log.** They log Entity Framework Core at `Warning`, as the gateway already
  did, so each database command is no longer an Information line (the SQL text, not its values). Set
  `Logging__LogLevel__Microsoft.EntityFrameworkCore=Information` to see the commands again. No migration.
- **Admin UI: Settings is laid out as in Källa.** The page shows one section at a time, chosen in a grouped list at the
  side (a *Section* picker on a phone), and the address names the section, for example `/settings/retention`. Search
  opens a section directly, *Model prices* too. Opening another section with unsaved changes asks first. No migration
  and no configuration change.

## 0.15.0 - 2026-12-11

Minor release: the **GDM AI provider** (chat, embeddings, images billed per megapixel, reranking, speech, document
conversion billed per page, live transcription, SystemOne and forecasts, with prices from GDM's public catalogue),
**.NET 10.0.16** for four high runtime and ASP.NET Core advisories, trace sampling at a tenth by default and the
runbook's *Alerting* section, and *Your access* names the running release. Two additive migrations
(`GdmDocumentConversion`, `GdmImageMegapixels`); no required configuration change. **Rolling update: yes** from 0.14.0,
0.13.0 and 0.12.2; add a GDM provider only once every instance runs 0.15.0.

- **Alerting and trace sampling.** The runbook has an *Alerting* section: how the OTLP telemetry reaches a monitoring
  system (a collector exporter, or Prometheus scraping the collector; Fors still has no scrape endpoint) and which
  gateway metrics to alert on. With `FORS_OTEL_ENDPOINT` set, the gateway now keeps a tenth of the traces that start
  there (`parentbased_traceidratio`, `0.1`; `FORS_OTEL_TRACES_SAMPLER` and `FORS_OTEL_TRACES_SAMPLER_ARG`, in
  Kubernetes `OTEL_TRACES_SAMPLER*` in `fors-gateway-config`) instead of all of them; a caller's `traceparent` decision
  still wins. Set the argument to `1.0` to keep every trace. Metrics are unchanged. **Rolling update: yes.**
- **Security update: .NET 10.0.16.** The service images are built on `aspnet:10.0.16-noble-chiseled-extra`
  (CVE-2026-128145, CVE-2026-133285 in the .NET runtime; CVE-2026-133298, CVE-2026-136568 in ASP.NET Core) and the
  ASP.NET Core, EF Core and Extensions packages are 10.0.16. glibc CVE-2026-136270 is fixed in Ubuntu but not yet in
  Microsoft's image; it is accepted in `.trivyignore.yaml` until 2027-01-15, and the image is re-pinned when a rebuilt
  digest is published.
- **GDM AI provider: document conversion, live transcription and exact image pricing.** `/v1/documents/convert`
  takes GDM's multipart `files` form and bills `usage.pages` × `perPageUsd`; `Gateway:DocumentPageEstimate` (default
  100) is the pre-answer reservation. `pages` and `megapixels` are new usage/monthly-total columns and Data API fields,
  with migrations `GdmDocumentConversion` and `GdmImageMegapixels`; `fors_retention_step` is replaced in both. GDM
  live transcription uses its vLLM protocol at `wss://<gateway>/v1/realtime/gdm` (16 kHz PCM,
  `transcription.done` with `audio_seconds`); the OpenAI Realtime endpoints are unchanged. GDM FLUX images are billed
  by the megapixels of the pictures returned (the answer's `size`, else the requested one) × `perMegapixelUsd`; the
  public per-megapixel and per-page prices are converted from SEK with `Admin:GdmSekPerUsd`. Discovery also offers
  GDM's twentieth billing model `docling-advanced` (not in `/models`) with upstream model `docling`; the gateway
  always sends it with `quality=advanced` and refuses `quality=advanced` on plain GDM `docling`, so advanced pages are
  never charged the standard price. A document answer without a page count is charged `DocumentPageEstimate` pages.
  A GDM live session cannot switch its model with a top-level `model` next to a `session` object; GDM live sessions
  are left out of the latency metrics like the other live sessions; the PII scan skips `images`/`videos` arrays only
  when they hold media (data URLs or long base64). `Microsoft.Bcl.Cryptography` is pinned to 10.0.16
  (GHSA-jhxf-6qff-p2jg).
  `GdmCatalogService` health (last read/error) is shown in Settings. The proxy examples allow 100 MB bodies for
  document conversion. **Rolling update: no** for adding these providers/models: older
  instances do not know the new provider type, model kinds, capabilities or usage columns; upgrade every instance
  before adding them.
- **GDM AI provider, first phase.** A `Gdm` provider type (`https://ai.gdm.se/api/v1`, Bearer) serves chat, embeddings,
  images, reranking, recorded speech to text, text to speech (`/v1/audio/speech`), SystemOne decisions
  (`/v1/systemone`) and forecasts (`/v1/forecast`). GDM's authenticated model list has only ids, so discovery reads
  GDM's public model catalogue (`Admin:GdmCatalogUrl`, default `https://ai.gdm.se/`) for model types, context windows
  and list prices, with a built-in map of the current ids as fallback. Public prices are in SEK; set
  `Admin:GdmSekPerUsd` to convert them to USD, or leave it empty to keep prices manual. Token and per-hour prices
  follow the daily price update; per-megapixel image prices and per-page document prices are not converted yet.
  Text-to-speech is billed from `X-Audio-Duration-Seconds`. No migration. Add a GDM provider only after every gateway
  instance runs this version: older instances do not know the new provider type or model kinds.
- **Admin UI: *Your access* names the running release.** The user menu's *Your access* shows *Version*, for example
  *Fors 0.14.0*. `/bff/user` returns it only after sign-in, so the sign-in page does not tell anyone which version
  runs. No migration and no configuration change.

- **Admin UI: a filter chip's focus ring goes round the whole chip.** The ring of a chip's select or text field was
  drawn inside the chip and cut through the filter's name ("Kind:"); it now goes round the whole chip, and the ×'s ring
  stays inside it. A select chip is at most 20rem wide, so a long value ends in "…" instead of widening the chip to its
  longest option. No migration and no configuration change.

- **Website: Fors's mark is an F, and the docs are wider.** The header's mark and the favicon show *F* instead of the
  hub icon; a docs page is up to 1600 px wide instead of 1280 (its header and footer too), so tables need less
  sideways scrolling on a wide screen.
- **Security updates (admin UI tooling).** The admin UI's build and test tools no longer pull in `cross-spawn`,
  `minimatch` and `glob` versions with the advisories GHSA-ghv9-86vm-4v8m, GHSA-cf2h-pxjq-68xw, GHSA-c859-jr93-m5j4,
  GHSA-hqmv-qgp3-jx75 and GHSA-qxr8-q827-836c (none is in the shipped bundle): `package.json` overrides them to
  `cross-spawn` 7.1.2, `minimatch` 11.0.9 and `glob` 14.0.6. No migration and no configuration change.

## 0.14.0 - 2026-11-28

Minor release: the admin UI follows Källa's layout rules on every page (the layout audit, steps 0 to 10: a user menu,
filters as chips kept in the address, ⋯ menus for rare actions, summary tiles, phone headers, Settings in sections,
and addresses of their own for departments, routes and routing rules), the Compose upgrade from 0.11 reads the
installation, and `init-deployment.sh` can be run again as yourself. Two fixes: a model no longer costs 0 until the
next catalogue reload, and a live session whose provider dropped is recorded as a provider error. No migration, no
configuration change. **Rolling update: yes** from 0.13.0 and 0.12.2; from 0.12.0, 0.12.1 and 0.11 as for 0.13.0.

- **Smaller page items** (layout audit step 10, rules 2 to 5):
  - **Catalogue:** a search over names and descriptions and a *Kind* chip, both kept in the address (`?q=&kind=`) and
    over both tables; each alias's capabilities are short chips (*Chat*, *Streaming*) instead of a sentence, the full
    names kept for screen readers.
  - **Data API access:** the Data API address is a card with a copy button, as the Catalogue's gateway base URL, with
    the API reference and the Data API guide under it.
  - **Integrations:** the paragraph above the list is one line with a link to the integrations guide.
  - **Usage › Requests and costs:** *Group by* is a compact select beside the summary's heading, and *Look up a
    request* is a small form beside the *Requests* heading instead of a card at the end of the page.
- **Departments, routes and routing rules have addresses of their own** (layout audit step 9, Q1 A, rule 10):
  `/organisation/<department>`, `/routes/<name>` and `/routing-rules/<rule>` open that item, so it can be linked and
  survives a reload. A wide screen keeps the list beside the detail, and the address follows the choice. Where the page
  stacks (below 1 024 px) it shows the list alone, or the chosen item alone with its name as the page's title and a
  breadcrumb back to the list (Back returns to the list too); before, the whole list came first and the detail started
  screens further down. An address that names nothing (a deleted route) shows the list. The accessibility spec scans
  each of them at 390 px and checks their reflow.
- **Fixed: `init-deployment.sh` run again as yourself.** Its first run gives `certs/<service>` and `secrets/<service>`
  to the services' users (mode 700), so a later run as an ordinary user saw none of their files, tried to make new
  ones and failed on `openssl` (an upgrade into a new release directory hit it too, #143). It now runs itself again
  with `sudo` when it finds such a directory, and gives `deploy/.env`, its backup and the integration manifests back to
  whoever ran `sudo`, so `docker compose --env-file deploy/.env` works as before. Without `sudo` it says to run it as
  root.
- **`upgrade-to-0.12.sh` reads the installation** (#143, from Källa's thekim1/kalla#1101): it finds the old project by
  its Compose labels and the database at Postgres's mount, so a custom project name, a volume on a host directory or a
  direct bind mount upgrade too (data on a host directory is never copied); it refuses a missing or empty database;
  it copies the old release's certificates, secrets and integration files into the new `deploy/`, so the key pepper
  carries over when the release is unpacked beside the old one; and it prints its plan unless you pass `--apply`
  (`--yes` still skips the question). `deploy/upgrade/lib.sh` is Källa's upgrade library. `deploy-e2e.yml` upgrades a
  0.11.0 Compose installation both ways (`deploy/tests/compose-upgrade-odd.sh`).
- **Settings in sections, and address lists as chips** (layout audit step 8, Q6 A, rules 3 and 4): Settings groups its
  cards under *Network*, *Data*, *Prices* and *This console*, with a section menu at the top (a *Section* picker on a
  phone). *Proxy addresses* and a key's *Allowed client addresses* are chip inputs: type an address and press Enter (or
  a comma or space), paste a whole list at once, remove one with its ×; an entry that is not an address is marked.
- **Phone headers** (layout audit step 7, rule 10): on a phone a page's primary action spans the header and its
  secondary actions sit in a ⋯ beside it (*Test a request* on Routing rules, *Add from manifest* on Integrations);
  segmented controls scroll in one row instead of wrapping.
- **Summary tiles on Health & operations and PII incidents** (layout audit step 6, rules 8 to 10, Q4 A). *Health &
  operations* starts with four tiles (components, usage writer, providers degraded or down, version), each saying in
  text what needs attention; the component list folds under *Details* while all are healthy and otherwise lists only
  the ones that are not. *PII incidents* replaces nine big tiles with four (requests with PII, the most found
  category, blocked, redacted) and one compact table of every category and action, zeros grey. On a phone the tiles
  of these pages and the Overview are two by two.
- **Fixed: a live session whose provider dropped could be recorded as a success.** When the provider's connection
  broke, the gateway told the client (`provider_disconnected`) and closed it, but if the client answered that close
  before the gateway had noted the provider's failure, the session was recorded as *Success* rather than *Provider
  error* (`stream_interrupted`). The provider's failure now wins, whichever side finished first. Found as a flaky
  `RealtimeTests` test in CI; `RealtimeRelayTests` forces the order.
- **Usage: one row of filter chips for both tabs** (layout audit step 5, rule 2): the dashboard's segmented time range,
  date fields with *Apply* and seven labelled selects are gone; the chips of *Requests and costs* now sit above both
  tabs and are kept in the address, so the dashboard's view can be linked too and changing tabs keeps the filters. The
  period offers the last 24 hours, 7 days (the default for both tabs now; the request list used 30), 30 or 90 days, this
  month and a custom range. *Endpoint* is a dashboard chip only.
- **Providers & models: tabs and chips in the address** (layout audit step 4, rules 2 and 6): *Providers* and *Models*
  are tabs (`?tab=models`; an older `?show=models` link still opens Models), and each tab's search and filters are
  chips kept in the address (`/providers?tab=models&kind=Chat&q=gpt`) instead of labelled selects. The search and the
  status stay when you change tabs; the other filters belong to one tab.
- **The audit log filters by who** (layout audit step 3, Q5 A): *Type* and *Who* chips, kept in the address
  (`/audit?type=Team&actor=anna`), replace the *Entity type* select. *Who* matches part of the name or e-mail recorded
  with an entry, or its sign-in subject, ignoring case, and applies once the typing stops. `GET /api/audit` takes the
  new `actor` filter for it (at most 200 characters; [docs/admin-api.md](docs/admin-api.md)).
- **Keys, Budgets & alerts and Provider stability filter with chips kept in the address** (layout audit step 3, rule 2):
  Keys' search and a *Status* chip (`/keys?status=Revoked&q=chat`), Budgets' *Owner* chip (`?scope=Team`) and Provider
  stability's period (`?period=7d`) replace their segmented controls; the counts are in the chips' choices
  ("Revoked (2)"). `PeriodPicker` takes a page's own periods (`presets`, `defaultPeriod`; *Last 24 hours* and *Last 90
  days* are new labels), as Q3 of the audit recommended. The audit log's *Who* filter needs an admin API change and
  follows on its own.
- **Rare and destructive actions in drawers and rows are on a ⋯ menu** (layout audit step 2, rule 1): *Delete provider…*,
  *Delete model…* and *Delete budget…* in their drawers, *Revoke…* in a key's drawer, and *Open circuit…* / *Close
  circuit…* on each provider row of Health & operations, each behind its confirmation. `MenuButton` now opens inside the
  modal dialog it is in (a drawer), where a menu in the page would sit behind the dialog.
- **A long drawer scrolls by keyboard**: a drawer's body can take focus (with the focus ring), so a key's details, which
  have nothing focusable in them, can be scrolled with the arrow keys (WCAG 2.1.1). The accessibility spec's new scan of
  a drawer's ⋯ menu found it.
- **Colour only for what needs attention, and fields as wide as their answer** (layout audit step 1; rules 3, 5, 8 and
  9 in [docs/admin-ui.md](docs/admin-ui.md#layout-rules)):
  - The normal state is plain text, not a green badge: *Active* keys, teams and integrations, *Enabled* providers and
    models, *Healthy* components (without the "OK" under each). *Inactive*, *Disabled*, *Revoked* and the other states
    keep their badges.
  - Zeros and "never" are grey: *Never used*, a team's 0 keys, no failed usage writes, a budget with nothing spent.
  - Number fields are short in every drawer and dialog: rate limits, the provider timeout, the team budget, the output
    limit, context window and prices, the budget limit and alert levels.
  - Every Settings card is 680 px wide; *Provider stability* drops *Back to operations*, which its breadcrumb says.
- **The accessibility spec scans every page** (thekim1/fors#130 part D, as Källa's spec does): Integrations, Data API
  access, Provider stability and *Providers & models › Models* were not in its list. Every page is scanned with axe in the
  three themes at 1 280 and 390 px and checked for reflow at 320 px and 200 % text; the scans fail on a
  Content-Security-Policy violation; the reflow check reports every page that scrolls sideways, not only the first. A
  unit test (`router/a11yPages.spec.ts`) fails when a page is added to the router but not to the list. Källa's
  target-size fix (visually hidden controls are not targets, thekim1/kalla#1089) was taken in #131.
- **Pages say they are loading.** Usage (the dashboard, the summary and the request list), the Overview, Budgets &
  alerts and every Settings card showed an empty space, or "No open alerts", until their data arrived, which on a busy
  or slow connection looked like an empty page. They now show *Loading…* on their first load and keep what they show
  while a filter reloads it. The accessibility spec's scans of these pages now wait for their content, and also scan
  *Usage › Requests and costs*.
- Two things those scans then found: a filter with a long option (Usage dashboard, *Provider*) made the page scroll
  sideways at 320 px (`FilterSelect` now shrinks and cuts the text short), and the Settings disclosures (*Before you
  change this*) were 18 px high next to another control, under the 24 px target size (WCAG 2.5.8).
- **Fixed: a model could cost 0 until the gateway's next catalogue reload.** The gateway reads providers, models and
  prices in separate statements. When a model was added on a provider while a reload was reading them, Entity Framework
  put the prices on the wrong models, and the models after the new one had no price until the next reload: their
  requests were recorded at cost 0 and not counted against USD budgets. The reload now reads everything in one
  `REPEATABLE READ` transaction, so all its statements see the same state of the database. Found as a flaky
  `AudioTests` test in CI; `CatalogConsistencyTests` reproduces it. Off the request path; no configuration change.
- **The admin UI follows Källa's layout rules** (thekim1/fors#128, #130; [layout rules](docs/admin-ui.md#layout-rules)),
  so the two consoles look and behave alike. No API, migration or configuration change.
  - **One way to save:** Trusted proxies, Data retention and the organisation name save through a save bar (*n unsaved
    changes · Discard · Save changes*); leaving Settings, or closing any form drawer, with unsaved changes asks first. A
    retention run being followed and a logo upload no longer overwrite what is being typed.
  - **Rare and destructive actions on a ⋯ menu:** a routing rule's *Change owners* and *Delete*, a department's and a
    team's *Delete*, a route's *Delete*, an integration's *Delete*, a Data API key's *Revoke* or *Delete*.
  - **Filters as chips kept in the address** on *Usage › Requests and costs* and *PII incidents*: a period chip (last 7
    or 30 days, this month, custom) instead of two date fields, filters that apply as they change, *Clear filters*, the
    count at the end of the row. A link to the request list now carries `period=custom` with its dates, and the filters
    stay in the address (bookmarks of the old form still open, as the last 30 days when they have no `period`).
  - The Overview's figures are summary tiles, and the spend tile says in text when department budgets are over 80 %;
    *Provider stability* has a breadcrumb back to *Health & operations*; Settings cards are at most 680 px wide;
    sortable column headers are at least 24 px high.
  - From Källa's copies of the shared components: `TextField short`, no password-manager autofill on config fields,
    wrapping card headers and tabs at phone width, `CheckField hideLabel`, `DataTable rowTo`, `ConfirmDialog confirmName`.
  - **Checks:** the accessibility spec scans every page at 390 px in the three themes and the new menus, sheet, chips and
    save bar while open; the target-size check skips visually hidden controls.
- **A user menu from the side menu's user card** (#127): the card with your name now opens a menu with the theme switch
  (Light, Dark, Lumen; it was above the card, and missing on medium-wide screens), **Your access** (the roles,
  departments and teams of your sign-in, and whether each department came from the department claim or a member group)
  and **Sign out**. It is an APG menu button (arrow keys, Home, End, Esc returns focus to the card); on a phone, in the
  bottom menu, it opens as a sheet with a Close button. The shared `MenuButton` gains groups of choices
  (`menuitemradio`), `align="start"` and a button of its own content, which Källa's shell can follow. The theme's storage key (`fors-theme`) and the three themes are unchanged.

## 0.13.0 - 2026-11-23

Minor release: integrations can show the admin console's logo (feature `organisation-logo`), and the nginx example no
longer answers `502 Bad Gateway` after signing in. No migration, no configuration change. **Rolling update: yes** from
0.12.2; from 0.12.0 and 0.12.1 as for 0.12.2 (the first update recreates `postgres` once). From 0.11, upgrade straight
to 0.13.0 as for 0.12.2. A proxy of your own needs bigger header buffers
([upgrade guide](docs/upgrade-guide.md#0130-the-organisation-logo-for-integrations)).

- **Integrations can show the admin console's logo** (feature `organisation-logo`): Källa showed the organisation's name
  from `/v1/fors/context` but never its logo, because the logo was only on the admin console's own `/bff/branding/logo`.
  The Integration API now serves it at `GET /integration/v1/branding/logo` to any usable credential key of an active
  integration, without a scope (the console shows it to every visitor anyway), with its type and an `ETag` (`304` on
  `If-None-Match`), `404` when none is set. The gateway still never loads the logo; it only announces the feature. Added
  to `docs/openapi/integrations.json`. No configuration change.
- **The favicon is an "F"** in the console's green, in place of the "U" mark Källa's admin UI has too, so the two
  consoles' tabs can be told apart.
- **No more `502 Bad Gateway` after signing in to the admin console behind nginx**: coming back from the sign-in
  provider with an old session's cookies still in the browser (after an update, for example), the callback's
  `Set-Cookie` headers outgrew nginx's default 4 KB buffer, and nginx answered 502 ("upstream sent too big header")
  until the user cleared their cookies. `deploy/proxy/nginx.conf.example` now sets `proxy_buffer_size 32k;
  proxy_buffers 8 32k; proxy_busy_buffers_size 64k; large_client_header_buffers 4 32k;`, the runbook's Nginx Proxy
  Manager table has them for the admin UI host, and the Kubernetes Ingress example sets `proxy-buffer-size: 32k`.
  **Operators:** an existing `proxy/nginx.conf` (from `init-deployment.sh --proxy`), a Nginx Proxy Manager host or an
  Ingress of your own needs the same lines; reload the proxy.

## 0.12.2 - 2026-11-21

Patch release: the Compose forms rename the database roles from before the rename to Fors themselves, so a Portainer
stack from 0.11 upgrades with no SQL by hand; with four fixes. No migration. **Rolling update: yes** from 0.12.0 and
0.12.1; the first update recreates `postgres` once. From 0.11 as for 0.12.0, without its step 3. The bundled Keycloak:
re-run `init-keycloak.sh`, then `up --wait` ([upgrade guide](docs/upgrade-guide.md#0122-the-database-roles-renamed-by-the-stack)).

- **A rolling update no longer loses a POST now and then** (#106): when a slot's drain time was over, Kestrel's
  shutdown closed every connection that was not in a request, also a new one whose first request was still on its way
  from nginx. nginx cannot resend a request it has started passing on (the gateway's host passes bodies straight
  through), so that model call ended as a 502. A stopping service now closes new connections before their TLS handshake
  for one second after the drain (nginx retries those on the other slot, POST included) and answers the ones it had
  already accepted, then stops (only with a drain time, `Shutdown__DrainSeconds`, as `compose.rolling.yaml` and the
  Kubernetes manifests set). No configuration change; the first rolling update to this release still stops slots of the
  previous version.
- **The bundled Keycloak's realm import works after `init-keycloak.sh`, and `up --wait` reports its outcome** (#112):
  the script created `certs/keycloak-import` with mode 700, so the import job (user 65534) could not read its trust
  store and failed with `PKIX path building failed` after 120 seconds, and the realm was never created. The script
  now makes the directory readable (755; the trust store holds only the internal CA's certificate), also on a
  re-run. `up -d --build --wait` returned while the import was still running and never failed: it now waits for the
  import and fails when it fails, through a new `realm-imported` service that starts only after a successful import.
  The import no longer fails when the additions directory has no realm files. **Upgrade:** re-run
  `./deploy/keycloak/init-keycloak.sh` (it keeps every secret and setting), then
  `docker compose -f deploy/keycloak/compose.yaml --env-file deploy/keycloak/.env up -d --build --wait`.
- **The release bundle holds `docs/`** (#113): `fors-X.Y.Z.tar.gz` had only `deploy/`, `LICENSE` and `NOTICE`, while
  `init-deployment.sh`, `init-keycloak.sh`, the Compose files and the release notes send the operator to
  `docs/runbook.md`, `docs/keycloak.md`, `docs/identity-and-roles.md` and others. The bundle now carries the guides at
  the released version, and `build-release-bundle.sh` (run by the verify workflow too) fails when a bundled file names
  a `docs/` guide the bundle does not contain.
- **The setup callback limit counts each caller on its own with `Admin:AuditSourceAddress=None`** (#105): no address
  was resolved then, so every caller shared one count of 20 a minute and a stranger's forged callbacks could make the
  deployer's own test answer `429` while setup was open. The limit now uses the client address behind the trusted
  proxies whatever the setting keeps (the setting decides what is stored, not how the limit counts), and with
  `Truncated` it counts per full address instead of per /24 or /48. No configuration change.
- **The Compose forms rename the database roles themselves** (the upgrade from 0.11): a one-shot service `roles` in
  `compose.prod.yaml` and the Portainer stack renames the roles `ume_*` to `fors_*` as the Postgres superuser, over
  Postgres's Unix socket and with no network, before `migrations` runs (`roles: service_completed_successfully`). It
  ends their sessions first, and does nothing on a new installation or one already renamed. A Portainer stack from 0.11
  is upgraded by renaming its variables and updating the stack, with no SQL by hand; in a stack that also holds Källa,
  the gateway's migration service no longer holds up Källa's bootstrap. Postgres's socket directory is now the tmpfs
  volume `postgres-socket`, shared with `roles`. Kubernetes still renames the roles by hand. Upgrade guide: *0.12.2*.

## 0.12.1 - 2026-11-20

Patch release: a gateway upgraded from 0.11 reads its stored secrets again. No migration, no configuration change.
**Rolling update: yes** from 0.12.0; from 0.11 as for 0.12.0 ([upgrade guide](docs/upgrade-guide.md#0121-stored-secrets-readable-after-the-rename)).

- **A gateway upgraded from 0.11 reads its stored secrets again** (#116): 0.12.0 renamed the Data Protection
  application name and purposes, so the provider credentials and the sign-in client secret saved in the setup wizard no
  longer unprotected after an in-place upgrade. They keep their names from before the rename now (`Ume.LlmGateway`,
  `Ume.LlmGateway.ProviderCredential.v1`, …, in `StoredFormatNames`): format constants that nobody sees. Upgrade
  from 0.11 to this release directly, not through 0.12.0. A gateway that already runs 0.12.0 enters again, after
  this upgrade, the provider credentials and the sign-in client secret it saved under 0.12.0; what it saved under
  0.11 is readable again.

## 0.12.0 - 2026-11-20

The rename to Fors: the gateway is now **Fors** and the RAG platform Ume.Rag is **Källa**, every "ume" name becomes
"fors" (variables, headers, keys, the context path, database roles, Redis keys, metrics, images, the repository
thekim1/fors), and the licence is **Apache-2.0**. The old keys, headers, context path and model facts keep working
until 0.13. Migration `ForsRename`. **Rolling update: no.** `deploy/upgrade/upgrade-to-0.12.sh` upgrades a Compose
installation; Portainer and Kubernetes steps are in the [upgrade guide](docs/upgrade-guide.md#0120-the-rename-to-fors)
(thekim1/fors#114, #115).

- **The website has the admin console's mark:** the favicon and the header logo show the hub icon instead of a "U".
- **The gateway is now called Fors** (and the RAG platform Ume.Rag is now Källa, thekim1/ume-rag-platform#899). Every
  "ume" name changes: the projects and namespaces (`Fors.*`, `Fors.slnx`), the variables `UME_*` → `FORS_*`, the
  headers `x-ume-*` → `x-fors-*`, new keys `fors-sk-…` and `fors-dk-…`, `/v1/fors/context`, the model facts under
  `fors`, Redis `fors:`, the database roles `fors_*` (migration `ForsRename` renames the retention function), metrics
  `fors.gateway.*`, the images `ghcr.io/thekim1/fors/*`, the Compose project `fors-gateway`, the Portainer volumes
  `fors-certs` and `fors-secrets`, the Kubernetes objects `fors-*`, and the repository and website
  (thekim1/fors, <https://thekim1.github.io/fors/>). **Until 0.13** old keys stay valid, `x-ume-*` request headers
  are read, answers carry every header under both names, `/v1/ume/context` answers, `GET /v1/models` copies the facts
  under `ume`, a stream asked with `x-ume-stream-cost` ends with `: ume-cost-usd=`, and configuration documents may
  name `UME_PROVIDER_*`. The defaults of the OIDC client (`fors-admin`) and the Data API audience (`fors-data-api`)
  change. The bundled Keycloak's realm and clients are variables, so an existing one keeps realm `ume`. **Rolling
  update: no.** `deploy/upgrade/upgrade-to-0.12.sh` upgrades a Compose installation; Portainer and Kubernetes steps are
  in the [upgrade guide](docs/upgrade-guide.md#0120-the-rename-to-fors).
- **Licence: Apache-2.0** instead of EUPL-1.2, copyright Kim Vallén and Nichlas Löfdahl. Releases up to 0.11.0 stay
  available under EUPL-1.2.
- **A key created just after a failed lookup is found at once.** A finished key lookup stayed shared until it was
  removed, so a lookup that started in that moment got the earlier answer (for example "unknown" for a new key) until
  the key cache expired. Only a running lookup is shared now (found by CI on thekim1/fors#114).
- **The default owner code of a manifest drops accents:** å, ä and ö count as a, a and o, so a name such as
  `Ålesund.Rag` gets the code `alesund-rag` (0.11 made `lesund-rag`). The preset `kalla.json` names its integration
  `Kalla`; rename an existing `Ume.Rag` integration to `Kalla` before provisioning from it.
- **The admin UI shows its own font.** `@fontsource-variable/geist` registers the families `Geist Variable` and
  `Geist Mono Variable`, but the tokens and the Tailwind config asked for `Geist` and `Geist Mono`, so a machine without
  Geist installed got the fallback (Segoe UI, DejaVu). Both now name the bundled families first (found by
  thekim1/ume-rag-platform#869).

## 0.11.0 - 2026-11-16

Setup mode: the admin console's sign-in can be set in a browser wizard with a setup code and a test sign-in instead of
the deployment's variables; `UME_DOMAIN` names the Portainer stack's hosts; `/v1/ume/context` names the sign-in
provider; an integration manifest may leave out the owner, and an integration moves to another team with its credential
keys. Migrations `SignInSettings` and `SetupMode`. **Rolling update: yes.** **Changed behaviour** for
`PUT /api/integrations/{id}`. Existing deployments set `UME_OIDC_AUTHORITY` and change nothing: see the
[upgrade guide](docs/upgrade-guide.md#0110-setup-mode-and-integration-manifests-without-an-owner) (thekim1/llmgateway#98, #99, #100, #101).

- **`UME_DOMAIN` names the hosts** (thekim1/llmgateway#98, requested by the Ume.Rag platform). In
  `compose.portainer.yaml`, `UME_GATEWAY_HOST` defaults to `llm.<UME_DOMAIN>`, `UME_ADMIN_HOST` to
  `llm-admin.<UME_DOMAIN>` and `UME_GATEWAY_PUBLIC_URL` to `https://<gateway host>`; each variable still overrides its
  default. A stack that sets `UME_GATEWAY_HOST` works as before without `UME_DOMAIN`, and no longer has to set
  `UME_GATEWAY_PUBLIC_URL` when the gateway is on port 443. `init-deployment.sh` takes `--domain` the same way.
- **`/v1/ume/context` names the sign-in provider** (thekim1/llmgateway#99, requested by the Ume.Rag platform).
  `gateway.oidc_authority` is the new optional `Gateway:OidcAuthority` (feature `oidc-authority`; `null` when not set):
  the address of the provider the admin console signs in through, so a platform that uses the same provider keeps no
  copy. The Compose files and the Portainer stack set it from `UME_OIDC_AUTHORITY`. Contract:
  `docs/openapi/integrations.json` (an addition).
- **Sign-in values can be stored in the database** (thekim1/llmgateway#100, first step of setup mode). The admin
  console's authority, client id, client secret, claim names and extra scopes each come from the deployment's `Oidc:*`
  (an empty value counts as unset), else from the new table `SignInSettings`, else the defaults; `GET
  /api/settings/sign-in` (gateway admins) shows every value with its source and of the client secret only whether it is
  set and when. A stored secret is encrypted with Data Protection under a purpose of its own; one the key ring cannot read
  is reported as `unreadable` and makes sign-in not configured. Nothing writes the table yet (setup mode will); the role
  groups stay deployment values. The admin API now builds its OpenID Connect options from these values and rebuilds them
  at the next sign-in when they change, in the database or the configuration, on every instance without a restart. It
  starts without an authority: `/bff/user` then reports `signIn.configured: false` and `/bff/login` answers `409`
  `sign_in_not_configured`; a set `Oidc:Authority` that is not an absolute https URL (http in Development) stops the start.
  Every challenge outside `/api` is now sent to `/bff/login`. A sign-in callback that cannot be completed redirects to
  `/?signin=failed` instead of failing with 500, with the new security event `admin.signin.failed` (2007).
  `/v1/ume/context`'s `gateway.oidc_authority` falls back to the stored authority when `Gateway:OidcAuthority` is empty;
  the gateway's database role may read only that column of `SignInSettings`. Migration `SignInSettings`; `app-roles.sql`
  creates the row and grants the roles. Existing deployments, which set `Oidc:*`, sign in as before.
- **The sign-in paths are bounded for anonymous callers** (thekim1/llmgateway#100, review of #103). The sign-in start,
  the callback and the sign-out read the sign-in values at most once every 2 seconds per instance (requests arriving
  together share one read), instead of once per request. A callback with a setup test's state answers 404 without a
  read while setup is closed, and is limited to 20 a minute per client address while it is open (429). Completing
  setup also compares the claim mapping the test ran with (claim names, role groups) with the one in force
  (`values_changed`). On Kubernetes, a deployment that declares `Oidc__Authority` sets `Gateway__OidcAuthority` too.
- **Setup mode in the admin API** (thekim1/llmgateway#100, second step; the wizard's pages follow). The admin console's
  sign-in can be set in a browser wizard under `/bff/setup` ([admin-api.md](docs/admin-api.md#setup-mode-bffsetup),
  [identity and roles](docs/identity-and-roles.md#setup-mode)): a setup code printed on the admin API's standard output
  (never through the logger) gives a 30-minute setup session; `POST /bff/setup/test` runs a real sign-in at the candidate
  provider with the candidate client in the same browser; `POST /bff/setup/complete` saves the values only after a passed
  test, with exactly those values, by a person who comes out as `gateway-admin`, and closes setup. Setup is an explicit
  state (migration `SetupMode`: setup columns on `SignInSettings`, which the migration now creates, and the tables
  `SetupSessions` and `SetupTests`), open only before its first completion and after a re-open (`Setup:Reopen`, consumed when
  setup opens), for one hour; a fault never opens it. **A deployment that sets `Oidc:Authority` counts as completed**: it
  never prints a code and `/bff/setup` answers 404, so existing deployments are unchanged and need no new setting. Setup mode
  needs the new optional setup secret (`Setup:Secret`, a generated file or variable of at least 32 characters). Wrong codes
  are throttled (20 a minute per instance), never counted towards a lock, and the right code is never refused. A stored or deployment client secret is sent only to
  the provider it belongs to. `/bff/user` gains `setup.open`; `GET /api/settings/sign-in` gains `locked` per value. New
  security events `admin.setup.opened`, `admin.setup.code_refused`, `admin.setup.session`, `admin.setup.test` and
  `admin.setup.completed` (2008–2012). `app-roles.sql` grants the admin role the new columns and tables; the gateway role
  reads none of them. The AppHost's `Setup:Try` opens setup locally ([local development](docs/local-development.md#trying-setup-mode)).
- **The setup wizard in the admin console** (thekim1/llmgateway#100, third step). `/setup` opens without a session,
  outside the menu ([admin UI](docs/admin-ui.md#setup-wizard)): the setup code (with where to find it, and the attempt
  limit's countdown), the redirect URIs to register at the provider (with copy buttons) and who can save, the sign-in values
  (a value the deployment sets is read-only, each says where it comes from; the client secret is write-only: keep the stored
  one, a public client, or type a new one, with an optional expiry date), the test sign-in in a window of its own (a link
  when pop-ups are blocked; it ends on `/setup?test=done`, which tells the wizard and closes), its result (who signed in,
  roles, groups, and whether they are a gateway admin, with what to change if not) and Save, offered only for a passed
  test by a gateway admin with the values unchanged since. The code and a typed secret live only in the page's memory.
  The sign-in page offers the wizard while setup is open, says how to set sign-in up instead of offering a sign-in that
  would be refused, and explains `/?signin=failed`. **Settings › Sign-in** shows the values with their sources, read only.
  The API client reads `Retry-After` and keeps a setup session's 401 apart from the admin session.
- **Deployment: setup mode in every deploy form** (thekim1/llmgateway#100). `UME_OIDC_AUTHORITY` is optional in
  `compose.prod.yaml`, `compose.hardening.yaml` and the Portainer stack, and `Oidc__Authority` in the Kubernetes example:
  set, the sign-in is declared and setup never opens; unset, a new deployment starts for the wizard. A new Portainer stack
  needs only `UME_DOMAIN` (the release asset pins the images), and its bootstrap's last line names the wizard's address
  or says sign-in is declared. The Portainer bootstrap and `init-deployment.sh` generate the admin API's setup secret
  (`Setup__Secret`) once; `create-secrets.sh` carries it to Kubernetes. The new optional `UME_SETUP_REOPEN`
  (`Setup__Reopen`) re-opens setup. `init-deployment.sh` no longer requires `--oidc-authority` (an interactive first run
  asks once), keeps the authority, the client id and `UME_SETUP_REOPEN` from `deploy/.env` on a re-run, refuses
  `--oidc-client-secret-file` without the authority, and its closing notes say where the setup code is; `deploy.sh` says
  when setup mode is open. A deployment client
  secret is written only with the authority (`deployment_secret_without_authority`). The client id and claim names are
  passed only when set, so they no longer lock the wizard's fields; the code's defaults are the old files' defaults, and
  the old `email` default of `UME_OIDC_EXTRA_SCOPE` is requested anyway. The Data API's token issuer stays
  `UME_DATA_AUTHORITY`, else `UME_OIDC_AUTHORITY`, never the wizard's. The Portainer stack no longer puts a
  required-variable form inside a default (`UME_GATEWAY_HOST`, `Gateway__BaseUrl`), which some Compose versions evaluated
  even with the outer variable set. CI renders every Compose file with and without the authority and runs the bootstrap
  and `init-deployment.sh` twice (`deploy/tests/setup-mode-deploy.sh`); *Deploy end to end* boots a new Portainer stack
  into setup mode (`deploy/tests/setup-mode-boot.sh`); the release smoke test checks that a declared deployment prints no
  code. **Existing deployments change nothing:** they set the authority, so setup counts as completed at the first start.
  Step by step per deploy form: [upgrade guide](docs/upgrade-guide.md#0110-setup-mode-and-integration-manifests-without-an-owner).
- **An integration manifest may leave out the owner, and an integration can move to another team with its credential
  keys** (thekim1/llmgateway#101). No migration. **Rolling update: yes.** **Changed behaviour** for `PUT /api/integrations/{id}`.
  `integration.owner` is optional (schema version 1, an addition): a new integration from a manifest without one gets a
  default owner made from its name, a team and a department coded like `my-platform` (lower case, letters and digits, `-`
  between) and named after the integration; an existing team with that code is used. The import result has a new
  `defaultOwner` field, and a warning (logged by the migration service, shown in the admin console's preview) names the
  team and says a gateway admin can move it. For an existing integration a manifest without an owner compares nothing.
  Changing an integration's owner team no longer answers 409 while it has credential keys: its credential keys that are
  not revoked (a rotated key in its grace period included) move to the new team in the same transaction, each audited;
  revoked and assigned keys stay, recorded usage keeps its team and department, and the previous team keeps the current
  period's spend while the new one counts from the move. A move to an inactive team, or to a team in an inactive
  department, is refused (400): the gateway refuses such a team's keys. The Ume.Rag preset no longer declares an owner, so
  it can be imported unedited. See [docs/integrations.md](docs/integrations.md#moving-an-integration-to-another-team).

## 0.10.3 - 2026-11-15

Patch release: preset data only, no code change. No migration. **Rolling update: yes.**

- **Ume.Rag preset:** `rag-api` and `rag-admin` allow only `OnPrem` and `Eu`, as `rag-worker` already did, so a key
  made from the preset can't let a Ume.Rag assistant answer at `External` (thekim1/llmgateway#95). Keys already created
  are not changed: set their residencies in the admin console.

## 0.10.2 - 2026-11-15

Integrations: the organisation's name and the Integration API's address in the context, and integrations provisioned
from a manifest, on deploy or from a preset in the admin console (ADR 022). No migration. **Rolling update: yes.**
Requested by the Ume.Rag platform (thekim1/llmgateway#87, #88, #89, #90).

**Deployment.** The migration service mounts a manifests directory and a secrets directory (Compose:
`UME_INTEGRATION_MANIFESTS_DIR`, `UME_INTEGRATION_SECRETS_DIR`, created by `init-deployment.sh`; Portainer: the variable
`UME_INTEGRATION_MANIFEST` and the volume `integration-secrets`, prepared by the bootstrap). The gateway gets
`UME_INTEGRATION_API_URL` (`Gateway__IntegrationApiUrl`). Empty, nothing is provisioned. See the upgrade guide.

**`/v1/ume/context` names the organisation and the Integration API.** `gateway.organisation_name` is the organisation's
name from the admin console's branding (`null` when empty; feature `organisation-name`), so a platform no longer keeps a
copy. `gateway.integration_api_url` is the new optional `Gateway:IntegrationApiUrl` (`UME_INTEGRATION_API_URL` in
Compose; feature `integration-api-url`), so a platform finds the Integration API from the gateway address it already
has. The Integration API itself stays on the admin API (ADR 021). The gateway's database role may now read
`Branding.OrganisationName` (that column only, never the logo); changing the name publishes a `Config` invalidation so
running gateways pick it up. Contract: `docs/openapi/integrations.json` (additions only).

**Integrations can be provisioned from a manifest** (ADR 022, [docs/integrations.md](docs/integrations.md#provisioning-from-a-manifest)).
The migration service applies the JSON manifests in `Provisioning:Manifests` on every deploy: it creates the owner team
(and department), the integration and its credential keys where they do not exist, audited with the actor
`manifest:<file>`, and writes each key's secret to `Provisioning:SecretsPath/<integration>/<key>` for the platform's
bootstrap. Create-only: an existing key is never changed or re-issued and a revoked one is not created again;
differences from the file are logged. A missing secret file is written again from the stored secret (audited as a
reveal). Off unless configured.

**Add an integration from a manifest in the admin console** (thekim1/llmgateway#88). *Integrations → Add from
manifest*: paste a manifest or start from a preset, preview, create; all new keys' secrets are shown together once.
New endpoints `GET /api/integrations/presets`, `POST /api/integrations/import/preview` and `POST /api/integrations/import`
(gateway admins). Presets are manifest files in `Admin:IntegrationPresetsPath` (default `integration-presets` next to
the admin API, shipped from `deploy/integration-presets`, which holds `ume-rag.json`, owned by that platform). The organisation, key and integration audit snapshots moved to
`Ume.LlmGateway.Infrastructure.Auditing` so the migration service writes the same entries as the admin API.

## 0.10.1 - 2026-11-12

Fix. No migration. **Rolling update: yes.** **Changed behaviour** for integrations (thekim1/ume-rag-platform#580).

**Acting as a revoked or expired assigned key answers `403`.** A request from a credential key with
`x-ume-on-behalf-of` naming an expired assigned key answered `401 key_expired`, and one naming a revoked assigned key
answered `403 delegation_not_allowed`. Both now answer `403` with `key_expired` or `key_revoked`, as
[docs/integrations.md](docs/integrations.md) and the contract say: the credential key authenticated, so a `401` wrongly
said that its own key failed. Security event 1006 now logs a revoked key with the reason `key_revoked` instead of
`key_not_assigned`. For an expired key the code is unchanged, only the status. The key cache of a credential
key also holds the ids of its integration's revoked assigned keys (one more query when the entry is loaded, none per request).

## 0.10.0 - 2026-11-12

Integrations: a platform such as a RAG system connects to the gateway as one object, runs each chatbot on a gateway key
of the department that owns it, reads its settings, cost and budgets from the gateway, and no longer needs the Data API
(ADR 020, 021; [docs/integrations.md](docs/integrations.md), contract [docs/openapi/integrations.json](docs/openapi/integrations.json)).
Department member groups. Three migrations (`Integrations`, `UsageRunMetadata`, `DepartmentMemberGroups`, all
additive). **Rolling update: yes.** **Changed behaviour** for a credential key that has a residency list (see the
upgrade guide).

**Deployment.** The Compose files pass `UME_ADMIN_PUBLIC_URL` (gateway `Gateway__AdminUrl`, written by
`init-deployment.sh`) and `UME_INTEGRATION_REQUESTS_PER_MINUTE` (admin API `Admin__IntegrationRequestsPerMinute`);
the Kubernetes example lists both. `Gateway:AdminUrl` may be empty (an empty value stopped the gateway from starting).

**Department member groups.** A department can list the identity provider groups whose members belong to it
(*Organisation › Edit department*, gateway admins; `memberGroups` on the admin API, audited). A user whose group claim
holds one of them gets the department's scope at admin sign-in, as if the `departmentCodes` claim had listed its
cost-centre code: compared ignoring case, active departments only, never a role, and only from the token (no group
claim, as Entra ID sends above its limit, adds nothing). `/bff/user` shows where each code came from
(`departmentSources`). Platforms read the same groups: `member_groups` on each department of `/v1/ume/context` for a
credential key with the scope `organisation.read` (feature `member-groups`, in
[docs/openapi/integrations.json](docs/openapi/integrations.json)), and `memberGroups` on the Data API's
`/v1/catalog/departments` (`/v1/catalog/teams` now carries `code`). Migration `DepartmentMemberGroups` (additive,
safe for a rolling update). See [identity and roles](docs/identity-and-roles.md#department-scope).

**Integrations: the credential key bounds residencies, the whole organisation in the context, the contract as
OpenAPI** (after the RAG platform's review, thekim1/ume-rag-platform#580). A request made as an assigned key
(`x-ume-on-behalf-of`) now reaches only the residencies **both** keys allow: the credential key's residencies are an
upper bound (a key without a list allows all; its model list still does not apply). Two keys with no residency in
common: `403 delegation_not_allowed`, security event 1006 with the reason `no_common_residency`. **Changed
behaviour** for a credential key that has a residency list: check that list before upgrading. The bound is applied
when the key cache loads, so the request path is unchanged. `/v1/ume/context`: the key's `allowed_residencies`,
`usable` on each assigned key, the features `credential-residencies` and `organisation`, and, for a credential key
with the new scope `organisation.read`, every department and team instead of only those of the integration's keys
(creating or deleting a department or team now drops the key cache). The integration contract is published as
[docs/openapi/integrations.json](docs/openapi/integrations.json) and tested against the real answers. Admin UI: the
key form explains that a chatbot key needs every model the platform uses for one question (embedding and rerank
included) and enough requests per minute for them, and that a credential key's residencies are an upper bound. No
migration.

**Integrations, phase 3: the Integration API.** `/integration/v1` on the admin API, for a platform's own services: a
credential key holding the scope `usage.read` reads `GET /integration/v1/usage` (requests, tokens and cost of the
integration's keys per Stockholm day or month, by key, model and step, with the monthly totals before the retention
boundary, and per run with `runId`) and `GET /integration/v1/budgets?keyId=` (the budgets the gateway applies to one of
its keys, with what each used this period). Any other key gets 401, a key without the scope 403, another integration's
key 404; a signed-in session cannot use it. Its own rate limit per key, `Admin:IntegrationRequestsPerMinute` (default
60); every read is security event 2006 with the actor `integration:<name>`. No migration.

**Integrations, phase 2: a key per chatbot in use.** An integration's credential key sends `x-ume-on-behalf-of:
<assigned key id>` and the request is made as that key: its models, residencies, PII and content guard policy, limits,
request policy, routing rules, budgets and usage record, so each chatbot is charged to and stopped by its own
department's key (the credential key's own lists do not apply; `x-ume-max-residency` is required when either key
requires it). The answer echoes the header. A key that is not a credential key, or a key not assigned to its
integration, is refused with `403 delegation_not_allowed` and security event 1006 `gateway.delegation.refused`; a
disabled, expired or revoked assigned key with its ordinary error. `/v1/models` and `/v1/ume/context` with the header
answer for the assigned key. **Run metadata:** `x-ume-run-id` and `x-ume-step` (opaque, at most 100 characters) are
stored on the usage record. **Cost of streamed answers:** with `x-ume-stream-cost: 1` a streamed answer ends with the SSE
comment `: ume-cost-usd=…`, before `[DONE]`, equal to the usage record's cost. New usage record columns `ViaKeyId`,
`RunId`, `Step` (migration `UsageRunMetadata`, nullable, no table rewrite), on the Data API's `usage/records` and the
admin request list; `catalog/keys` gains `integrationId` and `integrationRole`. A request through a credential key
updates both keys' last use. No change to the request path's Postgres statements, Redis commands or allocations
(benchmark `check`).

Integrations, phase 1 ([docs/integrations.md](docs/integrations.md), ADR 020 and 021): a platform that serves several
departments, such as a RAG platform, connects as one object, each of its chatbots gets a gateway key of its own owned by
the department that pays for it, and the platform reads its settings from the gateway instead of the Data API. One
migration (`Integrations`: one new table, four new columns). **Rolling update: yes.**

**Integrations.** Gateway admins create integrations under *Access › Integrations* (name, owner team, active) and their
**credential keys**, what the platform's services sign in with, in the owner team. Department and team admins create
**assigned keys** for their own chatbots and knowledge bases (*Used through* on the key form) and set their models,
residencies, PII policy, limits and budgets as for any key. An assigned key has no secret (`secret: null`, nothing to
reveal or rotate) and is refused when presented directly (`403 integration_only`); deactivating an integration refuses
all its keys. Acting as an assigned key (`x-ume-on-behalf-of`) comes in phase 2. Admin API: `/api/integrations`; keys
gain `integrationId`, `integrationName`, `integrationRole` and `integrationScopes`. New security event reasons
`integration_only` and `integration_inactive`.

**Settings from the gateway.** `GET /v1/ume/context` tells a key what it is: for a credential key its integration, the
assigned keys with their settings (status, models, residencies, PII and content guard policy, limits, output cap, whether
a system prompt is set; never a secret), and their teams and departments. `GET /v1/models` gains each model's context
window, output limit, features and current price, and reports a model's own residency (it reported the provider's).
Both answer with an `ETag` and `304` while nothing changed. New `Gateway:AdminUrl` (optional) is handed out as
`admin_url`. Models get an **output limit** (`maxOutputTokens`), set in the model drawer, exported with the
configuration and filled from models.dev when empty.

**Security updates.** .NET 10.0.15: the service images are built on `aspnet:10.0.15-noble-chiseled-extra`
(CVE-2026-114146, CVE-2026-114147, CVE-2026-114149 in the ASP.NET Core runtime) and the ASP.NET Core, EF Core and
Extensions packages are 10.0.15. Aspire 13.6.5 (CVE-2026-120006, elevation of privilege in Aspire.Hosting; the AppHost
only) and Microsoft.AspNetCore.WebUtilities 2.3.14 in the gateway tests (CVE-2026-118750, via WireMock.Net).

**Performance.** The request path is unchanged in Postgres statements, Redis commands and allocations (benchmark
`check`); a credential key's cold load adds one query for its assigned keys.

## 0.9.2 - 2026-11-07

Admin console branding, Keycloak groups shared with other systems (Ume.Rag), the Data API behind the reverse proxy and
optional Kubernetes NetworkPolicies. One migration (`Branding`, one new table). **Rolling update: yes.** Raise the
reverse proxy's body limit to 52 MB (see the upgrade guide).

**Branding for the admin console.** Gateway admins set the organisation name and logo shown at the top of the menu, in the
phone header and on the sign-in page under *Settings > Branding* (default: *Umeå kommun* and the built-in icon), so an
organisation other than Umeå kommun can run the gateway under its own name. Logos: PNG, JPEG, WebP or SVG up to 256 KB,
type detected from the content, SVG without scripts; served by the anonymous `GET /bff/branding` and
`GET /bff/branding/logo` from a 30-second cache. New migration `Branding` (one table, one row; only the admin API's role
may read and update it, the gateway never loads it). **Docs:** "POC" is gone from the README, the handover and the
documentation; the CI workflow is now called *Verify*. **Copyright:** Kim Vallén, Nichlas Löfdahl and Umeå kommun are named
as authors and copyright holders in the assembly and container metadata (`Authors`, `Copyright`), the website footer and a
new `NOTICE` file; the release bundle now carries `LICENSE` and `NOTICE`.

**Keycloak groups shared with other systems.** The Keycloak project's `ume-admin` client (and the development realm) now
puts the user's group names in the ID token's `groups` claim, as Ume.Rag's clients do, so `UME_OIDC_GROUPS_*` also works
with Keycloak and LDAP-federated groups. A Keycloak group with realm-role mappings for several systems (for example
`gateway-admin` and `rag-platform-admin`) sets a person up for all of them; the end-to-end test checks that each system
still gets only its own roles. The admin API now drops the group claims after deriving roles and team codes, so users in
many groups no longer enlarge the session cookie.

**Deployment: proxy, Data API, NetworkPolicies (#75).** **Fix:** image edits between 32 and 50 MB were refused with 413 at
the proxy; the nginx example, the Nginx Proxy Manager settings and the Kubernetes Ingress now allow 52 MB.
`init-deployment.sh --proxy --data-host <name>` adds a Data API server block to `proxy/nginx.conf` (a third host name,
refused when it equals the gateway's or admin UI's), and warns that port 10443 is bound to `0.0.0.0` without it;
`deploy/kubernetes/example/ingress-dataapi.yaml` does the same on Kubernetes. New optional component
`deploy/kubernetes/components/networkpolicies`: default deny for the stack's pods, then DNS, the Ingress controller to the
apps, the admin API to the gateway, the apps to Postgres and Redis, and outbound 443 (rendered in CI; not run with an
enforcing CNI in this repository). **Docs:** every port bound to `0.0.0.0` in proxy mode is listed, `dev/keycloak` is
told apart from the production Keycloak project, on-prem live-audio servers need `https://`, and the admin API and Data
API reach the outside through `edge`. The Keycloak end-to-end test now waits for the `keycloak` database instead of an
init-time Postgres server that already reports ready. The benchmarks page no longer links the platform comparison slides.

## 0.9.1 - 2026-11-06

Rerankers on Azure AI Foundry and a residency per model, plus a fix for rerank usage. One migration
(`DeploymentResidencyAndAddress`, four nullable model columns). **Rolling update: yes** (see the upgrade guide before
setting a model's own residency).

**Rerankers on Azure AI Foundry, and a residency per model (#72, ADR 019).** A reranker deployed on Azure AI Foundry
(first use: `Cohere-rerank-v5-fast`) is added under the existing Foundry provider and called through `POST /v1/rerank`,
with the provider's credential, health, circuit and usage: no second OpenAI-compatible provider any more. The gateway
calls it at `https://<resource>.services.ai.azure.com/providers/<publisher>/v2/rerank`, the publisher coming from the
model (discovery fills it from the deployment's `modelPublisher`); a model's **Request address** (on the provider's
resource only) and **Request authentication** override it. Every model now has an optional **Residency** of its own
(null = the provider's): routing, keys' residencies, the PII on-prem restriction, the residency ceiling, `/v1/models`,
`x-ume-residency`, token quotas per residency, the key holders' catalogue and the Data API's usage aggregate (and its
model catalogue, new field `residency`) use it, so one Foundry resource with global, data zone and regional
deployments needs one provider. Discovery suggests the kind *Rerank* (name or capabilities), the publisher and the
residency (from the deployment type: global External, data zone the resource's zone, regional the provider's); the
admin confirms them in the model drawer. A new reranker, publisher or location is configuration, not a release. The
admin API's `Model` gains `residencyOverride`, `publisher`, `requestBaseUrl`, `requestAuthMode` and `rerankBaseUrl`
(`residency` is now the one in effect); the configuration document and the audit log carry the new fields. **Fix:** a
rerank answer without token counts (Cohere's `meta.billed_units.search_units`) was recorded as 0 tokens and $0; it is
now charged by the request-size estimate, as documented. Migration `DeploymentResidencyAndAddress` adds four nullable
model columns. **Rolling update: yes**, but set a model's own residency only after every gateway and admin API instance
runs this version (see the upgrade guide).

## 0.9.0 - 2026-11-06

A residency ceiling per request, an optional reranking endpoint, an optional Keycloak project, the EUPL-1.2 licence and
a fix for embeddings batches. One migration (`KeyResidencyCeiling`, a new key column with a default). **Rolling update:
yes** (see the upgrade guide before turning on *Require residency header* or adding Rerank models). The release bundle
now includes `deploy/keycloak`.

**Optional Keycloak project (`deploy/keycloak`, `docs/keycloak.md`).** For organisations without an OIDC provider of
their own: Keycloak 26.8.1 in production mode (optimized build, fixed hostname, TLS, `http-max-queued-requests`,
read-only file system) as a Compose project of its own on the gateway host, with database `keycloak` (role
`ume_keycloak`) in the gateway's Postgres. `init-keycloak.sh` issues its certificate from the gateway's CA and creates
its secrets. Realm `ume` comes from realm files applied by keycloak-config-cli on every start: the gateway's
(`realm/10-gateway.json`: client `ume-admin` with *full scope* off, the gateway's roles, password policy, brute-force
protection, the user profile with `departmentCodes`/`teamCodes`, no test users, no OTP requirement) and other systems'
files in `additions/`; the import adds and updates, never deletes. Brokering Entra ID, AD FS or AD is documented; a
brokered sign-in is tested with a stand-in provider. `Backup-Database.ps1` and `Restore-Database.ps1` take
`-Database keycloak` (its own archive). `init.sql` and `pg_hba.conf` know the optional role and database;
`add-keycloak-database.sql` adds them to an existing installation. New end-to-end test `deploy/tests/keycloak-e2e.sh`.
Nothing changes for installations that do not use it. **Rolling update: yes.**

**Licence: EUPL-1.2.** The repository now has a `LICENSE` (the European Union Public Licence v. 1.2, the SPDX text
unchanged) and a *Licence* section in the README: copyright Kim Vallén, Nichlas Löfdahl and Umeå kommun.

**Optional reranking endpoint: `POST /v1/rerank`.** Cohere-compatible (`query` and `documents` in, `results[]` with
`index` and `relevance_score` out), passed through unchanged to an OpenAI-compatible provider whose new **Rerank**
capability is ticked, for models of the new kind **Rerank**: Berget AI (`BAAI/bge-reranker-v2-m3`, Sweden), vLLM,
Infinity, Cohere or Jina. Nothing changes until such a provider is added. Usage is read from `usage` or Cohere's
`meta.billed_units`; the context window is not checked for it; request policies cannot replace `query` or `documents`.
Discovery recognises reranker names; the fake LLM and the dev seed have a reranker (`ume/rerank`). **Rolling update:
yes**, but add Rerank models only after every gateway and admin API instance runs this version (an older one cannot
read the new model kind).

**Fake LLM: real-sized embeddings (development only).** The fake provider takes the OpenAI `dimensions` parameter
(1–4 096) or a model name ending in `-<n>` (`fake-embed-1024`) and then returns L2-normalised vectors in which similar
texts are close (feature hashing of words and character trigrams), and `encoding_format: "base64"`. Without either it
returns the same 8 values as before. New tests pin that function tools, tool choices, assistant tool calls and tool
results pass through an OpenAI-compatible provider and the Responses API unchanged and in order, in requests and in
JSON and streamed answers, and that `dimensions` and `encoding_format` reach the provider unchanged. No gateway change.

**Residency ceiling per request (ADR 018).** A request can lower the residencies it may reach with
`x-ume-max-residency: OnPrem | Eu | External` (case-insensitive); it never widens the key's. The ceiling is intersected
with the key's residencies and the PII on-prem restriction after routing rules and fallback lists, and before routing
where the budget is reserved with the rate limit, so no rule, fallback, retry or token quota goes above it. No target
within it configured: `403 max_residency_not_met`; targets within it disabled or drained: `503 no_eligible_provider`
with `Retry-After`. A malformed, empty or repeated value is `400 invalid_request`. Applies to every endpoint that reaches
a provider, live sessions and `GET /v1/models` included. New key setting *Require residency header*
(`requireMaxResidency`, migration `KeyResidencyCeiling`, copied on rotation): requests without the header are refused.
`x-ume-residency` is now documented. No allocation and no round trip is added; clients that send no header see no
change. **Rolling update: yes** (see the upgrade guide before turning the key setting on).

**Fix: an embeddings batch was compared with the context window as a whole.** The gateway estimated the whole request
(body size / 4) and refused it with 400 `context_length_exceeded` when that exceeded the model's context window, but
the window limits each input of an embeddings batch, not the batch: 64 chunks of 500 tokens were refused by a model
with an 8 192-token window. `/v1/embeddings` now compares the longest input (strings at about 4 bytes per token, token
arrays counted exactly); the budget estimate is still the whole batch. No allocation is added. **Rolling update: yes.**

## 0.8.9 - 2026-11-03

A gateway memory fix (it used 1-1.7 GB under load), one Redis round trip fewer per request, a batching window for
the usage writer, and performance measurements. No migration, no deploy file change. **Rolling update: yes.**

**Usage writer batches records for 50 ms (`Gateway:UsageBatchWindowMs`).** The writer used to write as soon as a record arrived, so an instance with little traffic (one of several) wrote a transaction of several statements for a handful of records. It now lets records collect for 50 ms first (0 restores the old behaviour, range 0–5000; skipped when a full batch is already queued). With three instances Postgres was busy 0.30 instead of 0.57 of its thread and the gateway used 7 % less CPU per message. Usage appears in the admin UI up to 50 ms later. Details in `docs/performance.md`.

**Performance regression guard (performance plan item 5).** New `check` command in the benchmark project
(`dotnet run -c Release --project benchmarks/Ume.LlmGateway.Benchmarks -- check`, about a minute, needs Docker). It measures
allocations, Postgres statements and Redis commands per request in five scenarios and fails when allocations grow by
more than 20 % or a request makes another Postgres statement or Redis call than `regression-baseline.json`. It is a step
before tagging a release (`docs/runbook.md`), not a job on every pull request. `check --update` rewrites the baseline.

**Horizontal scaling measured (performance plan item 4).** New `benchmarks/compare/scale-out.sh` runs 1–3 gateway instances on one Postgres and one Redis. They add up (1 → 2 → 3 instances of 2 vCPUs: 11.3 k → 19.4 k → 22.5 k messages/s, no errors), but several small instances cost 3–8 % throughput against one large one for the same vCPUs, because each instance's usage writer writes smaller batches (Postgres statements per message 0.086 → 0.206 from one to three instances). Redis, at 0.77 of its command thread with three instances, is the first shared component to saturate, near 29 k messages/s. Details in `docs/performance.md`.

**Why CPU per message rises at 6 vCPUs (performance plan item 2).** Not the CPU layout: with physical cores of its own the gateway still costs 0.22 ms per message at 6 vCPUs against 0.18 ms at 4. The extra is user-mode CPU from contention (spinning in contended locks and idle thread-pool workers, a lock on the provider client's shared default headers, StackExchange.Redis write collisions on one connection); work and allocation per message do not change. New harness scripts `benchmarks/compare/cores.sh` (CPU per message by CPU layout) and `benchmarks/compare/profile.sh` (CPU split, runtime counters and a stack sample inside the gateway). Details in `docs/performance.md`.

**New performance baseline (2026-11-02), gateway and eneo v2.2.3 measured in one session.** With the two changes
above, on the same machine and harness as the 2026-10-27 baseline: median overhead for one client 0.97 → 0.61 ms
(streaming 1.27 → 0.90 ms), streamed peak on 4 vCPUs 17 772 → 21 097 msg/s (1 / 2 / 6 vCPUs: 5 539 / 11 627 / 24 114),
CPU per streamed message 0.21 → 0.18 ms, p99 at 64 non-streamed clients 13.8 → 6.9 ms, memory under load about 160 MB.
`docs/performance.md`, the website, the platform comparison slides (HTML and PDF), the sizing guide and the
performance plan quote the new run. `benchmarks/compare`: the result folders the scripts create are writable for k6
and the stream probe, which run as another user (`scale.sh` and `latency.sh` lost their results in a fresh checkout).

**Fix: the gateway used 1–1.7 GB under load and crashed in a 1 GiB container.** Aspire's Redis client traced every
Redis command, and the OpenTelemetry instrumentation keeps each traced request and its commands in memory until it
turns them into spans every 10 seconds: about 400 MB of live objects at 16 000 requests/s. With the 1 GiB limit of
`deploy/kubernetes` the gateway ran out of memory within a minute at 64 clients. Redis command tracing is now off unless
`Aspire:StackExchange:Redis:DisableTracing` is `false` (`Aspire__StackExchange__Redis__DisableTracing=false`); requests
and provider calls are still traced. At 64 clients (4 vCPUs): peak memory 1.59 GB → 156 MB, 15 300 → 19 100–21 000
non-streamed requests/s, p99 16 → 7–8 ms, CPU per request 0.22 → 0.17 ms; no errors under 1 GiB or 512 MB limits.
No garbage collector setting changes: with the fix the settings differ by noise (`docs/performance.md`, *Memory and the
garbage collector*). New: `benchmarks/compare/gc.sh` compares GC settings and container limits.

**Gateway: one Redis round trip before the first byte instead of two.** When no routing rule can apply to the key and
the key has a rate limit, the rate limit and the budget reservation are one Lua script (`IAdmissionStore`), pipelined
with the circuit-state lookup: the reservation is made only when the rate limit admits the request, as before. Without
a rule the model cannot change, so the estimate is made before routing, at the most expensive target the key may use;
the team and key request policy is counted before it is applied (`RequestPolicies.Preview`). A request refused after
the reservation (PII, content guard, no eligible target) gives it back. One visible difference for such keys: an
exhausted budget is answered with 402 before the PII and routing checks. With a rule for the key, its team, its
department or a global rule, the two steps stay as they were. Audit (in-process, Redis in Docker): 8 Redis commands per
chat request instead of 9, one `EVAL` instead of two; mean chat latency 1.89 → 1.42 ms. Pipeline benchmark with Redis:
chat 1.51 → 1.08 ms, streaming 2.01 → 1.44 ms, embeddings 2.34 → 1.90 ms (about 0.7 KB more allocated per request).

**Repository:** `.gitattributes` sets `* text=auto` and marks images, PDFs and fonts as binary. Text is stored with LF
whatever `core.autocrlf` says, so a Windows checkout read by another git (WSL, a container) no longer shows every file
as modified. The stored files are unchanged (`git add --renormalize .` finds nothing to convert).

**Admin API:** the budget and alert lists keep only the owners in the user's departments in the database query, instead
of loading every department's rows and dropping them afterwards; the key list's `status` filter is a database
condition too (`VirtualKey.HasStatus`, checked against `GetStatus` for every combination of the key's dates). The
answers are unchanged.

**Admin API (internal):** every "does not exist" answer (404) comes from one list, `NotFound` in `AdminApi/Common`, instead of
a message written out at each lookup, and budgets and alerts outside the user's departments go through one check
(`OwnerScopeResolver.VisibleOrNotFoundAsync`). The status codes and messages are unchanged.

**Gateway (internal):** `GatewayRequestHandler` (22 dependencies, six partial files) is split along its seams: the
stages shared by HTTP requests and live sessions are `RequestStages`, accounting is `RequestAccounting`, the content
guard is `ContentGuardStage`, and live sessions and `/v1/models` have their own entry points (`RealtimeRequestHandler`,
`ModelListEndpoint`). The code inside each stage is unchanged, and every log line keeps the
`Ume.LlmGateway.Gateway.Requests.GatewayRequestHandler` category, so log-level settings keep working.

## 0.8.8 - 2026-11-01

Signing out of the admin UI works again, and CI builds each change once on its pull request and once on the release tag.
No migration. **Rolling update: yes.**

**Fix: signing out of the admin UI failed with "An internal error occurred." (500).** The Redis client deletes keys with
`UNLINK`, which the gateway's Redis ACL (`deploy/redis/users.acl.example`) does not allow, so removing the admin session
failed with NOPERM. Closing a provider's circuit by hand failed the same way, and a successful provider call did not
reset its failure count. Keys are now deleted with `DEL`, which the ACL already allows: no change to deployed ACL
files is needed. The integration tests now run Redis with that ACL and connect as its `gateway` user.

**CI:** *Verify POC* runs on ready pull requests and release tags, no longer on pushes to `main` (a merge followed by a
tag ran it three times with the same result). The base image scan runs on every pull request again, and the website
builds on pull requests that change `docs/` or the CHANGELOG, so a broken link fails the pull request. Contributors
and agents open pull requests as drafts and run `scripts/Test-BeforePush.ps1` before pushing (`AGENTS.md`).

## 0.8.7 - 2026-10-31

The .NET 10.0.14 security update and other dependency updates; the last SEK columns and the exchange rate table are
dropped; and the backend code is grouped into one folder per feature. Migration `DropSekLeftovers`. **Rolling update:
no**: stop the gateway, admin API and Data API, migrate, start the new version (see the 0.8.7 section of
`docs/upgrade-guide.md`).

**Gateway, admin API and Data API log categories have new names.** The code is grouped into one folder per feature, and the log
category of each class follows its namespace. A log level set for a single class needs the new name, for example
`Logging__LogLevel__Ume.LlmGateway.Gateway.Requests.GatewayRequestHandler=Debug` (was `...Gateway.Pipeline...`) to log
every request without the admin UI; **Settings > Request logging** works as before. Levels set per project
(`Ume.LlmGateway.Gateway`, `Ume.LlmGateway.AdminApi`) and the security event log are not affected.

**The SEK leftovers are gone from the database.** Migration `DropSekLeftovers` drops the `CostSek` columns of
`UsageRecords` and `UsageMonthlyTotals` and the `ExchangeRates` table, which nothing has read or written since 0.8.1, and
redefines the retention function without `CostSek`. `app-roles.sql` no longer grants `ExchangeRates`. **Rolling update:
no**: 0.8.6 and older still read `CostSek`, so stop the gateway, admin API and Data API, migrate, then start the new
version; see `docs/upgrade-guide.md`.

**Security updates.** .NET 10.0.14, a security release (CVE-2026-111497, CVE-2026-70197, CVE-2026-102870,
CVE-2026-114148): the service images are built on `aspnet:10.0.14-noble-chiseled-extra` and the ASP.NET Core, EF Core
and Extensions packages are 10.0.14; the SDK is 10.0.403. Also Aspire 13.6.4, OpenTelemetry 1.20.1, Scalar 2.18.3 and,
for tests, WireMock.Net 2.20.0. The admin UI's build and test tools no longer pull in `minimatch` and `glob` versions
with the advisories GHSA-g3hv-75wg-m249 and GHSA-3g3m-2fjr-6pw4 (neither is in the shipped bundle), and its other
packages are updated. No migration and no configuration change. Rolling update: yes.

## 0.8.6 - 2026-10-30

**A provider can be deleted together with its models.** Removing a provider that a configuration import brought along no
longer means deleting its models one by one: *Delete* on the provider now offers *Delete provider and N models* and
removes them in one transaction (API: `DELETE /api/providers/{id}?deleteModels=true`). It is refused while a route or
routing rule uses one of the models, naming it. No migration. Rolling update: yes.

## 0.8.5 - 2026-10-29

**Fix: Claude on an Azure AI Foundry provider failed with 401.** The gateway sent the provider's key to the resource's
Anthropic API in the `api-key` header, which that API does not read; it now sends it in `x-api-key`. A Bearer token is
sent as before. Rolling update: yes.

## 0.8.4 - 2026-10-29

Model prices follow the open models.dev list instead of being kept by hand on every installation, and models get
descriptions and capabilities from it; one Azure AI Foundry provider now serves Claude too; known provider types need no
capability boxes; teams can manage their own keys; audio can be priced per second, minute or hour; and a sizing guide and
one benchmark baseline. Migrations `AudioDurationPrecision`, `TeamCodes`, `ModelListPrices` and `ModelBaseModel`; read the
0.8.4 section of `docs/upgrade-guide.md` before upgrading (prices of existing models can change). Rolling update: yes.

**Model prices and details from models.dev.** Prices for Anthropic (also Claude on Foundry), Ollama Cloud, OpenAI and
OpenRouter models no longer have to be kept up to date by hand on every installation. Once a day the admin API reads the
open [models.dev](https://models.dev) list and adds a changed list price to the price history of every model that follows
it, from the time of the check (earlier usage keeps its cost). Input, output, cached input, cache write and audio-token
prices come from the list; a duration or per-image price is kept. Following the list is on by default and can be turned
off per model (*Price from models.dev*) or per provider (*Prices from models.dev*); a model that follows the list cannot be
given a price by hand, and a model that is not in the list is priced by hand until it is. *Providers › Models* shows each
model's price mode and can filter by it, the price history shows each price's source, and changes are audited as
`system:price-list`. The same list fills in a model's empty description (new, shown in the catalogue), capabilities and
context window, and discovery uses it for what the provider does not report. *Settings › Model prices* shows the last
update and has *Check now*. Configure with `Admin:PriceListUrl` (a copy of the file for an admin API without internet
access, or empty to turn it off) and `Admin:AutoUpdatePrices`. Azure OpenAI and Foundry deployments get descriptions, capabilities and context
windows from the list too (looked up by the model behind the deployment), and its price when they have none; Azure's own
price is otherwise kept.

**No capability boxes for known providers.** What a provider serves now follows from its type: OpenAI, Azure OpenAI and
Foundry the whole OpenAI API, Anthropic chat and Messages, Ollama chat and embeddings, Ollama Cloud chat, and Claude on
Foundry chat and Messages. The provider form shows what the type supports instead of eight boxes to get right; only an
OpenAI-compatible server still has *Endpoints this server offers* (default chat, streaming and embeddings). Which model
gets a request still follows the model's kind. Rolling update: yes.

**One Azure AI Foundry provider for every model, Claude included.** A Foundry provider now discovers the project's Claude
deployments and the gateway sends them to the resource's Anthropic API (`…/anthropic/v1`, same key), while the other
deployments go to `…/openai/v1`; admins no longer add a second, Anthropic-type provider per Foundry resource. Models get a
*Base model* (the model behind a deployment, set by discovery) that decides this and finds the model in models.dev.
Existing Anthropic providers at a Foundry address keep working. Migration `ModelBaseModel`. Rolling update: yes.

The configuration export now includes model capabilities. Migration
`ModelListPrices`. Rolling update: yes.

**Sizing.** *Production setup* has a *Sizing* section, and the website's Benchmarks page a *What to run it on* section:
for up to about 50 messages/s, one host with 2 vCPU, 4 GB RAM and 20 GB disk plus usage data (about 560 bytes per
request kept), or 1–1.5 vCPU and 1.5 GB for the gateway and admin API with your own Postgres and Redis. Measured with
the new `benchmarks/compare/sizing/run.sh`: the gateway limited to 0.5 vCPU and 512 MB, PII detection and the content
guard on, real-provider timing and mixed traffic; it carried 100 streamed messages/s at 236 MB without adding latency.
The website no longer publishes *Streaming findings* (it stays in `docs/`), and the start page says how the headline
figures were measured: in a Docker container limited to 4 vCPUs.

**One benchmark baseline.** Every performance figure in the docs and on the website now comes from one run (2026-10-27,
*Results (baseline 2026-10-27)* in `docs/performance.md`). Older measurements are no longer quoted anywhere:
`docs/benchmark-2026-10-13.md` is removed, and `docs/performance.md`, `docs/streaming-findings.md` and the improvement
plan are rewritten around the new run. `benchmarks/compare` uses one CPU layout for `run.sh`, `scale.sh` and
`latency.sh`, gives the fake LLM four threads without telemetry and Redis its own core without disk snapshots, and every
report ends with a harness check showing how busy the fake LLM, Postgres and Redis were, so a run limited by the harness
is visible. For 6 vCPUs `scale.sh` borrows one thread each from the fake LLM and Postgres (checked not to limit the
gateway). Gateway, 4 vCPUs: 0.97 ms added latency at one client, 17 888 streamed and 16 805 non-streamed requests/s at
the peak, 0.21 ms CPU per message; 20 550 streamed requests/s on 6 vCPUs. The eneo comparison now uses eneo's latest
release, v2.2.3, through a service API key, measured on the same harness the same day (`ENEO_VERSION` picks the image;
the stream probe can use the API key too): eneo peaks at 51 streamed messages/s on 4 vCPUs at 79 ms CPU per message. The
website and the platform comparison slides (HTML and PDF) use these numbers. Rolling update: not affected (benchmarks
and docs only).

**Teams manage their own keys.** A new role, `team-admin`, lets team members create, change, rotate and revoke their
team's keys themselves, with every key setting a department admin has, without access to the rest of the department.
Which teams comes from a new `teamCodes` claim (`Oidc:TeamClaim`, `UME_OIDC_TEAM_CLAIM`), matched against a new
**Team code** on each team (*Organisation › Edit team*, `code` on `/api/teams`, unique, migration `TeamCodes`). With one
AD group per team, set the team claim to the group claim and use the group names as team codes; the role itself can
come from a group too (`UME_OIDC_GROUPS_TEAM_ADMIN`). Team admins see Keys and the Catalogue only: no stored secrets,
team settings, budgets or usage. A team code grants its keys only: a viewer or department admin who is also a team
admin gets the team's keys on top of what they had, nothing more. The dev Keycloak realm has a `team-admin` user for the
seeded team *Digitalisering & AI*. See *Team scope* in `docs/identity-and-roles.md`. Rolling update: yes.

**Input audio can be priced per second, minute or hour.** Providers price audio by duration in different units
(Whisper per minute, Azure speech and on-prem servers often per hour, some per second), and the price form only took USD
per minute. *Audio input by duration* in the price form now has a unit (second, minute or hour); the gateway still
stores the price per minute (`audioPerMinuteUsd`, now with ten decimals so a price per hour or second is kept exactly),
and the price history and model list show it in the unit it reads best in. A model with a duration price and no audio
input token price no longer also bills its audio input tokens as text tokens: before, a realtime model priced per hour
was charged for the duration and for the audio tokens at the text input price. Migration `AudioDurationPrecision`.
Rolling update: yes.

## 0.8.3 - 2026-10-26

Agents that call tools through Chat Completions work on gpt-5.6 and GPT-6 (gpt-6-astra, -sol, -luna, gpt-6.1) again:
the gateway bridges those requests to the Responses API. No configuration, no schema change. Rolling update: yes.

**Tool calls work on gpt-5.6 and GPT-6 through Chat Completions.** On these models a Chat Completions request with
function tools failed with *"Function tools with reasoning_effort are not supported … use /v1/responses"*, whatever the
client sent: they reason by default, and gpt-6-astra and gpt-6.1-sol also reject `reasoning_effort: "none"`. The gateway
now serves such a request through the provider's Responses API and returns the answer, or the stream, in Chat Completions
form, as LiteLLM and Bifrost do, so agents keep working with reasoning on and nothing needs configuring. Known model names
(gpt-5.6 and later, GPT-6 and later) are bridged at once; a deployment with a name of its own is bridged when the provider
first answers with that error, and remembered until restart. Requests without tools and requests with
`reasoning_effort: "none"` are unchanged. See *Tool calls on gpt-5.6 and GPT-6* in `docs/providers-and-models.md`.
Rolling update: yes.

## 0.8.2 - 2026-10-25

Provider speed on Overview, Health & operations and Provider stability is now the provider's own time to first token,
and failed requests can be listed from every error count. One admin API rename (`p50LatencyMs`/`p95LatencyMs` become
`p50FirstTokenMs`/`p95FirstTokenMs`; see the 0.8.2 section of `docs/upgrade-guide.md`). Rolling update: yes.

**Provider speed is the provider's time to first token.** The p50/p95 per provider on Overview, Health & operations and
Provider stability was the whole request's latency, so long answers and failed attempts at other providers made a fast
provider look slow. The gateway now records, for each streamed answer, the time from sending the request to the provider
that answered until its first event (`ProviderFirstTokenMs`; Data API and request details `providerFirstTokenMs`, metric
`ume.gateway.provider.time_to_first_token`), and the provider figures use it. Answers that are not streamed have no
comparable figure and are not counted. The admin API fields are renamed `p50FirstTokenMs`/`p95FirstTokenMs` (see the
upgrade guide). Rolling update: yes.

**Failed requests are easy to find.** *Usage › Requests and costs* has an *Outcome* filter (*All errors* or one outcome),
plus model and provider filters, and shows the error code under each outcome. Each *Errors* count in the summary lists
that row's failed requests, and the Usage dashboard's Requests card and Overview's error figures link to them.
`GET /api/usage/requests` takes `errors=true`, `model` and `provider`.

## 0.8.1 - 2026-10-24

Costs in USD only: SEK and the exchange rate are removed from every interface (breaking for anything that reads the
SEK headers, webhook fields or Data API fields; see the 0.8.1 section of `docs/upgrade-guide.md`). The admin UI works on
iPhone again (menu, search), and the routing rule test says when a model does not exist. Rolling update: yes.

**Costs in USD only; SEK and the exchange rate removed.** Prices were already in USD, and budgets and the admin UI
already counted and showed USD; the exchange rate under Settings only fed SEK copies of the same amounts. It is gone,
with every SEK output: the `x-ume-cost-sek` and `x-ume-budget-remaining-sek` response headers, `spentSek`/`limitSek` in
budget alert webhooks, `costSek` in the Data API's usage records and aggregates, `limitSek` on its budgets and its
`/v1/catalog/exchange-rates`, the `ume.gateway.cost` metric (SEK; `ume.gateway.cost.usd` stays), the admin API's
`/api/settings/exchange-rate`, the gateway's `exchange-rate` readiness check and the `Gateway:FallbackSekPerUsd`
setting. Breaking for anything that reads those; see the [upgrade guide](docs/upgrade-guide.md). Rolling update: yes.
The database keeps the old `CostSek` columns (no longer written) and `ExchangeRates` table for one more release.

**Admin UI on iPhone.** The phone menu opened as a strip showing only its title in Safari on iOS; it now opens at full
height. Search no longer zooms the page in when it opens (iOS zooms into fields with text smaller than 16px, so fields
use 16px there), and its results fit above the on-screen keyboard, so the last ones can be reached.

**Fixes.** *Routing rules › Test a request* showed a model name that does not exist as a disabled model; it now says
*Does not exist*. The *Request logging* status on Settings is shorter (*Off: problem requests only*), so it fits on a
320px screen. The browser tests (`tests/e2e`) follow the current admin UI again: the *Requests* tab on Usage, the
*New rule* button next to *New rule from template*, English error messages, target-size checks limited to the open
dialog, and a new sign-in when an earlier test signed the cached session out.

## 0.8.0 - 2026-10-24

A clearer admin UI with a menu grouped by task, search into pages and a working phone layout; costs in US$ throughout
the admin UI; a regrouped, phone-friendly website; and fewer npm packages with limits on what they can do. Rolling update:
yes (no migrations). One format change: the usage CSV export has `kostnad USD` instead of `kostnad SEK` (see the 0.8.0
section of `docs/upgrade-guide.md`).

**Admin UI costs in USD.** Overview (spend this month, daily spend, spend by department), Usage (totals, grouped tables,
request details) and the Catalogue prices showed Swedish kronor; they now show US$, like budgets. The usage CSV export
has `kostnad USD` instead of `kostnad SEK`, and the admin API's usage summaries and catalogue report USD. The Data API,
gateway response headers and budget webhooks still include SEK. See the [upgrade guide](docs/upgrade-guide.md).
The daily spend chart on Overview shows all 30 days, also those without spend (with one day of usage, that day's bar
filled the whole card).

**Website: docs menu by task, and a working phone layout.** The documentation menu is grouped by what you came to do:
Get started (now with Identity provider and roles), Build with the API, Set up the gateway, Run it, Security and
compliance, Performance and Reference. On phones and tablets the page dropdown is replaced by a docs menu that shows where
you are, plus an *On this page* list; the menu closes with Esc or a tap outside, and on narrow phones the theme switch
moves into it so the header fits at 320px. Fixed sideways scrolling on narrow phones (the SDK sample on the home page and
long code in headings). Admin UI menu paths in the docs follow the new menu (*Models & routing › Routing rules*). The
manual test checklist is removed; manual testing is tracked elsewhere.

**Fewer npm packages, and limits on what they can do.** The admin UI no longer uses Reka UI: dialogs, drawers, search
and the phone menu use the browser's `<dialog>` element, which takes 17 packages out of the code that runs in the
browser (and the unused `axe-core` out of the admin UI's dev tools). Each npm project has an `.npmrc` that turns off
install scripts, skips versions published in the last 7 days when packages are added or updated, and refuses
dependencies from git; `npm ci` and the lockfiles are unchanged. `undici` (used by the unit tests) updated for
GHSA-4qv8-2p9j-2685. See [npm packages](docs/security-and-compliance.md#npm-packages).

**Admin UI: clearer menu, search into pages, and a working phone layout.** The side menu is grouped by task: Monitor,
Access, Models & routing, Cost & compliance and System (Catalogue moved to Models & routing, PII incidents to Cost &
compliance, Settings to System; *Operations* is now *Health & operations*, as on the page). Search (Ctrl K) also finds
cards and tabs inside pages and everyday words (*retention*, *circuit*, *department*), works with the arrow keys and opens
full screen on phones. On phones a **Menu** tab opens every page, the theme, the session and **Sign out**, and the end of
a page is no longer hidden behind the bottom bar. Fixes: the session timer lost its hours ("h 34 min left"), the "Skip to
main content" link showed over the header on phones, and the daily spend and provider stability charts had no height
(Tailwind classes using spacing steps that did not exist produced no CSS). The time labels under narrow
charts (the Usage cards) no longer run together, and the Overview circuit alert says *Open Health & operations*.
Screenshots on the website and in `docs/images` are retaken with the new menu. See [Admin UI](docs/admin-ui.md#finding-your-way).

## 0.7.1 - 2026-10-23

Fix release: admin sign-in failed with a 500 on deployments with the shipped Redis ACL. Rolling update: yes (no
migrations). Redeploy the Redis ACL (see the 0.7.1 section of `docs/upgrade-guide.md`).

**Fix: admin sign-in failed with a 500 (RedisServerException).** Admin sessions in Redis (0.6.4) are written with a
time to live, which StackExchange.Redis sends as `SETEX`/`PSETEX`. The shipped ACL only allowed `set`, so every sign-in
failed with NOPERM after the identity provider returned. `deploy/redis/users.acl.example` (and the generated Portainer
stack) now allow `setex` and `psetex`; the forced circuit-breaker open (`StringSetAsync` with a duration) needed them too.
Redeploy the stack (Portainer) or rerun `init-deployment.sh` and restart Redis (Compose) to regenerate `users.acl`.

## 0.7.0 - 2026-10-23

An on-prem content guard, token quotas for sharing on-prem capacity, no usage lost while the database is down, and
gateway improvements from a comparison with agentgateway (Retry-After cooldown, least-loaded balancing, retries, sliding
rate limits with a concurrency cap, request policies, prompt caching, cache-write prices). Rolling update: yes (five
additive migrations). Read the 0.7.0 section of `docs/upgrade-guide.md` first: the Redis ACL must be redeployed for the
usage journal, per-minute limits slide and a failed last candidate is retried once, and token quotas and
`/v1/messages/count_tokens` should wait until the rollout is finished.

**Content guard (on-prem).** A per-key check for prompt injection and harmful content (*Keys > Content guard*: Off,
Record, Block; admin API `contentGuardPolicy`). Rules in the gateway catch common prompt-injection phrasings in English
and Swedish and your own patterns (`Gateway:ContentGuard:BlockedPatterns`); an optional guard model (Llama Guard or IBM
Granite Guardian) on your own on-prem server checks meaning (`Gateway:ContentGuard:Model`, `Format`), and complete
answers too with `CheckAnswers`. The gateway never uses a guard model that is not on an on-prem provider. Record keeps the
categories on the usage record (*Usage*, *Content guard*), adds `x-ume-guard: flagged` and logs `gateway.content.flagged`;
Block answers `content_blocked`. Keys with the guard off do no extra work. See [docs/content-guard.md](docs/content-guard.md).
Migration `ContentGuard`.

**No usage lost when the database is down.** When Postgres refuses a batch of usage records, the gateway keeps it in a
usage journal in Redis and writes it when Postgres is back, instead of holding it in memory: the queue no longer fills,
so requests are not held up and records are no longer dropped after 10 s. Another gateway instance takes over the batches
of one that stopped. `Gateway:UsageJournal:Mode`: `Spill` (default; no work while Postgres is healthy), `Always` (every
batch is journaled first, so a crash loses nothing) or `Off`; `MaxRecords` (1 000 000) caps it. The operations status adds
`journaledBatches`. The Redis ACL needs `zrangebyscore` (read-only). Measured: no change in throughput (`audit`, 64 clients).

**Token quotas.** A budget can count tokens instead of USD (*Budgets > New budget > Counts: Tokens*), optionally only for
requests served by providers of one residency, such as *On-prem models only*: the way to share on-prem capacity, whose
models cost nothing, between teams and keys. Same alerts, same 402 when used up, a fallback to another residency is not
charged. Reserved in the same Redis call as cost budgets (no extra round trip). Admin API `unit`, `limitTokens`,
`residency`, `spentTokens`; alerts and the webhook carry token amounts. Migration `TokenBudgets`.

Improvements taken from a comparison with agentgateway ([docs/agentgateway-comparison.md](docs/agentgateway-comparison.md)).

**Retry-After cooldown.** A provider answer with `Retry-After` or `retry-after-ms` (a 429 from Azure OpenAI or OpenAI)
puts that model deployment on cooldown for that long, shared by all gateway instances through Redis: it goes last, like
an open circuit, so requests stop paying a wasted round trip to a deployment that is out of quota. It no longer counts
toward the provider's circuit breaker, so a quota on one deployment no longer closes the provider's other deployments.
Capped by `CircuitBreaker:MaxRetryAfter` (default 5 minutes; `00:00:00` turns it off). No extra Redis round trip.

**Least-loaded balancing (opt-in).** `Gateway:LoadBalancing=LeastLoaded` picks the first of several targets with the
same priority by power of two choices over each instance's moving averages of latency and success and its requests in
flight, so a slow, failing or saturated deployment gets less traffic. The default stays `Weighted`. See
[routing rules](docs/routing-rules.md#evaluation-order).

**Retries.** The last candidate of a request is retried once, after a short jittered delay, when it fails with a
connection error or 502/503/504 (not a timeout, a 429 or a client error): a route with one target no longer fails on a
network blip. `Gateway:Retry:MaxRetries` (1; 0 turns it off) and `Gateway:Retry:BaseDelayMs` (250). `x-ume-fallbacks` and
the usage record count every extra attempt; the `all_providers_failed` message counts attempts.

**Smoother rate limits and a concurrency cap.** Requests and tokens per minute are counted over a sliding minute (the
previous minute weighted by how much of it the last 60 seconds cover), so a client can no longer send twice its limit
across a minute boundary; `Retry-After` says when one more fits; refused requests no longer count. Keys get *Requests at
once* (`maxConcurrentRequests`): requests in progress across all instances, so one busy key cannot saturate a shared
on-prem server. Same single Redis round trip. Migration `KeyConcurrencyLimit`.

**Request policies per team and key.** A cap on output tokens, a system prompt placed before the application's own,
default parameters and forced parameters (admin UI: *Request policy* on the team and key forms; admin API `requestPolicy`).
A key's values win over its team's. Applied after the PII policy and the routing rules, before the budget estimate (which
the cap tightens). Migration `RequestPolicies`.

**Token counting and context windows.** `POST /v1/messages/count_tokens` is passed to Anthropic providers, free (the
Anthropic SDKs offer it; it answered 404 before). A model whose context window the prompt clearly exceeds is skipped, so a larger
fallback model takes long prompts; with none left the answer is 400 `context_length_exceeded` before anything is sent.

**Prompt caching.** OpenAI-format requests translated for Claude get Anthropic cache markers on the tools and the system
prompt (`Gateway:PromptCaching`: `Static` by default, `Conversation` or `Off`). The header `x-ume-session` (or OpenAI's
`prompt_cache_key`) keeps a conversation on the same target, so vLLM and Ollama prefix caches are reused.

**GenAI metrics (opt-in).** With `Gateway:GenAiMetrics=true` the gateway also records the OpenTelemetry GenAI
semantic-convention metrics (`gen_ai.client.token.usage`, `gen_ai.client.operation.duration`,
`gen_ai.server.request.duration`, `gen_ai.server.time_to_first_token`) for standard GenAI dashboards. Off by default, so
the request path does no extra work. Always: `ume.gateway.cost.usd`; `ume.gateway.cost` (SEK) stays until SEK is removed.

**Flaky tests outside the pull request pipeline.** Tests that depend on timing or on races between the shared fixtures'
parallel test classes are marked `[Trait(TestCategory.Name, TestCategory.Flaky)]`. `dotnet test` still runs every test
locally, and the weekly *Flake hunt* runs them too; *Verify POC* runs with `--filter-not-trait "Category=Flaky"`. Four
tests are marked, each with the reason (see *Tests that do not flake* in the local development guide).

**Faster Claude streams through the OpenAI API.** The translated stream writes its chunks with `Utf8JsonWriter`, so it takes
less time and allocates less per chunk.

**Cache-write prices.** A model price can set *Cache write* (USD per 1M tokens) for providers that charge for writing
the prompt cache. Anthropic `cache_creation_input_tokens` were billed at the input price; with a cache-write price
(1.25x input for Claude) they are billed correctly. Admin API and config export: `cacheWriteInputPerMillionUsd`
(optional); Data API prices feed: the same field. Migration `CacheWritePrice` adds a nullable column.

**One verify run per pull request.** *Verify POC* ran twice for every push to a branch with a pull request (on the push
and on the pull request). It now runs on pull requests, on pushes to `main`, on release tags and by hand (Actions tab,
*Run workflow*), and a newer push cancels the run still in progress for the same pull request.

## 0.6.4 - 2026-10-22

Security hardening from an internal security assessment (findings H1–M4, L2, L4, L5, A3, A5, A6, LG1, LG2, LG4 and LG5),
and a live audio fix. Rolling update: yes (two additive migrations). Read the 0.6.4 section of `docs/upgrade-guide.md`
first: provider tools and storage are off for every key until an admin allows them, console logs are JSON, everyone is
signed out once, and existing Compose installations should renew the internal CA.

**Provider credentials stay with their address.** Changing a provider's base URL to another scheme, host or port now
requires entering the credential again (`400`, field `credential`); the stored credential is never sent to a new address.
Another path on the same host keeps it. The same applies to configuration import. Before, an edit of the address alone
sent the stored API key to whatever host was entered.

**Runtime image 10.0.13.** The service images are built on `aspnet:10.0.13-noble-chiseled-extra` (two critical and five
high ASP.NET Core CVEs in 10.0.12). CI now scans the pinned base image and fails on fixable HIGH/CRITICAL findings.

**PII guard reads more of the request.** Anthropic plain-text and custom-content documents (`document` blocks with a `source`
of type `text` or `content`) are scanned like messages; before, a personnummer in such a document passed a key with policy
*Block*. The request's `user` field and a message's `name` are scanned too (tool and function names are not). Text is
compared in a canonical form, so full-width and other non-ASCII digits, no-break spaces, zero-width and other invisible
characters and Unicode dashes no longer hide a personnummer; a redacted value is written in that form.

**Admin sessions end when you sign out.** Sessions are kept on the server (Redis, encrypted), the cookie only names one:
signing out ends the session for every copy of the cookie. A session lasts at most `Admin:MaxSessionHours` (12) from
sign-in, however often it is extended; after that the user signs in at the identity provider again, which also picks up
role changes. `GET /bff/user` and `POST /bff/session/extend` return `sessionLimitAt`; extending at the limit answers `409`.
Everyone is signed out once by the upgrade.

**Floods of made-up keys are throttled.** After `Gateway:AuthFailuresPerMinute` (60) failed authentications in a minute
from one client address (IPv6 per /64), the gateway stops looking keys up for that address until the minute ends: keys
it already has cached keep working, others get `429 rate_limited` with `Retry-After`. `0` turns it off.

**Repeated JSON properties are refused.** A request body such as `{"model":"a","model":"b"}` gets `400 invalid_request`
(it was a `500` with no usage record). On live audio such an event is answered with an `error` event, not passed on.

**Provider refusals are trimmed.** When a provider refuses a request (4xx), the client gets only its `message`, `type`,
`code` and `param` in the client API's error shape with the gateway's `request_id`; inner errors, deployment and
organisation names stay out.

**A saved change is not reported as failed when Redis is down.** The admin API used to answer `500` after a change was
saved if it could not tell the gateways; now it retries once, logs a warning and answers with
`Ume-Change-Propagation: delayed`, and the admin UI says the gateways apply it when their cache refreshes.

**JSON console logs.** Outside development the services log JSON (set `Logging__Console__FormatterName=simple` for plain
text), and model names and Data API paths are logged with control characters replaced, so a client cannot forge log lines.

**API reference CSP and switch.** `/scalar` on the gateway, Data API and admin API gets a strict Content-Security-Policy
(scripts only with a per-request nonce). `Gateway:PublishApiReference` and `DataApi:PublishApiReference` (default on) turn
the public reference and OpenAPI document off.

**Database roles hold only what they use.** `app-roles.sql` now revokes and grants again in one transaction on every
migration-service start, naming each table: the gateway role cannot read the audit log or Data API key hashes or add Data
Protection keys (the gateway no longer generates them; the admin API does), and the admin role can change the settings
row only column by column, without `UsageRetainedFrom`. A test compares the effective grants, so a new table is readable
by no service until it is granted on purpose.

**Conformant internal CA.** The generated CA has `keyUsage` (certificate and CRL signing), and service certificates have
`keyUsage` and `authorityKeyIdentifier`, so strict TLS clients (Python 3.13, newer Go and Java) accept the chain.
`init-deployment.sh --renew-ca` replaces an older CA; the Portainer bootstrap does it on its own. The setup now tells you
to move `ca.key` off the host.

**Provider tools and storage need the key's permission.** Two new key settings, both off for every key: *Allow provider
tools* (web search, file search, code interpreter, MCP, web fetch and other tools the provider runs itself; otherwise only
function tools, else `400 tool_not_allowed`) and *Allow provider storage* (`store: true`, Responses `background` and
`conversation`; otherwise `400 storage_not_allowed`, and Responses API requests are sent with `store: false`). Live audio
refuses `mcp` tools the same way. Both are in the key form and detail, the admin API (`allowProviderTools`,
`allowProviderStorage`), the audit log and the Data API key inventory, and are copied on rotation; refusals are
`gateway.request.refused` events. Migration `ProviderFeaturePolicy`.

**Admin activity is attributable.** Audit entries now record the user's name, roles and departments at the time, the client
address behind the trusted proxies (`Admin:AuditSourceAddress`, `Full` by default), a session id given at sign-in (never the
cookie), the request's trace id and the user agent; the audit page shows them and the Data API audit feed passes them on
(migration `AuditActorContext`). Configuration and usage exports are audit entries. New security events: `admin.signin`,
`admin.signout`, `admin.session.extended`, `admin.access.denied` (at most once a minute per user, with a count) and
`admin.data.read` (audit log, request list, PII incidents, Data API keys), with suggested SIEM alerts in
`docs/security-events.md`.

**Live audio sessions stopped by the gateway close with the right code.** When the budget ran out, the provider's answer to
the gateway's close could reach the client first: the client got close code 1000 instead of 1008 and the session could be
recorded as a normal close instead of `BudgetExceeded`. The gateway's own close and outcome now always win.

**Website:** the icons on the "Control over AI" cards are outlined like the rest of the site, without a fill.

## 0.6.3 - 2026-10-20

**`:latest` image tags.** Releases also tag the service images `:latest` on ghcr.io (pre-releases do not), so a Portainer
stack can follow the newest release without editing image variables; see *Portainer* in the runbook.

## 0.6.2 - 2026-10-20

**Version and new releases in Settings.** *Settings > Version* shows the running version and the newest GitHub release with a
link to its release notes; when a newer one exists, **Settings** in the menu gets a **New** badge. The admin API checks
`api.github.com` at most every 6 hours (`GET /api/settings/version`); turn it off with `Admin__CheckForReleases=false` where
the admin API has no internet access.

## 0.6.0 - 2026-10-18

**Budgets in USD.** Budget limits, spend counters and reservations are now in USD, the currency provider prices are in,
so what a budget allows no longer moves with the exchange rate. The migration `BudgetsInUsd` converts existing limits at
the current rate (stored alerts at the rate when they were raised). The admin UI shows budgets and alerts in USD; the
admin API uses `limitUsd` / `spentUsd`; the gateway adds `x-ume-cost-usd` and `x-ume-budget-remaining-usd`, the alert
webhook `spentUsd` / `limitUsd` and the Data API budgets feed `limitUsd`. The SEK headers and fields stay, converted at
the exchange rate, until SEK is removed. Not a rolling update: see the [upgrade guide](docs/upgrade-guide.md).

**Error messages in English.** Every message the gateway, admin API and Data API answer with is in English (the admin
UI no longer marks server messages as Swedish). Error codes are unchanged. In the gateway every refusal is one
`GatewayError` (status, code, message) from a single catalogue in `GatewayErrors.cs`.

**Admin API internals.** `AdminContext` carries the signed-in user of the request, so department scoping and audit
entries no longer depend on every endpoint passing the user along; role, claim and policy names are constants
(`AdminRoles`, `AdminClaims`, `AdminPolicies`), and the authentication setup is `AddAdminAuthentication`.

**Gateway internals.** The `/v1` routes are mapped from the endpoint table (`GatewayRoutes`); audio and image uploads share
one multipart reader (`MultipartFormReader`; a cancelled audio upload now returns its pooled buffer); provider adapters read
complete answers through one `ReadCompleteAsync` and no longer dispose their timeouts by hand. Provider benchmarks are
unchanged.

**Updates without downtime (opt-in).** Every service now fails `/health/ready` as soon as it is told to stop and, for the
new setting `Shutdown__DrainSeconds` (default 0), keeps answering with `Connection: close` before it closes its listener,
so a load balancer stops sending it requests and a proxy retires its pooled connections without losing a POST. For Docker
Compose, the overlay `deploy/compose.rolling.yaml` runs a second gateway and admin API on their own host ports, and
`deploy/rolling-update.sh` migrates and then replaces one slot at a time; `init-deployment.sh --rolling` writes the nginx
configuration with both slots. A single-instance `compose.prod.yaml` installation is unchanged; Portainer is not supported.
See [Updates without downtime](docs/zero-downtime-updates.md).

**Kubernetes.** Kustomize manifests in `deploy/kubernetes`: gateway and admin API with rolling updates, probes and
PodDisruptionBudgets, the migrations Job, optional in-cluster Postgres and Redis and the optional Data API, all under the
restricted Pod Security Standard. `create-secrets.sh` turns what `init-deployment.sh --no-chown` generates into secrets, and
`deploy.sh` runs the migration before rolling out. The release bundle includes them, pinned to the released images. See
[Kubernetes](docs/kubernetes.md).

**Tested.** The new workflow *Deploy end to end* builds the images and replaces every instance under load, with Compose
behind nginx and on a kind cluster, and fails on a single lost request (0 of about 800 000 locally; without the drain one
POST was lost). The upgrade guide now marks every release *Rolling update: yes/no*.

## 0.5.0 - 2026-10-15

**Website.** The project now has a website on GitHub Pages (<https://thekim1.github.io/llmgateway/>), built from `site/`
after the claude.ai/design *Website* design: a product page, Getting started (local and production), Benchmarks and every
documentation page, rendered from the Markdown in `docs/` so the repository and the site never disagree. The new workflow
`.github/workflows/pages.yml` builds it on pull requests (a link to a missing page, file or heading fails the build) and
publishes it from `main` when the site, the docs, the changelog or the admin UI's design tokens change. The admin UI
pictures on the site are taken from the real UI in all three themes by `tests/e2e/docs/website.spec.ts`.

The README is now a short overview; its sections moved to their own pages in `docs/` (introduction, local development,
production setup, personal data, attached files, speech to text, image generation, live audio, providers and models, admin
UI, client addresses, data retention and logging, security events). The routing examples were already in
`docs/routing-rules.md`.

**Getting started moved from the admin UI to the website.** The admin UI's *Getting started* page is gone (old links go to
the *Catalogue*). The Catalogue now shows the gateway base URL with a copy button and links to the website's guide, which has
SDK examples, the error codes and the terms. The per-alias code snippets (`utils/snippets.ts`) went with the page.

**Fix: a key change could be missed right after it was published.** The gateway shares one database lookup per key
among concurrent requests. A lookup that had started before a revocation or other key change could still be handed to
a request that arrived just after the change, which was then served with the old key state (once; it was never cached).
Lookups are now only shared within the same cache generation. This also made the test
`Expired_key_is_served_while_it_refreshes_and_revocation_drops_it` fail now and then.

**Request logging switch.** *Settings > Request logging* lets a gateway admin log every request again, for 24 hours (it
switches itself off) or without a time limit. It applies to all gateway instances within seconds, without a restart, and is
audited. The card explains what is recorded with the switch off (every request is a usage record) and what turning it on
costs. Admin API: `GET`/`PUT /api/settings/request-log`. Migration `RequestLogSwitch` adds two columns to `GatewaySettings`.
With the switch off, the gateway's speed is unchanged: it reads the setting from its cached configuration.

**Successful requests are no longer logged one by one.** The per-request line "Request … key … model … status … in … ms"
is now written at Debug for successful requests; refused, failed and cancelled requests still log it at Information.
Every request is still in the usage records and the metrics. Writing that line for every request cost a noticeable share of
peak throughput and of the gateway's CPU per request. To get the old behaviour, set
`Logging__LogLevel__Ume.LlmGateway.Gateway.Pipeline.GatewayRequestHandler=Debug` (see the runbook). The compare benchmark
takes `GATEWAY_LOG_LEVEL` to measure the gateway at another log level.

**Faster usage writer.** The gateway writes usage records with one Postgres binary `COPY` per batch instead of an
EF `INSERT` per row, in batches of up to 5 000 (was 500), and sets `VirtualKeys.LastUsedAt` for every key of a batch in one
statement instead of one per key. Records, budget alerts and `LastUsedAt` are written in one transaction. A batch that is
retried after its commit answer was lost skips the records already stored by request id, so it cannot write them twice
(rows were matched by row id before, which a lost commit leaves unset). No migration or new database grant is needed.


## 0.4.1 - 2026-10-14

**MCP gateway removed.** The MCP gateway that 0.4.0 added (`/mcp`, `/v1/mcp/tools`, hosted `mcp` tools on `/v1/responses`,
the MCP connector on `/v1/messages`, `/api/mcp/servers`, MCP grants on keys and the *MCP servers* page) is reverted, with
its dependency `ModelContextProtocol`. The new migration `RemoveMcpGateway` drops the tables `McpServers`, `McpTools` and
`VirtualKeyMcpGrants`, the columns `UsageRecords.McpServerId`, `McpMethod`, `McpTool`, `ParentRequestId` and
`VirtualKeys.McpCallsPerMinute`, and the history row of migration `McpGateway`. It also deletes the usage records,
monthly totals and refused-key records of the endpoints `Mcp` and `McpToolCall`, which 0.4.1 can no longer read (the
request list and PII incidents failed on them); the cost of MCP tool calls drops out of usage reports and of budget
counters rebuilt from Postgres. On a database that never ran 0.4.0 it does nothing. The Redis ACL no longer allows the channel `ume:mcp:events` (redeploy the stack or run
`init-deployment.sh`, then restart Redis); leftover `ume:mcp:*` and `ume:rl:mcp:*` keys are unused and can be deleted.

**Dependencies updated.** All NuGet packages are on their latest stable versions (.NET 10.0.13, OpenTelemetry 1.19,
Microsoft.Extensions.Http.Resilience and ServiceDiscovery 10.11, Scalar 2.18, xUnit v3 4.0.2, Testcontainers 4.16,
WireMock.Net 2.19). This fixes the build, which failed NuGet's audit on known vulnerabilities in the transitive
`System.Security.Cryptography.Xml` and `System.Security.Cryptography.Pkcs` 10.0.12.

**Fake LLM with real-provider timing, and a streaming latency benchmark.** The fake LLM has an optional `FakeLlm:Latency` section (time to first token, pace per word, jitter, answer length, occasional stalls; all off by default, passed through from the AppHost user secrets), and its chat chunks carry `"usage":null` like OpenAI's when `include_usage` is set. `benchmarks/compare/latency.sh` measures time to first token, chunk gaps and whole answers per platform with a new stream probe (`stream-probe` in the benchmark project). `FakeLlm:Latency:PrefillMsPer1kInputTokens` makes time to first token grow with the prompt, and `PROBE_PAYLOAD=document` sends a ten-page document in a five-message conversation (about 10 000 tokens; eneo's seeded model now allows 128 000 input tokens). The comparison seed now retries while Docker's port forward comes up. 

**Streaming: faster relay of real OpenAI/Azure chunks, no compressed SSE, chunk-gap metrics**. OpenAI and Azure send `"usage":null` in every chunk when `include_usage` is set (the gateway always sets it), which sent every chunk down the full-JSON-parse path. Null usage now takes the fast path, so real OpenAI and Azure streams are relayed with far less work per chunk. Streamed provider calls no longer send `Accept-Encoding`, so a provider or proxy cannot hold tokens back in compression blocks; a stream that arrives compressed anyway is still decoded. New OpenTelemetry metrics per stream: `ume.gateway.stream.max_upstream_gap`, `ume.gateway.stream.max_write` (ms) and `ume.gateway.stream.stalls` (waits ≥ 1 s), tagged by provider and endpoint, plus an Information log line for streams that stalled. New benchmark row with the real OpenAI wire format.

## 0.4.0 - 2026-10-13

**Usage dashboard.** *Monitor > Usage* opens on a dashboard tab with nine cards: cost in USD stacked by model, requests by
outcome (success, provider error, refused, cancelled), tokens (input, cached input, output), the provider cache hit rate,
requests by model, latency (avg, P50, P95, P99), gateway overhead, time to first token and throughput (output tokens per
second of provider time). Each card has a bar, line and table view, a text summary and a hover tooltip; the page has
time-range presets (24 hours to 90 days, or custom dates) and filters for department, team, key, model, provider, outcome
and endpoint. The earlier summary and request list moved to the *Requests and costs* tab (`/usage?tab=requests`), and the
request drawer shows the cost in USD, provider time, gateway overhead and time to first token. New endpoint
`GET /api/usage/metrics` (hourly or daily buckets, department-scoped, aggregated in SQL). The gateway now records provider
time (every attempt, failed fallbacks included, and the streamed answer) and time to first token for streamed answers:
migration `RequestTimings` (`UsageRecords.UpstreamMs`, `TimeToFirstTokenMs`), new fields `upstreamMs` and
`timeToFirstTokenMs` in the Data API usage feed and `/api/usage/requests`, and the OpenTelemetry histograms
`ume.gateway.overhead` and `ume.gateway.time_to_first_token`. No measurable effect on the request path (docs/performance.md).

**Images.** `POST /v1/images/generations` (JSON) and `POST /v1/images/edits` (`multipart/form-data`: one or more pictures in
`image` or `image[]`, an optional `mask`) in OpenAI format, for gpt-image-1, DALL·E, FLUX and other OpenAI-compatible image
models. New provider capability `Images`, model kind `Image` (discovery recognises `gpt-image*`, `dall-e*`, `flux*`, `imagen*`
and `stable-diffusion*`), endpoints `ImageGenerations` and `ImageEdits` (routing names `image_generations`, `image_edits`),
and the price field `perImageUsd` next to the token prices (admin API, config export/import, Data API prices feed, admin UI
price form, price history and model list). The cost is the number of pictures in the answer × `perImageUsd` plus reported
tokens × token prices, and the budget reserves the worst case for `n` pictures first. Edits are read into pooled in-memory
buffers like audio (never a temporary file) up to `Gateway:MaxImageRequestBodyBytes` (50 MB for all pictures, at most 16) and
sent again from memory on fallback; the pictures count as image attachments for the key's *Attached files* setting. `stream`
and `partial_images` are refused with `400 invalid_request`. The dev seed has `ume/image`; FakeLlm answers both endpoints;
the admin UI shows image examples for image aliases. Migration `ImageGeneration` (`PerImageUsd` on `ModelPrices`, default 0).
Usage records have no picture count yet: reports show the cost and tokens of an image request, not how many pictures.

**Data retention.** Old data is removed every night so the database stays bounded. New card *Settings > Data retention*
(gateway-admin): **usage data** (usage records, refused-key records, budget alerts of periods that ended over a year ago)
and the **audit log** each have a period of 90–3 650 days, both **365 by default**; the audit log can be kept for ever.
Usage goes in whole Europe/Stockholm months after each month's totals per key, team, department, model, provider and
endpoint are saved in the new table `UsageMonthlyTotals`. Budget spend, the usage summary (`monthlyTotalsBefore`; by day,
removed months are one `yyyy-MM` row), the CSV export and the Data API monthly aggregate read the totals before the oldest
kept record (`GatewaySettings.UsageRetainedFrom`) and records after it, so yearly budgets and monthly reports stay exact.
The admin API runs it at 03:00 local time (`Retention:Enabled`, `RunAt`, `BatchSize`) and on *Run now*
(`POST /api/settings/retention/run`); the card shows the last run, rows removed, errors and the next run. Removal is the
database function `ume_retention_step` (owner's rights, 90-day floor, batches): `ume_admin` gets `EXECUTE` on it, not
`DELETE`, so the audit log stays append-only for recent entries (ADR 016). Settings changes and manual runs are audited.
Migration `DataRetention`; `app-roles.sql` grants the function to `ume_admin` and `UsageMonthlyTotals` plus
`GatewaySettings.UsageRetainedFrom` to `ume_data`. New automated test of the production database roles (`DatabaseRoleTests`).
**On upgrade, data older than 365 days is removed at the first night**; set the periods first if you need longer.

**Keys restricted to client addresses, and trusted proxies.** A key can be limited to the client addresses it may be used
from: single IPs or CIDR networks, IPv4 and IPv6, at most 100 (`VirtualKey.AllowedIpRanges`, admin API `allowedIpRanges`,
admin UI key form *Allowed client addresses*, shown in the key details, copied on rotation, in the Data API key inventory).
Empty means any address. Requests from elsewhere get `403 address_not_allowed`, recorded as the refused-key reason
`AddressNotAllowed` (`address_not_allowed` in `gateway.auth.failed`). Behind a reverse proxy, a gateway admin lists the proxy
under the new **Settings > Trusted proxies** card (`GET/PUT /api/settings/network`, gateway-admin only, audited as
`Settings`); the gateway then takes the client address from `X-Forwarded-For`, read from the right, on connections from those
addresses only, and applies changes within seconds. The card shows the address the admin API saw for the page request (usually
the proxy) with a button to add it, and explains the caveats; `/0` networks are refused. The address is resolved before
authentication, so refused-credential records now carry the client's address instead of the proxy's. Both checks run in
memory with no database or Redis call: 0.4 ns when unused, 51 ns through a trusted proxy, 6 ns for a key with five networks
(`ClientAddressBenchmarks`); the pipeline benchmarks are unchanged within noise. Migration `KeyIpRangesTrustedProxies` (column
`VirtualKeys.AllowedIpRanges`, default empty; table `GatewaySettings`); `app-roles.sql` grants `ume_admin` writes on
`GatewaySettings` and `ume_data` `SELECT` on the new column, applied by the migration service on the next start.
`deploy/proxy/nginx.conf.example` now sets `X-Forwarded-For`.

**Changed: `UME_FORWARDED_HEADERS` is gone.** The gateway now ignores `ASPNETCORE_FORWARDEDHEADERS_ENABLED`, which made it
believe `X-Forwarded-For` from any caller and would have let a client claim an allowed address. The Compose files no longer
pass `UME_FORWARDED_HEADERS`. If you set it, list your proxy under *Settings > Trusted proxies* instead; until then refused
keys are recorded with the proxy's address.

**Admin UI:** the Settings page no longer says theme options are in the top bar (they are in the sidebar).

**Deploy: the Redis ACL follows upgrades.** `users.acl` is derived from the Redis password and `deploy/redis/users.acl.example`,
so the Portainer stack's bootstrap and `init-deployment.sh` now rewrite it on every start/run instead of only creating it.
An existing deployment gets new Redis permissions (such as `+decr +decrby` from 0.3.0) by redeploying the stack (or running
`init-deployment.sh` again) and restarting Redis; no hand edit of the secrets volume. Only the stack file and scripts
changed, not the images.

**Deploy: image defaults follow the version.** The fallback image names in `compose.prod.yaml` and the Portainer stack (`${DATAAPI_IMAGE:-ume-llm-gateway/dataapi:…}` and the others; used only when the variable is unset, and replaced by the pinned images in a release bundle) still said 0.2.0. They now say 0.3.0, and CI fails when they differ from `<Version>` in `Directory.Build.props`.

## 0.3.0 - 2026-10-11

**Fix: the same model from two providers.** Two models whose names differ only in case (`DeepSeek-V4.1-Flash` from Foundry, `deepseek-v4.1-flash` from Ollama) stopped the gateway from loading its catalogue ("An item with the same key has already been added"). Model names are now unique per provider (migration `ModelNamesPerProvider`), so several providers can offer a model of the same name. Clients use the *public name*: the plain name while one provider has it, `<provider>/<model>` when several do (`<provider>/<model>` always works). A plain name several providers share is refused with `400 model_ambiguous` listing the choices; the gateway never picks a provider or falls back to another one by itself: only a route an admin creates does. `GET /v1/models`, `/api/catalog` and `/api/models` (`publicName`) show public names; routing rules and config import accept public and `<provider>/<model>` names; discovery adds models under their own name and marks names other providers also offer. A key that allows the plain name may use each provider's model of that name.

**Fix:** *Discover models* in the provider form used the saved provider, so a URL or key typed but not yet saved was ignored (a seeded placeholder such as `example-swc.services.ai.azure.com` gave "No such host is known"). With unsaved changes the button now reads *Save and discover models*: it saves first and opens discovery only if the save succeeds.

**Provider status and stability.** A provider's status (Overview and Operations) is now computed by the admin API from the **last hour**, not the last 24 hours, and counts only failures the provider is responsible for: outcome `ProviderError` with a 5xx status (upstream 5xx, timeouts, broken streams), not client errors the provider rejected (4xx), cancellations (499), the gateway's own `internal_error` or requests the gateway refused (budget, rate limit, PII). With fewer than 10 requests in the hour only the circuit counts; with none the status is *No recent traffic*. Degraded from 5 % provider errors, Down from 50 %; an open circuit or a disabled provider wins. `GET /api/ops/health` returns `status`, `statusReason` (e.g. "4 of 40 requests failed at the provider in the last hour (10 %).", shown as text on Operations and as tooltip/screen-reader text on Overview), `recentRequests`, `recentProviderErrors` and `providerErrorRate24h`; the 24-hour figures are unchanged. Before, every unsuccessful request (client errors and cancellations included) over a rolling 24 hours counted, so one burst kept a provider *Degraded* for up to a day while it answered normally. **New:** `GET /api/ops/providers/stats?from&to&bucket=hour|day` (gateway-admin) gives requests, provider errors, error rate, fallbacks and p50/p95 latency per provider per hour (UTC hours, at most 7 days) or per day (Europe/Stockholm days, at most 90 days), aggregated in SQL, plus a ranking for the period (availability = 1 − provider error rate, then p95). The admin UI has a new page **Operations > Provider stability** (linked from the Overview providers card and Operations) with a 24 h / 7 days / 30 days selector, p95 latency and provider error rate charts per provider (text summary and table view for each) and the ranking, most stable first. **Gateway:** a request on which every provider failed (502/504 `all_providers_failed`) is now recorded on the last provider tried (still nothing charged); before it had no provider, so a provider that was down was invisible in the provider statistics and status. No schema change.

**PII detection:** personnummer and samordningsnummer are now caught even with a wrong check digit when the format is unambiguous: with a separator (`YYMMDD-NNNN`, `YYMMDD+NNNN`, or a single space) or with a four-digit year (`YYYYMMDD-NNNN`, `YYYYMMDDNNNN`, century 18/19/20). Made-up test numbers such as `900101-1234` or `199001011234` used to pass unredacted. The calendar date is still checked, and a bare 10-digit number (`YYMMDDNNNN`) still needs a valid Luhn digit so mobile numbers like `0701234567` are not taken for personnummer. Note that a key's PII policy defaults to *Off* (no scanning).

**PII incidents:** new admin UI page *Monitor > PII incidents* and endpoint `GET /api/usage/pii-incidents`: every request in which PII was found (including policy *Allow*: detected and sent on), with time, key, team, department, endpoint, model, categories and counts, action and outcome; filters for period, department, team, key, category and action; counts per category and per action; rows link to the request on *Usage* (`/usage?request=<id>` opens it), whose detail drawer now shows the PII found. New partial index `IX_UsageRecords_Timestamp_Pii` on `UsageRecords.Timestamp` where `PiiCategories` is set (migration `PiiIncidentsIndex`).

**Data API keys:** gateway admins can give integrations access to the read-only Data API from the admin UI (*Access → Data API access*): create a key with a name, the permissions it may use (`usage.aggregate`, `usage.detail`, `security.read`, `catalog.read`) and an optional expiry; the key (`ume-dk-…`) is shown once with a curl and PowerShell example, and can be edited, revoked and (once revoked or expired) deleted. Admin API `/api/data-access` and `/api/data-access/keys` (gateway-admin only, audited as `DataApiKey`). The Data API accepts the key as `Authorization: Bearer` or `X-Api-Key` next to OAuth access tokens; the caller is `key:<name>` in `data.read` events and the rate limit; use of a revoked or expired key is the new security event `data.auth.failed` (3002). Only the SHA-256 of a key is stored. New settings: Data API `DataApi:AllowKeys` (true) and `DataApi:KeyCacheSeconds` (30; revocation delay); `DataApi:Authority` is now optional while keys are allowed. Admin API `DataApi:PublicUrl` (Compose `UME_DATA_PUBLIC_URL`) for the example. New table `DataApiKeys` (migration `DataApiKeys`); `app-roles.sql` grants `ume_admin` writes on it and `ume_data` `SELECT` on its hash columns and `UPDATE ("LastUsedAt")`, applied by the migration service on the next start.

**Routing rules: shared rules, templates and an on/off switch.** A key, team or department rule now applies to a **set** of owners (`RoutingRule.ScopeIds`, Postgres `uuid[]`, replacing `ScopeId`), so one rule can serve several keys without copying it; the gateway indexes enabled rules by owner when it builds the rule set. Names are unique among global rules and among rules of one scope that share an owner; reordering is per scope. Deleting a team or department removes it from shared rules and only asks (409 `routing_rules_scoped`) about rules it is the sole owner of; *Deactivate* leaves them with no owners. Four **template** rules are seeded, disabled, by the migration `RoutingRuleScopeSets` (`IsTemplate`): personal data to a local model, header opt-in to the local model, large prompts to a long-context model, budget nearly used to a cheaper model; they target placeholder aliases (`local`, `long-context`, `cheap`). A disabled rule may now name a model or route that does not exist yet; switching it on is refused until it exists. New `PUT /api/routing-rules/{id}/enabled`; `RuleView` gains `isTemplate`, `scopeIds`, `owners`, `missingModels` (drops `scopeId`, `scopeName`). **Breaking API change:** `scopeId` is replaced by `scopeIds` in create/update/reassign, and reorder takes only `{ scope, ruleIds }`. Templates are not exported. **Admin UI:** the rule list shows the title, a short description and an accessible on/off switch per rule; the form has *Title*, *Short description*, an *Enabled* switch, a filterable multi-select of keys/teams/departments and *Start from a template*; templates are badged and offer *New rule from template*.

**Fix:** the migration service no longer logs `42P01: relation "DataProtectionKeys" does not exist` on a fresh database. It skips ASP.NET's startup key ring load (`KeyRingStartup.LoadKeyRingOnFirstUse`), which ran before the migration created the table; the key ring now loads on first use, and the gateway or admin API creates the first key. Entity Framework's own failed `__EFMigrationsHistory` query on a fresh database is still logged.

**Fix:** the Redis ACL now allows `DECR`/`DECRBY`. When a request cost less than its budget reservation the gateway refunds the difference, which StackExchange.Redis sends as `DECRBY`; the ACL refused it (`NOPERM User gateway has no permissions to run the 'decrby' command`), so budget counters kept the full reservation (budgets ran out sooner than real spend) and budget alerts were skipped; usage records were still written. **Existing deployments:** `users.acl` is generated once, so add `+decr +decrby` to the `user gateway` line in the secrets volume (`redis/users.acl`) and restart Redis.

**Admin UI:** every cost, spend and budget amount is shown with two decimals (`0,37 kr`, not `0 kr`), so small and per-request costs are visible. The catalogue also shows `—` instead of a broken character for a model without capabilities.

**Azure AI Foundry:** *Discover models* lists the project's deployments (`/api/projects/<project>/deployments?api-version=v1`), by deployment name, instead of `/openai/v1/models`, which lists every model the resource could deploy. A Foundry provider keeps the portal's project endpoint (`…/api/projects/<project>`) as its base URL, so discovery knows the project; the gateway sends requests to the resource's `…/openai/v1` (an Anthropic provider on Foundry: `…/anthropic/v1`), derived when it loads the catalogue. Before, requests were sent under the project path and failed. Without a project in the base URL discovery falls back to the default project `_project`, which not every resource has; a 404 now says to enter the project endpoint.

**Foundry prices and Claude:** discovered Foundry deployments get a suggested USD price from Azure's public retail price list (`Admin:AzurePriceRegion`, default `swedencentral`), matched on model, version and deployment type and only when the meters agree; the dialog marks it *Azure list price* with the meters used, and shows audio token prices for speech models. Claude deployments are listed for an Anthropic provider on the same resource (`…services.ai.azure.com/anthropic/v1`) and no longer for the Foundry provider, whose OpenAI API does not serve them. GPT-6 and later are discovered with the reasoning parameter profile, like GPT-5.

## 0.2.0 - 2026-10-10

GitHub releases. Pushing a tag `vX.Y.Z` (equal to `<Version>` in `Directory.Build.props`) runs the new `release.yml`: the verify workflow, then the four service images pushed to `ghcr.io/<owner>/<repo>/{gateway,adminapi,migrations,dataapi}:X.Y.Z`, then a deploy bundle (`deploy/build-release-bundle.sh`) whose `compose.prod.yaml` and `compose.portainer.yaml` default to those images pinned by digest, booted with `init-deployment.sh` as a smoke test before the release is published with the bundle, `compose.portainer.yaml`, the SPDX SBOM and `SHA256SUMS`. **Fix:** `compose.portainer.yaml` was invalid (`configs.dataapi.environment must be a string`): the Data API service sat under `configs:` instead of `services:`. CI now validates both production Compose files, including the `data` profile. `build-portainer-stack.sh` strips CR from inlined files, and `.gitattributes` keeps shell scripts and the files mounted into containers (`redis.conf`, `pg_hba.conf`, SQL, YAML, the Redis ACL) at LF on Windows checkouts. The SBOM version is read from `Directory.Build.props` instead of being fixed at 0.1.0.

Data plane cleanup. **Accounting:** every request that passes authentication now ends in exactly one usage record. An unexpected exception after the request was accepted releases the budget reservation, is recorded (outcome `ProviderError`, error `internal_error`, nothing charged for HTTP) and answers 500 with the new error code `internal_error` in the gateway's JSON error format; a client abort is recorded as 499. A shared store that times out during accounting no longer drops the usage record; a record is dropped (and logged) only if the usage queue stays full for 10 s. **Exchange rate:** new option `Gateway:FallbackSekPerUsd` (default 10, 0.01–1000) replaces the silent 10 SEK fallback; it is used only while no USD exchange rate is in effect, each catalogue load that uses it logs a warning, and the new readiness check `exchange-rate` reports Degraded (so does the gateway in the admin operations status). **Circuit breaker:** only transient failures (408, 409, 429, 5xx, timeouts, connection errors, invalid JSON) count; upstream 401/403/404, `https_required`, `credential_unavailable` and `endpoint_not_supported` still fall back to the next provider but no longer open the circuit. **Behaviour:** `/v1/models` hides models that no endpoint of their kind can reach on their provider; a realtime input transcription model must be on an available provider and within the key's provider and residency allow-lists; the realtime budget message names the exhausted budget like the HTTP 402. **Alert webhooks** run on their own queue (1 000): one POST per alert, 5 s timeout, no retries; when the queue is full the alert is stored but not sent; webhooks no longer delay usage writing. Providers receive `User-Agent: Ume-LlmGateway/<informational version>`, and Kestrel's `MaxRequestBodySize` comes from the validated `Gateway:MaxRequestBodyBytes`. **Internals:** `GatewayEndpoints` (Domain) is the single table of endpoint semantics (routing name, paths, capability, model kinds, audio/realtime/streaming flags); `GatewayRequestHandler` is split into partials with stages shared by HTTP and realtime; `ProviderAuth`/`ProviderTransport`; `FailureKind` replaces `Retryable`; decrypted provider credentials are cached per catalogue snapshot; `RedisKeys` lists every Redis key (all under `ume:`, which the ACL in `deploy/redis/users.acl.example` relies on); `ISpendLedger.TryReserveAsync` removed; shared `GatewayQueries` (Infrastructure) for exchange rate, key rotation lineage and budget spend, used by the gateway and the admin API.

Cross-cutting cleanup. **Model discovery** uses the gateway's provider auth and URL rules: in Production a non-https provider address is refused with 400 "Leverantörens adress måste använda https.", an invalid base URL is 400 (was 500), a query string on the base URL is kept (also for Ollama's `/api/show`), and discovery makes one attempt with its own 20 s timeout (no retries from the standard resilience handler). The gateway uses the shared ServiceDefaults web defaults (headers unchanged and now pinned by tests). The pinned .NET base image and container user are set once in `Directory.Build.targets` for projects with `<UmeServiceContainer>true</UmeServiceContainer>`. Tests share `tests/Ume.LlmGateway.TestKit`, and every test fixture migrates the database before starting its host (fixes an intermittent `42P01 DataProtectionKeys` failure). Culture, logging and unused-using analyzers are enabled; projects generate XML documentation files so IDE0005 runs on build.

Control plane cleanup. **Errors:** unhandled errors answer 500 with "Ett internt fel inträffade." in both the admin API and the Data API (the Data API said "Internal error."); a malformed request body in the admin API is 400. The Data API now sends `X-Frame-Options: DENY`, and the security headers are reapplied on exception-handler responses. **CSV:** the admin usage export quotes cells only when needed (it quoted every text cell); a cell starting with a tab or line break, or with `=`, `+`, `-` or `@` after leading spaces, is prefixed with `'`, numbers are left alone; the Data API's CSV feeds use the same rule (`CsvCell`, Domain). **Audit:** `details` are dedicated snapshots `{ before, after }` (camelCase, enum names, no `deploymentCount`, `createdAt`, `currentPrice`, `providerName`, key status or `lastUsedAt`); rotation records `{ previousKey, key }`, config import `{ created, updated, skipped }`; no more `invalidate` audit rows except the manual key-cache flush. Config import refuses changing a routed model's kind with the same message as the API ("Modelltypen kan inte ändras när modellen används i en rutt."). `/api/ops/health` lists providers sorted by name; `GET /api/settings/exchange-rate` returns an empty 200 when no rate is set. **Configuration:** validated on start: `Oidc:Authority` required, `Admin:RequestsPerMinute` (1–10000), `Gateway:BaseUrl`/`Gateway:OperationsUrl` absolute http(s) URLs (the catalogue falls back to `https://localhost:5140`, the operations probe to `BaseUrl`), and the migration service's `Seed:*`; `AdminApi/appsettings.Development.json` removed. **Structure:** the admin API has a service layer (`RoutingRuleService`, `ProviderCatalogService`, `BudgetAdminService`, `ConfigTransferService`, `OwnerScopeResolver`) with typed contracts; budget and alert lists no longer query per row, and provider 24 h statistics are aggregated in SQL. Shared ServiceDefaults helpers: `WebDefaults` (`ExitIfHealthProbeAsync`, `AddForsWebDefaults`, `UseForsWebDefaults`, `UseForsSecurityHeaders`) and `ApiExceptionHandler` with `ApiFaultException` (replaces `AdminFaultException`); `OidcOptions` replaces `OidcClaimOptions`.

Live audio over WebSocket (OpenAI Realtime protocol): `GET /v1/realtime?model=` for live transcription (speech-to-text aliases) and realtime sessions (new `ModelKind.Realtime`), and `GET /v1/realtime/translations?model=` for live interpreting (new `ModelKind.SpeechTranslation`, e.g. gpt-realtime-translate). New `ProviderCapabilities.Realtime` and `GatewayEndpoint.Realtime`/`RealtimeTranslations`. The usual pipeline runs once at connect (key, attachment policy, alias, rate limit, routing rules `endpoint == "realtime"`, residency, budget reservation) and the provider connection is opened, with fallback, before the client's handshake is accepted, so refusals are plain HTTP errors. The upstream URL is the provider's base URL plus `/realtime[/translations]` with `model=<upstream>`: OpenAI, Azure OpenAI and Azure AI Foundry (`/openai/v1`), Foundry Voice Live, and on-prem servers with the same protocol (vLLM, Speaches). Events are relayed as received; the gateway only reads the event type, measures appended audio without decoding it, rewrites `model` in `session.update` (an input transcription model must be a gateway speech-to-text model on the same provider), runs the key's PII policy on text events (block, redact, or refuse what may only go on-prem), refuses binary frames, and reads usage from `response.done` and transcription events. Budgets are reserved in blocks (`Gateway:Realtime:ReserveMinutes`, 5) and checked every `BudgetCheckSeconds` (30); an exhausted budget, the session limit (`MaxSessionMinutes`, 120) or shutdown ends the session with an `error` event. At most `MaxSessionsPerKey` (20) open sessions per key across instances (Redis sorted set; the gateway ACL gains `zadd zrem zcard zremrangebyscore`, and without them the limit is skipped with a warning). One usage record per session (`latencyMs` = session length, `audioSeconds`). Metrics `ume.gateway.realtime.sessions`, `ume.gateway.realtime.session.duration` and `ume.gateway.audio`; realtime sessions no longer count towards `ume.gateway.request.duration`. **Billing:** new `ModelPrice.AudioInputPerMillionUsd` and `AudioOutputPerMillionUsd`: audio tokens (reported in `*_token(s)_details.audio_tokens`) are billed at these prices when set, which also corrects gpt-4o-transcribe (audio input 6 USD vs. text 2.50 USD per million); added to the not yet released migration `AudioTranscription`, the admin API, config export/import, the Data API catalog and the UI price form. **Providers:** base URLs may carry query parameters such as `api-version` (credential-like parameters are refused); they are kept after the appended path for HTTP, WebSocket and model discovery. **Admin:** discovery classifies `*realtime-translate*` and `*realtime*` models instead of hiding them; the UI has the new kinds, capability and audio token prices; *Getting started* shows Python, .NET and Node.js WebSocket examples for live aliases; the rule tester has the new endpoints. FakeLlm serves both WebSocket endpoints and the dev seed adds `ume/live-transcribe`, `ume/realtime` and `ume/interpret`. The nginx example passes the WebSocket upgrade. **Fix:** five error messages in model discovery had corrupted characters ("Leverant�ren").

Speech to text: `POST /v1/audio/transcriptions` and `POST /v1/audio/translations` (OpenAI format, `multipart/form-data`). The upload is read into one pooled in-memory buffer (never a temporary file) up to `Gateway:MaxAudioRequestBodyBytes` (26 MB); its text fields go through the normal pipeline, so model aliases, fallback (the file is sent again from memory), residency, routing rules (`endpoint == "audio_transcriptions"`), rate limits, budgets, the PII policy on `prompt` and the attachment policy (audio is refused for *Images only* and *Text only* keys) all apply. Answers pass through in the provider's format (`json`, `text`, `srt`, `vtt`, `verbose_json`, or SSE for gpt-4o-transcribe with `stream=true`). New `ProviderCapabilities.AudioTranscriptions`, `ModelKind.Transcription` and `GatewayEndpoint.AudioTranscriptions`/`AudioTranslations`. **Billing:** new `ModelPrice.AudioPerMinuteUsd` (Whisper) next to token prices (gpt-4o-transcribe); duration is taken from `usage.seconds` or `verbose_json`'s `duration`, otherwise from the file header (`AudioDuration`: WAV and FLAC exact, MP3 from the bitrate, 32 kbps assumed otherwise), and reservations use the same estimate. Migration `AudioTranscription` adds `UsageRecords.AudioSeconds` and `ModelPrices.AudioPerMinuteUsd` (both default 0). The Data API adds `audioSeconds` to usage records and aggregates (last column in CSV) and `audioPerMinuteUsd` to catalog prices. **Admin:** model discovery now adds `whisper*` and `*-transcribe` models as speech to text instead of hiding them; the UI has the new kind and capability, a per-minute price field, and speech-to-text code examples on *Getting started*. FakeLlm answers transcriptions (`fake-whisper`, `fake-transcribe`) and the dev seed adds the alias `ume/transcribe`. The nginx example and runbook turn off request buffering so recordings never land in proxy temp files.

Attached files: video and large images. **Fix:** video parts (`video_url`, used by vLLM and other OpenAI-compatible servers, and `input_video`) were not recognised, so keys set to *Images only* or *Text only* sent them on; they are now the attachment kind `Video` and refused like documents and audio. Chat Completions requests to Claude models with video return 400 `unsupported_content` with a video-specific message. **Fix:** budget reservations and routing-rule token estimates counted an inline image by its base64 size (a 4 MB photo ≈ 1M tokens, enough to hit 402 `budget_exceeded` on a small budget); bodies of 32 KB or more are now walked for images, which count as 1 600 tokens each (`CostCalculator.ImageTokenEstimate`). The walk measures base64 on the parsed UTF-8 without copying it (about 1 µs on a 4 MB body). **Fix:** the PII scanner ran its patterns over `file_data`, `file_url` and `video_url` base64 strings, about 107 ms of CPU and 8 MB of allocations per 4 MB PDF, and with the `Redact` policy a chance match would have rewritten the file and corrupted it; those fields are now skipped like image data. README, *Attached files*, documents the 16 MB body limit (`Gateway__MaxRequestBodyBytes`, up to 100 MB) and what it means for video.

Data API (phase 2 of `docs/data-access.md`): new optional service `Ume.LlmGateway.DataApi` with read-only, versioned endpoints for BI, management and security integrations. **Access:** OAuth 2.0 client-credentials tokens from the organisation's IdP (`DataApi:Authority`, audience `ume-data-api`). Permissions `usage.aggregate`, `usage.detail`, `security.read` and `catalog.read` are read from `scope`, `scp` or `roles` (Keycloak, AD FS, Entra ID). There is a per-client rate limit, and every read is logged as the security event `data.read`. **Endpoints:** `/v1/usage/records`, `/v1/usage/aggregate` (day or month, in `DataApi:TimeZone`), `/v1/security/auth-failures`, `/requests`, `/audit` and `/keys`, and `/v1/catalog/*`; JSON, CSV or NDJSON (`?format=`). **Feeds:** cursor feeds hand out only rows older than `DataApi:SettleSeconds` (60) and stop at the first unsettled row, so rows committed out of id order by concurrent writers are never skipped. Migration `FeedRecordedAt` adds a database-set `RecordedAt` column to `UsageRecords`, `AuthFailures` and `AuditLog`. **Privacy:** aggregates fold departments with fewer than `DataApi:MinimumGroupSize` (5) keys per period, and `usage.detail` omits PII categories unless `DataApi:Detail:IncludePiiCategories`. **Database:** it connects as a new role `ume_data` (`init.sql` on new installs; `deploy/postgres/add-data-role.sql` for existing ones, see the upgrade guide). The role has `SELECT` only, granted column by column on `VirtualKeys` and `ProviderAccounts`, so it cannot read key hashes, encrypted secrets or provider credentials; the tests run as this role. **Deployment:** Compose profile `data` in `compose.prod.yaml` and `compose.portainer.yaml` (`DATAAPI_IMAGE`, `UME_DATA_*`). `init-deployment.sh` (`--data-host`) and the Portainer bootstrap create its certificate, password and connection string. The AppHost runs it locally, with a `ume-data-dev` client-credentials client in the dev Keycloak realm, but leaves it out of `aspire publish` unless `DataApi:Enabled=true`. Verified end to end with a real Keycloak token, and with `compose.prod.yaml` plus the `data` profile, including the upgrade procedure for an existing database.

Unknown virtual keys are cached (`KeyAuthenticator`): a well-formed key that is not in the database is remembered for `Gateway:KeyCacheSeconds` in a separate cache capped at 10 000 entries, so made-up keys cannot evict real ones. A client retrying with a deleted or mistyped key no longer costs one Postgres query per request. The `audit` benchmark gains an "unknown key (401)" scenario, in which a refused request makes no query. Creating, rotating or re-enabling a key publishes a key invalidation, which clears the cache, so new keys work immediately. **Fix:** refused keys on `GET /v1/models` were recorded as `ChatCompletions`; they now use the new `GatewayEndpoint.Models` (no migration: the column is a string).

No manual screen reader testing is planned (no resources); `HANDOVER.md` and the accessibility statement say so, and the statement still does not claim a screen reader pass.

Security events and recorded refused keys (phase 1 of `docs/data-access.md`, the design for giving BI, management and security teams the gateway's data; ADR 015). The gateway and admin API log security events under the category `Ume.LlmGateway.Security` with stable names and fields: `gateway.auth.failed`, `gateway.pii.action`, `gateway.request.refused` (`attachment_not_allowed`, `model_not_allowed`) and `admin.change` (every saved audit entry, without its details). Missing, unknown, revoked, expired and disabled keys, and keys whose team or department is inactive, are counted in memory per reason, endpoint, key and client address. They are written to the new `AuthFailures` table and logged every `Gateway:Security:AuthFailureFlushSeconds` (10). A cap of `MaxAuthFailureBuckets` (1 000) rows per interval keeps unauthenticated traffic from growing the table, and the presented key is never stored. The client address is truncated to /24 (IPv4) or /48 (IPv6) by default (`Gateway:Security:SourceAddress`: `Truncated`, `Full`, `None`). Migration `AuthFailures`; `app-roles.sql` grants the gateway role `INSERT` on it. New `deploy/otel/collector-siem.example.yaml` routes the security category to syslog, Splunk, Elastic or Sentinel. It was validated with collector-contrib 0.120.0, which receives the category as the instrumentation scope. The Compose files gain `UME_OTEL_ENDPOINT`, `UME_SOURCE_ADDRESS` and `UME_FORWARDED_HEADERS`. See the README, *Security events and data for other teams*, and the runbook, *Security events and SIEM*.

Per-key policy for attached files: `VirtualKey.AttachmentPolicy` (`Allowed` default, `ImagesOnly`, `None`), set in the admin UI (key form, *Attached files*) and via `attachmentPolicy` on `POST`/`PUT /api/keys` (omitted = unchanged on update; copied on rotation). The gateway finds image, document and audio parts in Chat Completions, Responses and Anthropic Messages bodies (including parts nested in tool results) and rejects refused ones with 400 `attachment_not_allowed` before rate limiting. Migration `KeyAttachmentPolicy` sets existing keys to `Allowed`. **Fix:** the OpenAI → Anthropic translator silently dropped `file` and `input_audio` parts (and any unknown part type); PDF and plain-text files are now sent as `document` blocks, and parts Claude cannot take return 400 `unsupported_content`. See the README, *Attached files*.

Data protection and resilience comparison with eneo (PII scanning, model restrictions, provider fallback, eneo running behind the gateway; `ENEO_LLM_ENDPOINT`/`ENEO_LLM_MODEL`/`ENEO_LLM_API_KEY` in the compare stack), in `docs/performance.md` and three new report sections. Management report `docs/reports/platform-comparison.html` (offline, animated, keyboard-stepped; prints one section per A4 page) and `.pdf`, and the performance work list `docs/performance-improvement-plan.md`. Platform comparison with eneo v2.2.1: `benchmarks/compare` (Docker Compose, k6, both platforms against the same fake LLM with pinned CPUs; reports latency, throughput, time to first byte, CPU, Postgres statements and Redis commands per message). `compare-seed` mode in the benchmark project seeds a standalone gateway database. Results in `docs/performance.md`, *Comparison with eneo*. `benchmarks/compare/scale.sh` adds load scaling (1–256 clients) and resource scaling (1–6 vCPUs, peak per size) with CPU sets aligned to physical cores.

Gateway performance (see `docs/performance.md`). New `benchmarks/Ume.LlmGateway.Benchmarks` (BenchmarkDotNet end-to-end, provider/streaming, request and routing benchmarks, plus an `audit` mode that counts Postgres and Redis calls per request and runs a load test). Changes to the data plane, all covered by new tests in `HotPathTests`:

- Redis round trips per request cut from about 10 sequential to 2 before the first byte and 1 after it: budget reservation is a single Lua script that also reports counters needing seeding (`ISpendLedger.ReserveAsync`); the circuit-state lookup is pipelined with the rate-limit call; reconciliation and token counting are pipelined; the circuit reset on success is fire-and-forget.
- Non-streaming answers are written to the client before accounting runs (with `Content-Length`), and passed through as the provider's bytes instead of being parsed into a JSON tree and re-serialised (large gain for embeddings). `UsageWriter.TrackPending` keeps `FlushAsync` exact.
- Streaming: SSE events are written straight into the response pipe (`SseEvent.WriteTo`), the reader allocates less, and content chunks are scanned for their text length instead of being parsed into a JSON tree (OpenAI-compatible and Anthropic passthrough).
- Key and catalogue caches serve an expired entry while one background query refreshes it, so expiry never blocks requests; concurrent misses share one query. Admin invalidations still apply immediately, and a load that started before an invalidation is no longer cached (this also fixes a narrow race where a just-revoked key could be cached again). The last catalogue snapshot is served if Postgres is down.
- Key-rotation lineage is precomputed per catalogue snapshot (was rebuilt from all rotated keys on every request).
- Cold budget counters are seeded once per counter, not once per concurrent request.
- Usage writer: the duplicate check only runs when a batch is retried, and `VirtualKeys.LastUsedAt` is updated at most once per key and minute (was once per batch). **Behaviour change:** `LastUsedAt` has minute resolution.
- PII detection skips the regexes for strings without digits or `@` (same result); request bodies are read into pooled buffers; the request body is no longer cloned for the last (usually only) provider attempt.

Environment-only deployment for Portainer: `deploy/compose.portainer.yaml` (generated by `deploy/build-portainer-stack.sh` from `compose.portainer.template.yaml`, `portainer/bootstrap.sh` and the postgres/redis config files; CI checks it is current). A one-shot `bootstrap` container generates the CA, certificates, passwords, pepper and Redis ACL into Docker volumes, idempotently and with automatic certificate renewal, so no script has to be run on the host. Verified with the real images: all services healthy, secrets stable across a redeploy.

Container health probe (`--health-check`): the URL can be overridden with `UME_HEALTHCHECK_URL`, and a certificate name mismatch on the loopback name is accepted (needed for PKI certificates issued only for the public name); untrusted or expired certificates still fail.

Lint gate: `npm run lint` now fails on warnings like CI does (`lint:fix` added), and `.githooks/pre-commit` runs it for admin UI changes (`git config core.hooksPath .githooks`). Fixed the two `vue/html-quotes` warnings in `GettingStartedView.vue`. The hook calls node directly (works from Visual Studio's git) and skips with a warning when node or `node_modules` is missing. Debug builds of `Ume.LlmGateway.AdminApi` run the admin UI lint (`LintAdminUi` target) and report problems as a warning.

First-run production setup: `deploy/init-deployment.sh` generates the internal CA, service and Data Protection certificates, database/Redis passwords, key pepper and `deploy/.env` (prompting for the OIDC authority and hostnames, or via options); new self-contained, hardened `deploy/compose.prod.yaml` as the recommended production file. Documented in the README and runbook.

Exposure options for `init-deployment.sh`: `--proxy` (Nginx Proxy Manager, nginx, F5; re-encrypting to the HTTPS upstreams, generates `deploy/proxy/nginx.conf` from `nginx.conf.example`) and PKI-issued certificates (`--gateway-cert`, `--admin-cert`, keys, `--ca-file`; `UME_GATEWAY_OPERATIONS_URL` for the admin API's gateway calls). See the runbook, *Reverse proxy and PKI*.

Existing identity providers: the bundled Keycloak is skipped in local runs when `Oidc:Authority` is set (all `Oidc:*` settings are passed to the admin API). The admin API can read roles and department codes from differently named claims (`Oidc:RoleClaim`, `Oidc:DepartmentClaim`), request extra scopes, and derive roles from group membership (`Oidc:GroupClaim`, `Oidc:RoleGroups:<role>`) for Active Directory via Keycloak federation, AD FS or Entra ID. `init-deployment.sh --oidc-client-secret-file` installs a confidential client's secret; `compose.prod.yaml` exposes the mapping settings as `UME_OIDC_*`. Unit tests cover the claim mapping. See the runbook, *Identity provider*.

Routing examples (fallback to another model; personal data stays on-prem) with screenshots in `docs/images`, in the README, `docs/routing-rules.md` and a new *Routing examples* card on the Getting started page. `tests/e2e/docs/screenshots.spec.ts` (`playwright.docs.config.ts`) regenerates the screenshots from the real UI.

Documentation cleanup: the finished implementation plan, routing rules plan and UI verification handover were removed (scope and decisions moved to `docs/architecture.md`, open items to `HANDOVER.md`); `HANDOVER.md` rewritten as a current-state file; the accessibility statement now matches the AA target, three themes and the 34-test e2e suite.

Browser tests (`tests/e2e`) rewritten for the current admin UI (English labels, drawers, `ume-theme`, three themes,
WCAG 2.2 AA with the 24 px target-size rule) and extended with routing rules journeys. New `scripts/Start-E2E.ps1` runs the stack
on a separate, disposable test database. All 34 tests pass (routing rules journeys, UI details, permissions, key rotation, usage signals, audit, focus). The run found four accessibility defects, now fixed: key drawer `dl` markup, rule drawer target list,
dark-theme contrast of destructive buttons (`--danger-fg`), and Overview overflow at 320 px. The dev seeder no longer
crashes on a database without the demo team. An expired session now gives the UI a 401 on `/api` calls instead of a redirect to the identity provider, the audit filter lists `RoutingRule`, the deployment test checks the routing rule role grants, and its SPA smoke test follows the English UI.

Routing rules (see `docs/routing-rules.md`):

- Route resolution extracted from the request handler into `IRouteResolver`; behaviour unchanged.
- Dependency-free condition language (CEL subset) with static validation, safe regex and explain traces.
- Rule evaluation: scopes (key, team, department, global), priority, weighted targets, fallbacks, chaining.
- `RoutingRules` and `RoutingRuleTargets` tables (additive migration `RoutingRules`), loaded and
  compiled once per catalogue snapshot; three example rules in the demo data.
- Read-only usage signals for rules: `BudgetService.PeekUsedPercentAsync` (budget closest to its limit) and
  `IRateLimiter.PeekTokensUsedPercentAsync` (in-memory and Redis), fetched only when a rule uses them.
- **Behaviour change:** the gateway now evaluates routing rules on live requests (after the PII policy, before
  candidate selection). Without rules nothing changes. Adds the `x-ume-rule` response header, `RoutingRuleId` /
  `RoutingRuleName` on usage records (migration `RoutingRuleOnUsage`) and the metric
  `ume.gateway.routing.rule_routed`. Credentials and prompt content are never visible to conditions. Admin API and UI follow.
- Admin API for routing rules (`/api/routing-rules`): CRUD with validation and audit, reorder, reassign, live condition
  validation and a dry run that explains which rule applies and why. Deleting a team or department that has rules now
  requires choosing `routingRules=delete|deactivate` (409 with the list of rules otherwise); deactivated rules are
  *orphaned* until reassigned. Routes and models used by a rule cannot be removed or renamed. A rule scoped to a key
  follows the key through rotation. Global rules are part of config export/import (older documents still import).
- Admin UI: **Routing > Routing rules** page (list by scope in checking order, detail, create/edit with a live-validated condition
  editor, enable/disable, move earlier/later, change owner, delete, **Test a request** dry run). Deleting a team or department that
  has routing rules asks whether to delete the rules or deactivate them until a new owner is assigned. Usage shows the rule that
  routed a request (`routingRuleId`, `routingRuleName` in the usage API). Getting started explains the `x-ume-rule` header.
  Icon font subsets regenerated (`rule`, `arrow_upward`, `help`). 89 new UI tests.
- Docs: ADR 013 (in-house condition language, never widens access) and 014 (ownership, delete-or-deactivate, rotation), architecture section,
  runbook entry for disabling a misbehaving rule.
- Role grants: `deploy/postgres/app-roles.sql` grants the admin role write access to the routing rule tables.

## 0.1.0 - 2026-10-07

Initial POC: OpenAI/Anthropic gateway, HMAC virtual keys and budget-preserving rotation,
hierarchical SEK budgets, rate limits, fallback/residency/PII policies, metadata accounting,
OIDC/BFF scoped administration and Vue 3 four-theme UI.

Aspire 13.6 development stack and generated Compose with mandatory production hardening:
verified TLS, Redis ACL, separate migrator/gateway/admin database roles, nonroot read-only
chiseled-extra containers, network segmentation, static SPA assets and file-mounted secrets.

Automated domain/component/integration/browser/accessibility checks and documentation.
POC delivery is not legal approval, production readiness certification or WCAG certification.
