# Admin UI

## Finding your way

The side menu groups pages by the job you came to do. You only see the pages your role allows.

| Group | Pages | Use it to |
| --- | --- | --- |
| Monitor | Overview, Usage, Health & operations | See spend, traffic and provider health; act on anything that needs a decision |
| Access | Keys, Organisation, Integrations, Data API access | Give applications, platforms such as a RAG system ([integrations](integrations.md)) and reporting tools access, and set up departments and teams |
| Models & routing | Catalogue, Providers & models, Routes, Routing rules | See which models can be called, connect providers, and decide where requests go |
| Cost & compliance | Budgets & alerts, PII incidents, Audit log | Limit spend, follow up personal data findings and see who changed what |
| System | Settings | One section at a time, chosen in a list at the side (a *Section* picker on a phone): *Network* (trusted proxies), *Data* (data retention, request logging), *Models* (model prices, model availability) and *This console* (branding, sign-in, version). The address names the section (`/settings/retention`) |

**Search** (the search box at the top, or **Ctrl K** / **⌘ K**) finds pages and the parts inside them, also by words
that are not in the page name: *retention* opens **Settings › Data retention**, *circuit* opens **Health & operations**,
*department* opens **Organisation**. It also finds what you have by name: keys (also by prefix, team or integration), teams and
departments, providers, models, routes and routing rules, six of each kind at a time. You find only what your role may open;
viewers and team admins find models in the **Catalogue**. Help's pages are found too, by title and by
Swedish words. Use the arrow keys and Enter, or click. Esc or Ctrl K again closes it.

**Help** (at the top of every page) opens a panel with the help about the page, tab or Settings section you are on. It
follows you to the next page, and search and links stay in it. From 1 280 px it stands beside the page, and the side menu
shows only its icons until the window is 1 640 px wide. Below 1 280 px it is a drawer that closes when another page opens,
and on a phone it fills the screen. *Open as page* leads to the page's own address: `/help` (also in the menu under your
name) lists all of them, `/help/pages/keys` is one. A drawer has a *Help* of its own (`UiDrawer`'s `help` slot with
`FormHelp`), which opens at the field you were in and keeps what you have filled in. The admin API has
the files, so Help works when the gateway does not. How to write them: [handbook/README.md](../handbook/README.md).

**Team admins** (role `team-admin`) see **Keys** and **Catalogue** and start on Keys. They create, edit, rotate and revoke
the keys of their own teams, with every key setting a department admin has; the team picker in *Add key* lists only those
teams. A team gets team admins when a department admin or gateway admin gives it a **Team code** (*Organisation › Edit
team*) that is in the team admins' `teamCodes` claim; see [Identity provider and roles](identity-and-roles.md#team-scope).

**Department members from groups.** A gateway admin can list identity provider groups on a department (*Organisation ›
Edit department › Member groups*, one per line). Users in one of them see the department after their next sign-in,
without a department code on each account; see [Department scope](identity-and-roles.md#department-scope).

**The user menu.** The card with your name at the bottom of the side menu opens a menu with the **theme** (Light, Dark,
Lumen), **Your access** and **Sign out**. *Your access* shows the roles, departments and teams your sign-in gave you, and
for each department whether it came from the department claim or from a member group of the department. Fors does not
record whether a role came from the role claim or from a role group. It is a menu button: Enter, Space or the arrow keys
open it, the arrow keys, Home and End move, Esc or Tab closes it, and focus goes back to the card.

**Saving.** A form with fields saves through a bar at its bottom: *n unsaved changes · Discard · Save changes*, with what
saving does. *Discard* asks once. Leaving the page, or closing a drawer by ×, Esc or *Cancel*, with unsaved changes asks
first. **Rare and destructive actions** (*Delete…*, *Revoke…*, *Change owners*) are on a **⋯** menu beside the page's
or the row's buttons, *Delete* last and red, each behind its confirmation.

**Filters** look and work the same on *Usage*, *PII incidents*, *Keys*, *Providers & models* (each tab its own, the search
and status shared), *Budgets & alerts*, *Catalogue* and the *Audit log*:

- **One box holds every filter.** Type part of a name and it lists what matches, whatever kind it is: "chat" finds the keys,
  models and endpoints with it. Keys and teams show their team and department, since names repeat. Without typing it lists
  the filters, to choose one first. In the *Audit log*, *Who* is free text: part of a name or e-mail. Its entries have the
  name that a key, team or model had at the time; ids and the full change are under *Show*.
- **A filter that is set** stands in the box with its value. Click it to change it, or × to take it away. *Clear filters*
  takes them all away and leaves the period.
- **The period** is a button of its own that shows its dates. Custom dates apply when you press *Use these dates*.
- **Keyboard:** ↓ opens the list, ↑ and ↓ move, Enter chooses, Esc goes back and then closes, and Backspace in the empty
  box takes the last filter away.
- **On a phone** the filters open in a sheet with one line each and the same search. The ones that are set also show on the page.

A list's own search is a separate field beside the box. Filters apply at once, and the address keeps them with the search
(`/pii-incidents?period=7d&category=Email`, `/keys?status=Revoked&q=chat`), so a filtered view can be bookmarked or sent, and
survives a reload. *Provider stability* has only a period.

The address also keeps what is open: a key (`/keys?key=…`), a request (`/usage?tab=requests&request=…`), a department, route or rule.
Copy it to show a colleague the same thing; they see it if their role may.

**On a phone** the bar at the bottom has Overview, Alerts, Keys and Health, plus **Menu**. Menu opens every page (same groups
as the side menu), search, your session and the same user card; there the user menu opens as a sheet from the bottom, with
a **Close** button. Close the menu with ×, Esc, a tap outside, or by choosing a page. Search opens full screen with the field at the top, so the keyboard never covers the results; **Cancel**
closes it.

## Sign-in page and setup wizard

The **sign-in page** depends on what `/bff/user` reports (`signIn.configured`, `setup.open`; see
[admin-api.md](admin-api.md#authentication-bff)):

| Sign-in set up | Setup open | The page shows |
| --- | --- | --- |
| yes | no | **Sign in** |
| no | yes | **Set up sign-in** (the wizard), no sign-in: there is no provider to sign in at yet |
| yes | yes (a re-open) | **Set up sign-in** and **Sign in**: the current sign-in keeps working until the wizard saves |
| no | no | No button: the deployment must set `FORS_OIDC_AUTHORITY`, or open setup again with a new `FORS_SETUP_REOPEN` value and a restart of the admin API |

After a sign-in the admin API could not complete it sends the browser to `/?signin=failed`; the page then says so (the
sign-in was interrupted or expired, the provider refused it, or the sign-in values changed meanwhile) and **Sign in**
starts again.

### Setup wizard

`/setup` sets the admin console's sign-in in [setup mode](identity-and-roles.md#setup-mode). It opens without a session,
outside the menu, and works only while setup is open: otherwise it says that setup is closed and how to open it again. The
steps:

1. **Setup code.** The code is in the admin API's log (`docker compose logs adminapi`, Portainer's log view of the
   `adminapi` container, `kubectl logs deploy/adminapi`), on the line `adminapi: setup mode is open until …`. A wrong code
   is refused; after too many attempts the button waits for the seconds the admin API gives (`Retry-After`).
2. **Identity provider.** The redirect URI and post-logout redirect URI to register for the client, with copy buttons,
   what the client needs, and the groups the deployment maps to `gateway-admin`.
3. **Sign-in values.** Provider address, client ID and client secret, and under *Claims and scopes* the role, group,
   department and team claims and extra scopes. Each value says where it comes from: *Set by the deployment* (read-only:
   the deployment's value always wins), *Set in setup*, or the default (left empty, shown as the placeholder). The client
   secret is write-only: a stored secret is never shown; choose **Keep the stored one** (sent only to the provider and
   client it was stored for), **No secret (public client)** (saving removes a stored one) or **Type a new one**, and an
   optional expiry date as a reminder. **Test sign-in** opens the provider in a window of its own (when the browser blocks
   it, a link opens it); sign in there. The window ends on `/setup?test=done`, which tells the wizard and closes. The wizard
   shows the result: who signed in, their roles, groups, departments and teams, and above all whether they come out as a
   gateway admin; if not, what to change (the role claim, or a gateway admin group). A failed test names the step that
   failed and what to do.
4. **Save.** The values that are saved, each with its source, and the tested person. **Save and close setup** is offered
   only after a passed test by a gateway admin with the values exactly as tested: change a value, or the secret, and test
   again. Saving closes setup and takes you to the sign-in. If someone else finished setup first, the wizard says so.

The page shows when setup closes and when the setup session (30 minutes) ends; when the session ends it asks for the code
again and keeps what was typed except the client secret. **The wizard never stores the setup code or a typed client secret**:
both live only in the page's memory, go only in the request bodies to `/bff/setup`, are never put in an address, local or
session storage or a log, and are dropped when the session ends or setup is saved. The secret field is a password field
that the browser is asked not to fill in.

**Settings › Personal data** (gateway-admin): the organisation's own filters for keys with a PII policy, what never to flag, and
a box to try them on a text before saving ([Personal data](personal-data.md#your-own-filters-and-exceptions)).

**Settings › Email notifications** (gateway-admin): the mail server, and lists of recipients with what each is told about, from
*Needs attention* below ([Email notifications](email-notifications.md)).

**Organisation › a department › Email notifications** (department-admin for their own, gateway-admin for all): a switch and the addresses that are
emailed about the department's own keys and budgets ([Departments](email-notifications.md#departments)).

**Settings › Sign-in** (gateway-admin) shows the sign-in values as they apply, read only: each with its source, and of
the client secret only whether it is set, when, and its expiry date (`GET /api/settings/sign-in`). They change only in
setup mode or in the deployment.

## Needs attention

*From 0.16.0*

The **Overview** starts with what fails, will fail or waits for a decision, for gateway and department admins. The three
most severe show, and **Show all (N)** shows the rest; N is always the whole list. Red: requests fail now. Yellow: they
will, or a decision is due. Grey: worth a look. Each card has a button to the place where it is fixed, and goes away when
the cause does; there is nothing to tick off, except budget alerts, which are acknowledged under *Budgets & alerts*.

| Card | Shows | Fix |
|---|---|---|
| *Credential rejected* | a provider that does not accept the stored credential | save a new one on the provider |
| *Out of credit* | a provider whose account has no credit left or has reached its spending limit | add credit, then *Close circuit* on *Health & operations* |
| *Circuit open* | a provider that requests try only after all others | *Health & operations* |
| *Model no longer offered* | a provider's models that are used but not in its list, and what fails because of them | [Review](#models-a-provider-no-longer-offers) |
| *Route fails*, *Routing rule fails* | every target is disabled, drained or no longer offered | the route or rule |
| *Budget alert* | a threshold that was passed; red while the budget is used up | acknowledge it, or raise the limit |
| *Emails not delivered* | email notifications are on, but the mail server did not take the last one, or refused a department's recipients | [the settings, or the department](email-notifications.md#when-an-email-does-not-arrive) |
| *Key expires soon* | within 14 days | [rotate it](#key-expiry-and-rotation), or change its date |
| *Model retires* | within 60 days, or already; yellow from 30 days before | [replace it](#changing-or-replacing-a-model) |
| *Routing rule ignored*, *… needs an owner*, *Routing rule* | the rule is invalid, belongs to nobody, or names a model that does not exist | the rule |
| *No price* | a provider's enabled models whose cost is not counted | set a price, 0 for a free model |

Department admins see the cards for the keys and budgets of their own departments.

## Provider status and stability

The **Providers** card on Overview and the provider table on **Health & operations** show each provider's status. The admin API
computes it each time the page loads (Health & operations has *Refresh*; nothing is cached or stored):

- **Circuit open** while the gateway's circuit breaker is open (by default 5 transient failures within 60 s open it for 30 s; an
  admin can open or close it for 15 minutes; a rejected credential or an account without credit opens it at once for 5 minutes, and
  the reason says which), **Disabled** for a disabled provider.
- Otherwise from the **last hour**: with no requests *No recent traffic*; with fewer than 10 *Healthy* (too few to judge);
  otherwise **Degraded** when 5 % or more of the requests failed at the provider and **Down** from 50 %. The reason
  ("4 of 40 requests failed at the provider in the last hour (10 %).") is shown next to the status.
- Only **provider errors** count: 5xx answers, timeouts, streams that broke off, and a credential, account or model the
  provider refuses. A rate limit that a fallback absorbed is a quota, not a health problem, and does not count. Client errors the provider rejected
  (4xx), cancelled requests, the gateway's own internal errors and requests the gateway refused (budget, rate limit, PII)
  do not. A burst of failures therefore stops affecting the status an hour later.

The 24-hour columns (requests, provider errors, all failed requests, first token p50 and p95) come from the same
figures. Speed is the **provider's time to first token** (`UsageRecords.ProviderFirstTokenMs`): on a streamed answer, from
sending the request to the provider that answered until its first event arrived. It measures how quickly the provider
responds, not how long the prompt or the answer is: failed attempts at other providers, retries and the gateway's own time
are left out, and so is the rest of the stream. The whole request's latency (`LatencyMs`) is not used here because it
grows with the length of the answer and includes fallback attempts. Answers that are not streamed only arrive once
complete, so they have no comparable figure and are not counted; a provider that streamed nothing in the period shows
*—*. Requests recorded before 0.8.2 have no provider first token.

*From 0.16.0*, a request that failed at one provider and was answered by another counts at both: as an error at the first and
a success at the second. A provider whose failures a fallback always saves therefore no longer looks healthy. The gateway writes one usage
record per request, on the provider that answered or failed last, and counts the failed attempts before it in `FailedAttempts`
(within 30 seconds). Periods before the upgrade have only the usage records, so a provider's error rate can rise with it.

**Health & operations › Provider stability** shows the p95 time to first token and the provider error rate per provider over the
last 24 hours or 7 days (per hour) or 30 days (per day, Swedish time; whole days, today included), plus a ranking with the most stable provider first
(availability, then p95 time to first token) and **why** each provider failed: credential rejected, out of credit, access denied, model
not found, rate limited, timeout, no connection, server error and so on (rate limits too, although a fallback absorbing one is not an error). Choose a provider in a chart's
legend to bring its line to the front when lines cover each other; a dot is a single hour or day with traffic. Each chart has a text summary and a table view. The data comes from `GET /api/ops/providers/stats`
([docs/admin-api.md](admin-api.md)).

## Usage dashboard

**Monitor > Usage** opens on a **Dashboard** tab with a quick overview of how the gateway is used and how it performs. The
summary, request list and request lookup are on the **Requests and costs** tab (`/usage?tab=requests`).

*From 0.16.0*, one filter bar stands above both tabs, kept in the address: a period (the last 24 hours up to now, 7 days (the default), 30 or 90
days, this month or custom dates, all but the first in whole days with today included; the dashboard shows up to two days per hour, otherwise per day in Swedish time),
department, team, model, key and provider (gateway-admin). **Every filter in the bar changes
every figure under it, and *Export CSV* too.** The dashboard can also be filtered by outcome and endpoint, which *Export CSV* does not follow. On *Requests and
costs* the outcome is chosen at the request list, because it changes only that list: the totals above it (requests, cost,
tokens and errors) always count every request. Department admins and viewers see only their own departments.

**A name is a filter too:** click a department, team, key, model, provider or day in the summary table, or a model or outcome in a
chart's legend, to see only that. When the filters leave no requests, the dashboard names each one with a button that takes it away.

The dashboard has nine cards, each with a bar, line and table view:

| Card | Shows |
|---|---|
| Cost | Cost in **USD** per bucket, stacked by requested model (the 8 busiest models, the rest as *Other models*) |
| Requests | Success, provider error, refused by the gateway (budget, rate limit, PII, invalid) and cancelled; error and fallback share, and *Show failed requests*, which opens the request list with the dashboard's period and filters (not the endpoint) |
| Tokens | Uncached input, cached input and output tokens |
| Provider cache hit rate | Cached ÷ input tokens over the period (prompt caching at the provider) |
| Requests by model | Requests per requested model, same colours as the cost card |
| Latency | Avg, P50, P95 and P99 of the whole request as the client saw it |
| Gateway overhead | Avg, P50, P95 and P99 of the gateway's own time: latency minus time spent waiting on providers |
| Time to first token | Avg and P95 for streamed answers: until the first event reached the client |
| Throughput | Output tokens per second of provider time, over successful requests with output |

To make overhead and time to first token possible the gateway records two more timings per request (`UsageRecords.UpstreamMs`,
`TimeToFirstTokenMs`): provider time is every attempt, failed fallback attempts included, plus reading a streamed answer.
Timings leave out live audio sessions (their latency is the session length) and requests refused before a provider was
called. Requests recorded before the upgrade have no overhead or time to first token. Usage older than the retention
period is only kept as monthly totals without timings, so the charts start at the oldest kept record (the page says so).
The data comes from `GET /api/usage/metrics` ([docs/admin-api.md](admin-api.md)); the query grows with the number of
requests in the period, so long periods on a busy gateway take a few seconds (see [docs/performance.md](performance.md)).

### Finding failed requests

On the **Requests and costs** tab, choose an **outcome** at the request list: *All errors* lists every request that did not
succeed, or pick one outcome (provider error, over budget, rate limited, PII blocked, rejected, cancelled). The error code is shown
under each outcome. In the summary table each **Errors** count is a link that lists that row's failed requests (its
department, team, key, model, provider or day); *Show failed requests* on the *Errors* tile lists all of them. The provider
filter also has *No provider (refused)*, for requests the gateway refused before calling one. On **Overview**, the error count and error rate of
the last 24 hours link to the failed requests of the last 24 hours. The address keeps the filters, so other pages
link to the list with them: `/usage?tab=requests&outcome=errors&period=custom&from=yyyy-mm-dd&to=yyyy-mm-dd` (also
`departmentId`, `teamId`, `keyId`, `model`, `provider`, and `group` for the summary's grouping).

## Routing rules page

**Models & routing > Routing rules** (gateway-admin) manages [routing rules](routing-rules.md): rules are listed by
scope in the order the gateway checks them, each with its title, short description and an on/off switch, and the selected
rule's owners, condition, weighted targets and fallbacks on the right. A rule can be shared by several keys, teams or
departments, so the same rule does not have to be set up for each key. Four disabled **template** rules (personal data to a
local model, header opt-in, large prompts, budget nearly used) show how rules are written; switch one on once its target route
exists, or start a new rule from it. From there you can create and edit rules (the condition is built from rows such as
*Prompt size* *is over* *20000*, or written as code, and **Test** in the form tries the rule before it is saved), switch a rule on or off, move it
earlier or later, change its owners and delete it. **Test a request** runs a sample request against the saved rules and
shows which rule applies and why. When you delete a team or department in **Organisation** that has routing rules, the UI asks
whether to delete the rules or deactivate them until a new team or department is assigned; deactivated rules show up under
**Needs owner**. Usage shows which rule routed a request.

## Version and new releases

**Settings > Version** (gateway-admin) shows the version the admin API runs and the newest release on GitHub, with a link to
its release notes. When a newer release exists the section says so and **Settings** in the side menu gets a **New** badge (a dot
when the menu is collapsed). Local builds show *Development build* and are never reported as out of date. The admin API asks
GitHub at most every 6 hours; with `Admin:CheckForReleases=false` (no internet access) only the running version is shown.
The data comes from `GET /api/settings/version` ([docs/admin-api.md](admin-api.md)).

## Branding

**Settings > Branding** (gateway-admin) sets what the console shows as its owner, at the top of the side menu, in the phone
header and on the sign-in page:

- **Organisation name**, shown under *Fors* and in the sign-in text (*Admin console for ...*). At most 80 characters;
  empty, the default, shows no name.
- **Logo**, shown at 36 × 36 pixels in place of the built-in icon (Fors's mark, an F cut by a river): PNG, JPEG, WebP or SVG, at most 256 KB (the admin API
  detects the type from the file, not its name). SVG files with scripts, event handlers, `javascript:` links or embedded
  HTML are refused; the logo is shown in an `img` element and served with a sandboxing Content-Security-Policy, so it
  cannot run code either way. *Remove logo* brings the built-in icon back.

Everyone who opens the console sees the change: the admin who saved it at once, others when they next open or reload the console, at most 30 seconds later (each admin API
instance holds the branding that long). Changes are audited (`Settings`, with the logo's type, size and SHA-256, not the
image). The branding is stored in the database (table `Branding`), so it survives updates and is included in backups; it
is not part of the configuration export. The data comes from `GET /bff/branding` ([docs/admin-api.md](admin-api.md), settings).
Integrations such as Källa show the same name and logo: the name from `/v1/fors/context`, the logo from the Integration
API ([docs/integrations.md](integrations.md), feature `organisation-logo`).

## Model prices

**Settings > Model prices** (gateway-admin) shows the daily models.dev update: when the admin API last read the list, how
many models follow it, how many prices it changed and how many models it gave a description, capabilities or context
window, or why it failed. **Check now** runs it at once.

In **Providers › Models** each price says where it comes from: *models.dev*, *Set by hand*, or *Set by hand (not in
models.dev)*; the **Price** filter shows one kind. A model that follows models.dev has **Add price** turned off: turn off
**Price from models.dev** in the model drawer, or **Prices from models.dev** in the provider drawer for all its models, to
set your own. The price history has a **Source** column: the models.dev entry a price came from, or *Admin*. A model's
**Description** is shown in the catalogue. See [List prices](providers-and-models.md#list-prices).

## Creating keys

*From 0.16.0*

- **Keys** shows 25 at a time. The search, the filters and their counts cover every key; after you create or rotate a key the list
  turns to its page.
- **New key** asks for team, name, expiry date and models (with a search). Everything else is under **Advanced**, which
  stays closed and says what differs from the defaults; an error in it opens it.
- Models that the chosen providers do not have are left out of the key and named in the form; they come back when a
  provider that has them is chosen.
- **Duplicate…** on a key's ⋯ menu, also a revoked one, makes a new key with the same settings, expiry date included, and
  its own secret. Budgets are not copied. Only gateway admins can duplicate an integration's credential key.

## Key expiry and rotation

*From 0.16.0*

- **Keys** shows in *Expires* when each key stops working: its expiry date, or the end of its grace period after a
  rotation. A key that expires within 14 days is marked. Every column but *Access* sorts.
- The filter **Team** shows one team's keys; *Keys* on a team in *Organisation* opens it.
- The filter **Expires** finds keys that expire within 14 days and keys without an expiry; **Used** finds working keys
  without a request for 90 days (a key never used counts from when it was created). *Status › Expired* lists the expired.
- **Rotate** keeps the old key working for 24 hours unless you choose 7 days or *Revoke old key now*, and says when the
  overlap ends. The old key's own expiry still applies when it comes first.
- When the old key has an expiry, the dialog asks for the new key's. It suggests a date as far ahead as the old key was
  valid for; empty means no expiry. Only gateway admins set it for an integration's credential key.

## When someone else changed the same thing

If a colleague saved a change to the same item while you had it open, *Save* does not overwrite it. The form says who changed it and
when (gateway admins; others see that someone did), and keeps what you typed so you can copy it. **Load the new values** shows the item as it is
now; make your change again and save. This applies to every form for something that exists, *Settings* included.

## Changing or replacing a model

*From 0.16.0*

- A model's drawer lists under **Used by** the routes, routing rules and keys that use it and its recent requests.
- Disabling, renaming, deleting (a model or provider) and draining (a provider) ask first when something is affected, and
  say what stops ([Before a change](providers-and-models.md)). Links in these dialogs open a new tab, so nothing unsaved
  is lost.
- **Replace model…** on the ⋯ menu moves everything to another model, after a preview
  ([Replacing a model](providers-and-models.md#replacing-a-model)).
- *Routes* and *Routing rules* mark targets that do not work, and say when every request fails.

## Adding models

*From 0.16.0*

- **Discover models** on the *Models* tab asks for the provider and lists what it offers; it is also in the provider's
  drawer. Models with a price are added switched on and the others switched off, which the list says before you add them
  ([On or off](providers-and-models.md#discovering-models)).
- *What’s next* then lists the added models with **Set price**, **Add as last fallback** (of a route) and **Switch on**.
- *No price: the cost of its requests is not counted* is also shown by **Enabled** in the model's drawer.

## Retirement dates

*From 0.16.0*

- **Providers & models > Models** shows *Retires 27 Dec 2026* on a model with a retirement date, as a warning from 60 days
  before while it is enabled, and *Retirement date passed …* afterwards. **Status: Retiring** lists only these models
  (`/providers?tab=models&status=retiring`). *Discover models* shows the date before you add a model.
- The dates of Anthropic, OpenAI, GDM and Amazon Bedrock models are read once a day. **Retirement date** in the model's drawer sets your
  own, for example for a Foundry deployment; it wins over the provider's until you empty the field.
- Nothing is disabled on the date. Use *Replace model…* before it. The rules are in
  [Model availability](model-availability.md#retirement-dates).

## Models a provider no longer offers

*From 0.16.0*

When *Discover models* or the daily check finds that a provider no longer lists a model added for it, the model is
flagged, never deleted. The rules are in [Model availability](model-availability.md).

- **Discover models** shows such models under **No longer offered**, each with the routes, routing rules and keys that
  use it and whether they still have a working model.
- **Providers & models** shows a banner and a badge on the provider and the model; the banner opens the same review
  (`/providers?unlisted=all`, or a provider's id). Each model says **Requests fail** (a route or rule using it has no
  working model left), **Needs a decision** (still enabled and used) or **No impact**. **Disable** turns it off, so
  routes use their other targets; **Replace** moves every route and routing rule to another model of the same kind and
  disables the old one; **Keep as it is** is for a provider that serves a model without listing it.
- **Overview** has them under [*Needs attention*](#needs-attention), one card per provider.
- **Settings > Model availability** (gateway-admin) shows when each provider was last checked, or why its list could
  not be read, and **Check now** runs the check at once.
- The provider drawer has **Disable models the provider no longer offers** (off by default): the daily check then
  disables them itself, except the last working model of a route or rule.

## Layout rules

Every page is built, and every new page reviewed, against these rules. They are Källa's (its admin design §5.12,
from its UX pass of 2026-11-23); both admin UIs follow them so they look and behave alike. They change no token, font,
radius, colour or icon set.

1. **One primary action per view.** A filled button only for the one thing the page is for. Other frequent actions are
   outlined; rare and destructive ones go on a ⋯ menu (`MenuButton`), *Delete* last and red, behind its confirmation. An item that
   cannot be used says why under its label (`hint`).
2. **Data first, controls second.** A list shows on the first screen. Every page filters with `FilterBar`, in one order:
   search, period, one box with all filters (`FilterBox`, an editable combobox), and the number of matches. A page gives it a list of filters and its `useQueryFilters`, which keeps them in the
   address; a set filter is coloured and always shown. On a phone the search or period stays, the filters are in a sheet
   (`FilterSheet`), and the ones that are set are in a row under it. With nothing set the bar is one line, and at most two on a phone.
3. **A field is as wide as its answer.** Numbers 8 to 12 characters (`TextField short`), names and selects about 320 to
   400 px (`max-w-sm`), free text up to the form's width. A form column is at most 680 px. One choice
   among many (a budget's owner) is a `PickField`, which finds it by typing; a short list is a `SelectField`.
4. **Group by the question people ask** ("Is it working?", "What does it cost?"), not by the data model.
5. **Say it once.** Text that repeats on every row goes into a summary or onto the row's menu.
6. **At most six tabs**, each a noun people recognise; the tab is in the address (`?tab=`, `useTabQuery`; an open drawer's item with `useQueryItem`), the first tab
   left out.
7. **One way to save:** the save bar (`SaveBar` with `useDirty`) and a leave guard (`useUnsavedGuard`; a drawer's
   `unsaved`). A form is about the item as it was when the form was filled (`useEdited`), also when the list behind it is read again. If someone
   else has changed the item since, nothing is saved: `FormError` says who and when, what was typed stays, and *Load the new values* fills the form
   again.
8. **Colour only for what needs attention.** Zeros, "none", "never" and "not yet" are grey text (`text-fg-3`). Green is
   for a state someone waits for; amber and red for something to do.
9. **One rhythm.** Lists use the full width, forms one column; a page's figures are up to four summary tiles
   (`SummaryTile`), and the one that needs action says so in text besides its border. The Overview, *Health &
   operations* (components, usage writer, providers degraded or down, version) and *PII incidents* (requests with PII,
   the most found category, blocked, redacted; every count in one compact table under them) start with them. On *Health
   & operations* the component list folds under *Details* while every component is healthy and lists only the ones
   that are not otherwise.
10. **As good on a phone.** One column below 760 px with no sideways scrolling down to 320 px; menus become bottom
    sheets; touch targets are at least 44 × 44 px on a phone (the size tokens see to it); summary tiles are two by two. A page's
    primary action spans the header, beside a ⋯ that holds its secondary actions (`MenuButton` with `phoneOnly` items:
    *Test a request* on Routing rules, *Add from manifest* on Integrations); a segmented control scrolls in one row.
    A sortable table shows its rows as cards, with *Sort by* and the direction above them in place of the column headers.
11. **One scrollbar.** A list does not scroll inside something that scrolls. Only a table wider than its place scrolls
    sideways, inside its card, so that no column is out of reach. A dialog with a long list is `UiDialog fill`: always the
    same height, title and buttons in place, and one scrolling area between them.
12. **Accessible by construction:** WCAG 2.2 AA in the three themes and at phone width. Fors checks this automatically
    (`tests/e2e/specs/accessibility.spec.ts`: axe on every page and on the menus, sheets, filter box and save bar while
    open, at 1 280 and 390 px; reflow at 320 px; target size; keyboard and focus), and does not plan a manual
    screen-reader pass (see the [accessibility statement](accessibility-statement.md)).

12. **One size.** Controls that stand together are equally high: `--ctl` (36 px, 44 px on a phone) in `styles/tokens.css`
    is the height of buttons, fields, selects, filter boxes, search boxes and segmented controls. `size="sm"` (32 px) is only for
    a button alone in a table row, a card or a notice. A page never sets a control's height itself.

Also: a page under another has a breadcrumb above its title (`PageBreadcrumb`) and the menu keeps its parent lit; a
list-and-detail page (*Organisation*, *Routes*, *Routing rules*) keeps the chosen item in the address
(`/organisation/<id>`, `/routes/<name>`, `/routing-rules/<id>`, with `useListDetail`): side by side on a wide screen,
and where it stacks (below 1 024 px) the list alone or the item alone, its name the page's title, with a breadcrumb
back to the list; a section's title is inside the card it titles; a radio card shows its choice with `has-checked:bg-accent-soft
has-checked:shadow-inset-selected`, not only by its dot.

### Forms

A form with more than a handful of fields has a **draft**: one object with every field as the form edits it, in a file of its own beside the form
(`keyDraft.ts`, `modelDraft.ts`, `providerDraft.ts`). The file says how the draft is made from what the API answers (`to…Draft`), what is wrong with it
by field (`…Errors`), and what is sent (`from…Draft`). A new field is then a line in each of these and a control in the template; unsaved
changes and *Load the new values* follow by themselves, since they go by the whole draft.

`npm run lint` also refuses a promise that nobody waits for: write `await`, or `void` where not waiting is meant.

### The UI kit

The parts every page is built from are a kit that Källa's admin UI can use too: the files listed in `src/admin-ui/ui-kit.json`
(the Tailwind config, `styles/`, everything in `components/ui/`, the breadcrumb, and the composables of the layout rules).

- **A kit file knows nothing of Fors.** It imports only other kit files, Vue, and the few modules the list names as
  `provided`, which each application has under the same name: its texts (`utils/labels.ts`, the groups `COMMON`, `SHELL`,
  `UNSAVED`, `FILTERS`, `PAGINATION` and `MENU`), number formats, problem messages and toasts.
- **What several pages share but only Fors has goes in `components/shared/`**, such as a key's status or a link to a
  routing rule.
- **`components/ui/uiKit.spec.ts` checks both**, and that no page sets a control's height itself.
  `tests/e2e/specs/controlSizes.spec.ts` measures every page at 1 280 and 390 px.
- **A change to the kit is made here**, also one that Källa needs first; raise `version` in `ui-kit.json` and open an issue
  in thekim1/kalla. A text a kit component needs is added to the shared groups in `utils/labels.ts` and named in the issue.

An application that copies the kit has `scripts/ui-kit-sync.mjs`, which comes with it, and runs it in its admin UI folder:

```bash
node <fors checkout>/src/admin-ui/scripts/ui-kit-sync.mjs update <fors checkout> --adopt   # the first time
node scripts/ui-kit-sync.mjs update <fors checkout>                                       # a new version
node scripts/ui-kit-sync.mjs check                                                        # in CI
```

`update` copies the files, removes those the kit no longer has, and writes `ui-kit.lock.json`. It changes nothing when a
copy was edited there. `check` fails on an edited copy. A file that has to differ is named under `adapted` in the lock with
the reason: it is never overwritten, and an update says when Fors changed it.
