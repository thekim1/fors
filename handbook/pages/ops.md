---
title: Health & operations
kind: page
route: ops
policy: admin
topics: [ops]
also: [operations, health, status, outage, circuit breaker, down, export, import, backup, drift, hälsa, driftstatus, driftstörning, avbrott, ligger nere, fungerar inte, kretsbrytare, öppna krets, stänga krets, pausa leverantör, leverantören svarar inte, slut på kredit, komponenter, nyckelcache, rensa cache, exportera konfiguration, importera konfiguration, flytta inställningar, köa, version]
since: 0.18.0
generated: false
---

# Health & operations

The *Health & operations* page shows whether the parts of Fors and its providers work at the moment. Here you also stop and start
the use of a provider, and move the configuration between installations.

## What it is for

The *Health & operations* page is where to look first when applications get errors or slow answers. It says whether the gateway,
the database and Redis can be reached, whether usage is being recorded, and which providers are failing.

It shows the state when the page was opened. Choose *Refresh* to read it again: the page does not update by itself. It alerts
nobody either. To be told when a provider has problems, set up [Email notifications](/settings/email). Watching the gateway itself
is done outside Fors: see [Alerting](../../docs/runbook.md#alerting).

## Who sees it

The *Health & operations* page opens only for the role *Gateway admin*, and a gateway admin can do everything on it. In the menu,
a red figure beside its name says how many providers have an open circuit. Opening or closing a circuit, emptying the key cache
and exporting or importing the configuration are recorded in the audit log.

## What is on it

The *Health & operations* page has four tiles that say whether all is well, and under them the parts *Components*, *Usage writer*,
*Providers* and *Maintenance*. A tile with a coloured border says in words what is wrong.

### Components

*Components*, on the *Health & operations* page, lists the parts that Fors needs. When all are healthy you can open the list to
see them. Otherwise only those with a problem are shown.

| Component | What it is |
|---|---|
| `gateway` | The gateway, which the applications call. |
| `GatewayDbContext` | The connection from the admin API to the database, Postgres. |
| `StackExchange.Redis` | The connection from the admin API to Redis, which holds limits, budgets and circuits. |
| `self` and `shutdown` | The admin API itself. `shutdown` is not healthy while it is stopping. |

*Healthy* means that the part works. *Down* means that it does not, or that it could not be asked. The gateway is *Degraded* when
it runs but has lost the database, or when it cannot write usage.

### Usage writer

The *Usage writer*, on the *Health & operations* page, is the part of the gateway that saves what each request used and cost. The
applications do not wait for it: requests are put in a queue and saved together.

| Row | Shows |
|---|---|
| *Queue* | Requests that wait to be saved, and how many there is room for. Close to 0 is normal. |
| *In flight* | Requests being saved right now. |
| *Last write* | When something was last saved. "No writes yet" means nothing since the gateway started. |
| *Consecutive failures* | How many times in a row the database did not accept them. Anything but 0 needs attention. |

If several gateways run, the figures are from the one that answered.

### Version

*Version*, on the *Health & operations* page, is the version of the gateway that answered. The line under it gives the admin API's
version and the latest change to the database's structure. After an upgrade the gateway and the admin API should have the same
version. "Gateway version unavailable" means that the gateway could not be asked. [Version](/settings/version) in *Settings* says
whether there is a newer release.

### Providers degraded or down

*Providers degraded or down*, on the *Health & operations* page, counts the providers that fail now: those with the status
*Degraded*, *Down* or *Circuit open*. The tile names them, and the table of providers says why.

### Status (last hour)

*Status (last hour)*, in the table of providers on the *Health & operations* page, says how a provider has worked in the last hour.
The line under the status gives the reason. Providers with a problem come first.

| Status | Meaning |
|---|---|
| *Healthy* | Less than 5 percent of the requests failed, or there were fewer than 10, which is too few to judge. |
| *Degraded* | At least 5 percent failed. |
| *Down* | At least 50 percent failed. |
| *Circuit open* | The gateway tries other providers first. See [Circuit](#circuit). |
| *No recent traffic* | No requests in the last hour. |
| *Disabled* | The provider is turned off and gets no requests. |

Only failures that the provider is responsible for count, also when another provider then answered. A burst of failures stops
affecting the status an hour later. A provider that is drained also has the mark *Drained*.

### Circuit

A provider's circuit, on the *Health & operations* page, is a switch that puts a failing provider last. While it is open, the
gateway tries every other provider first. It still tries the one with the open circuit if nothing else can answer, so an
application whose model has only that provider notices no difference.

| The circuit opens when | It closes by itself after |
|---|---|
| Five attempts fail within a minute, with no success in between | 30 seconds |
| The provider rejects its credential, or the account is out of credit | 5 minutes |
| A gateway admin chooses *Open circuit…* | 15 minutes |

The first two are the default values and can be changed in the installation. If the provider still fails when the circuit has
closed, it opens again.

### Figures for the last 24 hours

The table of providers on the *Health & operations* page has these figures for the last 24 hours. A dash means that there was
nothing to measure.

| Column | Shows |
|---|---|
| *Requests (24 h)* | Requests sent to the provider, also those that another provider then answered. |
| *Provider errors (24 h)* | The share that failed because of the provider. |
| *All failed (24 h)* | The share that failed for any reason, also errors in the request and requests that were cancelled. |
| *First token p50* | Half of the streamed answers started within this time. |
| *First token p95* | 95 of 100 streamed answers started within this time. |

[Provider stability](provider-stability.md) shows the same kind of figures over a longer time.

### Invalidate key cache

*Invalidate key cache*, under *Maintenance* on the *Health & operations* page, makes every gateway forget the keys it has in memory
and read them from the database again. Applications notice nothing, but the database gets more to do for a moment.

You seldom need it. A change made in the console reaches the gateways by itself, and a gateway reads a key again after 30 seconds
as standard. Use it when keys have been changed in another way, for example after the database has been restored from a backup.

### Export or import configuration

*Export or import configuration*, under *Maintenance* on the *Health & operations* page, opens a dialog where the configuration is
text, in the format JSON. Use it to give another installation the same setup, such as from test to production.

| Included | Not included |
|---|---|
| Providers, without their credentials | Credentials and keys |
| Models with their price history | Departments, teams and budgets |
| Routes | Routing rules for a department, team or key |
| Routing rules that apply to everyone | Everything under *Settings* |

It is not a backup. [Backup and restore](../../docs/runbook.md#backup-and-restore) says how to make one.

### Configuration JSON

*Configuration JSON*, in the dialog *Configuration export and import*, is the box that holds the configuration as text. *Export
current* fills it with this installation's configuration and replaces what was there. *Import* reads what is in the box, and is
greyed out while it is empty. The text must be one JSON object of the kind that *Export current* gives. It must not hold any
credentials.

## What you can do here

On the *Health & operations* page you find out what is wrong, take a provider out of use for a while, and move the configuration.

### Find out what is wrong

To find out why applications get errors, start on the *Health & operations* page:

1. Choose *Refresh*, and look for tiles with a coloured border.
2. If *Components* needs attention, start there: a gateway without its database or Redis affects everyone.
3. If a provider has a problem, read the reason under its status in the table.
4. Open [Provider stability](/operations/stability) to see when it began and what the causes are.

If everything looks well, the cause is probably in a key, a budget or the request itself. Look the error up in
[Error codes](../../docs/errors.md).

### Stop using a provider for a while

To make the gateway prefer other providers for a short time, for example while a supplier has problems, open the provider's
circuit:

1. Open the menu at the end of the provider's row on the *Health & operations* page, and choose *Open circuit…*.
2. Choose *Open circuit*. The status becomes *Circuit open*.

The circuit closes after 15 minutes. Do it again if you need longer. A model that has no other provider keeps using this one. To
stop all requests to a provider until you say otherwise, open it on [Providers & models](/providers) and choose *Drain provider*.

### Use a provider again at once

To use a provider again without waiting for its circuit to close:

1. Correct the cause first. Add credit at the provider, for example.
2. Open the menu at the end of the provider's row on the *Health & operations* page, and choose *Close circuit…*.
3. Choose *Close circuit*. The next request can go to the provider.

After a rejected credential you do not need this: when a new credential is saved, the circuit closes by itself.

### Move the configuration to another installation

To copy providers, models, routes and general routing rules from one installation to another:

1. In the installation to copy from, choose *Export or import configuration* and then *Export current*.
2. Copy the text in *Configuration JSON*.
3. In the other installation, open the same dialog and paste the text.
4. Choose *Import* and then *Import configuration*. A message says how many entries were created and updated.
5. Open [Providers & models](/providers) and save a credential for each new provider that needs one.

What has the same name is overwritten, and the applications get the change at once. Nothing is deleted. If anything in the text is
wrong, nothing at all is imported.

## When something looks wrong

Begin with the tiles on the *Health & operations* page: they name what has a problem.

### The gateway is down or its version is unavailable

If `gateway` is *Down* with the text "The gateway's health could not be fetched.", the admin API got no answer from the gateway
within 5 seconds. *Usage writer* and *Version* are then unavailable too. Try whether an application gets answers:

- If it does, the gateway works, but the admin API cannot reach it. Ask whoever runs the servers to check the certificate and the
  address, which is `Gateway:OperationsUrl` or, without that, `Gateway:BaseUrl`. It must begin with `https`.
- If it does not, the gateway has stopped or is out of reach. See
  [Health and troubleshooting](../../docs/runbook.md#health-and-troubleshooting).

### The usage writer has failures or a growing queue

If the *Usage writer* on *Health & operations* shows failures in a row, or a *Queue* that keeps growing, the gateway cannot save
usage, most often because the database is down or slow. What has not been saved is kept and written later, and usage and costs in
the console are too low until then. In a long outage requests begin to wait, and records can be lost. Have the database restored,
and do not restart the gateway meanwhile.
[When Postgres or Redis is down](../../docs/runbook.md#when-postgres-or-redis-is-down) says what works in the meantime.

### A provider is degraded, down or has an open circuit

If a provider has a problem on *Health & operations*, the line under its status says what to do. "The provider rejected the
credential." means that a new credential must be saved on [Providers & models](/providers). "The provider's account is out of
credit." means that credit must be added at the provider. For other failures, look at *Why* on
[Provider stability](provider-stability.md#why).

Applications whose routes have another provider still get answers. Give important routes at least two.

### A provider keeps failing but its circuit stays closed

A circuit on *Health & operations* does not open for every failure. When the provider refuses access to a model, does not have the
model, or has an address or a stored credential that cannot be used, waiting does not help, so the gateway tries it every time and
then goes on to the next. A provider that asks the gateway to wait before the next request does not get an open circuit either.
Correct the model, the address or the credential on [Providers & models](/providers).

### The import is refused

When an import on *Health & operations* is refused, nothing has been changed. The message says why:

| Message | What to do |
|---|---|
| "This is not valid JSON. Check the text and try again." | Copy the whole text again, from the first bracket to the last. |
| "The configuration has duplicates." | Two entries of the same kind have the same name. Remove one. |
| "Do not import secrets. Use credentialEnvironment with a FORS_PROVIDER_ environment variable." | Remove the credential from the text, and save it on the provider afterwards. |
| "A model refers to an unknown provider." | Include the provider in the text, or create it first. |
| "A route refers to an unknown model. Give provider/model when several providers offer the model." | Include the model, or write its name as `provider/model`. |
| "Price history cannot be changed. Add a new effective date." | A price with the same start date has other amounts here. Change its date in the text. |

An import is also refused when it gives a provider that has a stored credential an address on another server. Change the address on
the provider first, and enter the credential again there.

### The page itself cannot be loaded

If *Health & operations* only shows an error, the admin API has probably lost the database or Redis, which it needs to show the
page. Choose *Try again*. If that does not help, ask whoever runs the servers, and see
[When Postgres or Redis is down](../../docs/runbook.md#when-postgres-or-redis-is-down).

## Related

- [Provider stability](provider-stability.md)
- [Providers](providers-providers.md)
- [Needs attention items](../reference/attention.md)
- [Settings, Version](settings-version.md)
- [Runbook](../../docs/runbook.md)
- [Error codes](../../docs/errors.md)
