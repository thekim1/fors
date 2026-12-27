---
title: Overview
kind: page
route: overview
policy: read
topics: [overview]
also: [start page, dashboard, home, översikt, översikten, startsida, instrumentpanel, månadens kostnad, kostnad per förvaltning, kostnad per dag, förbrukning, antal anrop, felfrekvens, andel fel, många fel, svarstid, behöver åtgärdas, vad behöver jag göra, varför saknas kostnad]
since: 0.18.0
generated: false
---

# Overview

The *Overview* page shows what the gateway costs, how much it is used, how much of it fails and what needs a decision. It is a
summary: each figure has a page of its own with the details.

## What it is for

The *Overview* page answers three questions at the start of the day: is there something I must do, does the gateway work, and
what have we spent this month? You change nothing here. The cards under *Needs attention* and the links in the tiles lead to
the page where you do.

The figures are read when the page opens and do not update by themselves. Reload the page to get new ones.

## Who sees it

The *Overview* page opens for everyone who may read usage. What it shows depends on the role.

| Role | Figures for | What is different |
|---|---|---|
| *Gateway admin* | All departments | Sees everything on the page. |
| *Department admin* | Their own departments | *Needs attention* has only their budgets, keys and department emails. No provider figures. |
| *Viewer* | Their own departments | No *Needs attention*, no share of budgets and no provider figures. |
| *Team admin* | None | The page is not in the menu. |

[Roles and what they can open](../reference/roles.md) describes the roles.

## What is on it

The *Overview* page has, from the top: *Needs attention*, four tiles with key figures, the chart *Daily spend*, the table
*Providers* for gateway admins, and *Spend by department*. All costs are in US dollars.

### Needs attention

*Needs attention*, at the top of the *Overview* page, lists what someone has to act on, such as a provider that rejects its
credential, a route that fails, a budget that has passed a threshold or a key that expires soon. What makes requests fail now
comes first. Three items are shown, and *Show all* shows the rest.

The section is not there when nothing needs attention. An item cannot be hidden: it goes away when its cause is gone. Each card
has a button to the page where it is fixed. [Needs attention items](../reference/attention.md) explains every kind.

### Spend this month

*Spend this month*, on the *Overview* page, is what requests have cost since the first of the month, Swedish time. It is an
estimate from the models' prices, not an invoice. A model without a price adds nothing.

With monthly budgets on departments, the tile also shows how much of them is used. Only active cost budgets on departments with
the period month count, not token quotas and not the budgets of teams and keys. From 80 percent the tile has a coloured border
and says so, and at 100 percent it says that the budgets are used up. The share is of all those budgets together, so one
department can be over its budget while the tile looks fine.

### Requests, 24 h

*Requests, 24 h*, on the *Overview* page, is the number of requests in the last 24 hours, whether they succeeded or not. The
link with the number of errors opens the list of them on [Usage](/usage?tab=requests). Requests with an unknown, expired or
revoked key are not counted, because the gateway refuses them before they become usage.

### Error rate, 24 h

*Error rate, 24 h*, on the *Overview* page, is the share of the last 24 hours' requests that did not succeed. It counts every
reason: a provider that failed, but also a request the gateway refused because of a budget, a limit or personal data, and one
that the application cancelled. A high figure therefore does not have to mean that something is broken. *Show them* opens the
list of failed requests, where the outcome says why.

### Provider first token p95

*Provider first token p95*, on the *Overview* page, is how long the slowest provider takes to start answering. Of 100 streamed
answers from that provider in the last 24 hours, 95 started at least this quickly. It does not depend on how long the answers
are. It is a dash when no answers were streamed. Only gateway admins see the figure; others see "Visible to gateway admins".

### Daily spend

*Daily spend*, on the *Overview* page, has one bar per day for the last 30 days, also for days without spend. Point at a bar to
see the day and the amount, or choose *View as table* to read them all. The line under the chart gives the total, the highest
day and the latest day.

The days in this chart follow UTC. What is spent in the first hour or two after midnight, Swedish time, is therefore on the day
before.

### Providers

*Providers*, on the *Overview* page, lists the providers that are enabled. Only gateway admins see it.

| Column | Shows |
|---|---|
| *Provider* | The provider's name. |
| *Status* | Whether the provider has failed in the last hour. Point at it to read why. |
| *First token p95* | How quickly the provider starts answering, over the last 24 hours. A dash means that it streamed no answers. |

[Health & operations](ops.md#status-last-hour) explains each status. *Provider stability* under the table leads to the figures
over time.

### Spend by department

*Spend by department*, on the *Overview* page, shows this month's requests and cost for each department that has had any
requests this month. A department that is missing has not used the gateway this month. For teams, keys and models, or another
period, open [Usage](/usage).

## What you can do here

On the *Overview* page you find out what needs doing and go on to the right page.

### Deal with what needs attention

To deal with the items under *Needs attention* on the *Overview* page:

1. If there are more than three, choose *Show all*.
2. Read the first card. The most serious items come first.
3. Choose the button on the card. The page where the problem is fixed opens.
4. When you have fixed it, open *Overview* again. The item is gone.

[Needs attention items](../reference/attention.md) says what each item means. Gateway admins can also have the items emailed:
see [Email notifications](../../docs/email-notifications.md).

### Find out why requests fail

To find out why requests have failed in the last 24 hours, start on the *Overview* page:

1. Choose *Show them* in the tile *Error rate, 24 h*. *Usage* opens with the failed requests of the last 24 hours.
2. Look at the outcome of the requests, and whether they share a key, a model or a provider.
3. Open a request to see its error code, and look the code up in [Error codes](../../docs/errors.md).

If the failures come from one provider, a gateway admin continues with [Health & operations](ops.md).

## When something looks wrong

The figures on the *Overview* page are only as good as the prices and the usage behind them. These are the usual questions.

### The spend is lower than expected

If *Spend this month* on *Overview* is lower than you expect, check these:

- A model has no price, so its requests cost 0. A gateway admin sees it as [No price](../reference/attention.md#no-price)
  under *Needs attention*, and can fill in earlier requests under [Missing costs](/settings/missing-costs).
- You do not see all departments. Only a gateway admin does.
- The gateway cannot write usage at the moment. A gateway admin sees it in the
  [Usage writer](ops.md#usage-writer) on *Health & operations*.

The amount is an estimate and never matches a provider's invoice exactly.

### The error rate is high but nothing seems broken

If *Error rate, 24 h* on *Overview* is high while the applications work, the failures are often refusals: a key that has reached
its limit, a budget that is used up, or requests with personal data that the key does not allow. Requests that people cancel
count too. With little traffic, a few such requests give a high percentage. Choose *Show them* and look at the outcomes.

### A key or budget I know about is not under Needs attention

*Needs attention* on *Overview* shows a key from 14 days before it expires, and only to those who manage it. A budget is shown
when it passes a threshold, until someone acknowledges the alert on [Budgets & alerts](/budgets). If a colleague has
acknowledged it, it is gone for you too. Problems with providers, models, routes and routing rules are shown only to gateway
admins.

### What needs attention could not be loaded

If the *Overview* page says "What needs attention could not be loaded.", choose *Try again*. The figures below are loaded
separately and can still be right. If it happens again, a gateway admin should look at the components on
[Health & operations](/operations).

## Related

- [Needs attention items](../reference/attention.md)
- [Health & operations](ops.md)
- [Provider stability](provider-stability.md)
- [Usage, requests and costs](usage-requests.md)
- [Budgets & alerts](budgets.md)
- [Email notifications](../../docs/email-notifications.md)
