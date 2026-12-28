---
title: Usage, Dashboard tab
kind: page
route: usage?tab=dashboard
policy: read
topics: [usage]
also: [statistics, charts, graphs, metrics, latency, throughput, cache, error rate, användning, statistik, diagram, kostnad, kostnader, förbrukning, antal anrop, svarstid, svarstider, långsamma svar, det går långsamt, felfrekvens, andel fel, cacheträffar, diagrammet är tomt, kostnaden är noll]
since: 0.18.0
generated: false
---

# Usage, Dashboard tab

The *Dashboard* tab of the *Usage* page shows how much the gateway is used, what it costs and how quickly it answers, as
charts over time.

## What it is for

The *Dashboard* tab under *Usage* gives the overview: is the use growing, which models cost the most, how many requests fail,
and is it the gateway or the provider that is slow. Choose a period and filters, and all its charts change together.

The figures are about requests, never about what was in them. Prompts and answers are not stored.

To see single requests, or the cost per department, team or key, use the other tab, *Requests and costs*. See
[Usage, Requests and costs tab](usage-requests.md).

## Who sees it

The *Dashboard* tab under *Usage* opens for the roles that may read usage. Nobody can change anything there.

| Role | Figures | Filters |
|---|---|---|
| *Gateway admin* | All departments | All |
| *Department admin* | Their own departments | All but *Provider* |
| *Viewer* | Their own departments | All but *Provider* and *Key* |
| *Team admin* | None | The page is not in the menu. |

A filter that a role cannot choose can still be set, by a link or by a click in the table on the other tab.
[Roles and what they can open](../reference/roles.md) describes the roles.

## What is on it

The *Dashboard* tab under *Usage* has the button *Export CSV*, a period, a filter box, and nine cards with figures. The
number beside the filters is how many requests the cards are about.

### Period

The period on the *Usage* page is the last 7 days until you choose another. The choices are *Last 24 hours*, *Last 7 days*,
*Last 30 days*, *Last 90 days*, *This month* and dates of your own, which apply when you choose *Use these dates*.

*Last 24 hours* ends now. The others are whole days, today included. The longest period is a year.

The charts show one point per hour for periods of up to two days, and otherwise one per day in Swedish time.

### Filters

The filter box on the *Dashboard* tab under *Usage* limits every card. Type a part of a name, and it lists the matches among
all filters.

| Filter | Keeps |
|---|---|
| *Department*, *Team*, *Key* | The requests of that owner |
| *Model* | Requests that asked for that name, which may be a route or a model |
| *Provider* | Requests that provider handled. *No provider (refused)* is those that never reached one. |
| *Outcome* | Requests that ended in one way. *All errors* is every request that did not succeed. |
| *Endpoint* | One kind of call, such as *Chat completions* |

The period and filters are shared with the other tab, all but *Endpoint*, which is removed when you go there. They are kept
in the address, so a view can be bookmarked or sent to a colleague. *Clear filters* leaves the period as it is.

### Chart views

Each chart on the *Dashboard* tab under *Usage* can be a *Bar chart*, a *Line chart* or a *Table*, chosen with the three
buttons on its card. Point at a chart to see the figures of one hour or day. The table has the same figures as text.

Some names under a card's title are filters: click a model, or *Success*, *Provider error* or *Cancelled*, to see only that.

### Cost

The card *Cost* on the *Dashboard* tab under *Usage* shows what the requests cost in US dollars, divided by the model that
was asked for. The 8 models with the most requests have a colour each, and the rest are added up as *Other models*.

The cost of a request is calculated from its tokens and the model's price when it was made. A model without a price costs 0.

### Requests

The card *Requests* on the *Dashboard* tab under *Usage* shows how many requests were made and how they ended:

- *Success*: the application got an answer.
- *Provider error*: the provider failed or refused the request, or something failed in the gateway.
- *Refused*: the gateway refused it, for a budget, a limit, personal data or another rule.
- *Cancelled*: the application hung up before the answer was complete.

Under the total is the share of errors, which is *Provider error* and *Refused* together, and the share that "fell back":
those that needed more than one attempt at a provider. *Show failed requests* opens the list of those that did not succeed,
for the same period and filters. The filter *Endpoint* does not follow along, because the list has no such filter.

### Tokens

The card *Tokens* on the *Dashboard* tab under *Usage* shows how much text was processed. *Input* is what applications sent,
*Cached input* the part of it that the provider already had in its cache, and *Output* what the models answered. The total is
all input and output.

### Provider cache hit rate

*Provider cache hit rate*, on the *Dashboard* tab under *Usage*, is the share of the input tokens that providers read from
their prompt cache. Providers usually charge less for those. The rate is higher when requests begin with the same long text,
such as the same instructions.

### Requests by model

The card *Requests by model* on the *Dashboard* tab under *Usage* shows how many requests asked for each model, in the same
colours as the card *Cost*. The name is the one the application used, so requests to a route are shown under the route.

### Latency

The card *Latency* on the *Dashboard* tab under *Usage* shows how long requests took, from when the gateway got them until
the whole answer was sent. A long answer therefore takes longer. *Avg* is the average. *P50*, *P95* and *P99* are the times
that 50, 95 and 99 percent of the requests were within.

Live audio, and requests that never reached a provider, are left out.

### Gateway overhead

The card *Gateway overhead* on the *Dashboard* tab under *Usage* shows the part of the time that was the gateway's own: the
latency minus the time spent waiting for providers. Failed attempts at a provider count as the provider's time. It is
normally a small part of *Latency*: a few milliseconds in the tests that Fors is
measured with, while a model takes from tenths of a second up.

### Time to first token

The card *Time to first token* on the *Dashboard* tab under *Usage* shows how long it took before an answer began to appear.
It covers only streamed answers, which arrive piece by piece, as in a chat. This is what a person at a chat notices as
waiting. Failed attempts at other providers are included.

### Throughput

The card *Throughput* on the *Dashboard* tab under *Usage* shows how fast models write: output tokens per second of the
provider's time, over successful requests with output.

### Export CSV

*Export CSV*, at the top of the *Usage* page, downloads the cost per department, team and key as a file for a spreadsheet. It
follows the period and the filters, but not *Outcome* and *Endpoint*. The file is described under
[What is on it](usage-requests.md#export-csv) for the tab *Requests and costs*.

## What you can do here

On the *Dashboard* tab under *Usage* you look for changes and find what is behind them. Every step is a filter, so nothing
you do there affects applications.

### Find out what drives the cost

To find out what drives the cost, start at the *Dashboard* tab under *Usage*:

1. Choose the period, such as *Last 30 days*.
2. Look at the card *Cost* for the day the cost rose, and for the model with the largest part.
3. Click the model's name on the card. All cards now show only that model.
4. Open the tab *Requests and costs*. The period and the filter follow along.
5. Set *Group by* to *Key* to see which application it is.

### Find out why answers are slow

To find out why answers are slow, compare the cards on the *Dashboard* tab under *Usage* for the hours in question:

- *Gateway overhead* is high: the time is spent in the gateway. Give the hours to those who run it.
- *Time to first token* is high but *Gateway overhead* is not: the provider is slow to respond, or requests need several
  attempts. A gateway admin can compare the providers under [Provider stability](provider-stability.md).
- *Latency* is high but *Time to first token* is not: the answers are long, or the model writes slowly. See *Throughput*.

Filter on *Model* to see whether it is only one.

### See why requests fail

To see why requests fail, choose *Show failed requests* on the card *Requests* on the *Dashboard* tab under *Usage*. The list
that opens shows the outcome and the error code of each request.
[When something looks wrong](usage-requests.md#when-something-looks-wrong) for that tab says what to do next.

## When something looks wrong

When a figure on the *Dashboard* tab under *Usage* looks wrong, check the period and the filters first. Filters stay set when
you change tab, and a link from someone else can have filters in it.

### The cost is 0 or too low

If the card *Cost* on the *Dashboard* tab under *Usage* shows 0 or less than expected, a model probably has no price. Its
requests are counted, but cost nothing. A gateway admin sets the price under [Providers & models](/providers?tab=models), and
can then fill in the cost of earlier requests under [Missing costs](/settings/missing-costs). Refused requests cost nothing
either.

### The charts start later than the chosen period

If the *Dashboard* tab under *Usage* says "The charts start on" a date, older requests have been removed by the data
retention. Only monthly totals are kept of them, and those cannot be drawn per day. The tab *Requests and costs* includes the
totals, so its sums can be higher than those of the dashboard. A gateway admin sets how long requests are kept under
[Data retention](/settings/retention).

### No requests match these filters

"No requests match these filters", on the *Dashboard* tab under *Usage*, means that the filters together leave nothing. The
message has a button for each filter that takes it away, one for the last 90 days, and *Clear filters*.

### An application's requests are not there

If an application's requests are missing from the *Dashboard* tab under *Usage*, one of these is the reason:

- The application's team is in a department outside yours.
- Its key is refused: missing, unknown, expired, revoked, disabled or used from an address it does not allow. Such requests
  are not counted as usage. Ask for the error code, and open the key under [Keys](keys.md#why-does-a-key-stop-working).
- It does not call the gateway but the provider directly.

### The two tabs show different numbers of errors

The two tabs of the *Usage* page count errors differently. The share of errors on the card *Requests* leaves out the requests
that the application cancelled. On *Requests and costs*, *Errors* counts every request that did not succeed, the cancelled
ones too.

### A card is empty

A card on the *Dashboard* tab under *Usage* is empty when no request in the period has that figure. "No streamed answers in
this period." means that the applications do not stream. "No answered requests in this period." means that no request reached
a provider, other than live audio: look at the card *Requests* to see whether they were refused.

### A period is too long

"Choose a time range of at most one year.", on the *Usage* page, means that the dates you chose are more than a year apart.
Choose a shorter period, and look at one year at a time.

## Related

- [Usage, Requests and costs tab](usage-requests.md)
- [Provider stability](provider-stability.md)
- [Budgets & alerts](budgets.md)
- [Error codes](../../docs/errors.md)
- [Data retention and request logging](../../docs/data-retention.md)
