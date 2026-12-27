---
title: Provider stability
kind: page
route: provider-stability
policy: admin
topics: [provider-stability]
also: [availability, uptime, latency, response time, slow, reliability, sla, fallback rate, driftsäkerhet, stabilitet, tillgänglighet, svarstid, svarstider, långsam, långsamma svar, leverantör, jämföra leverantörer, vilken leverantör är bäst, fel hos leverantören, felorsak, reservleverantör, tid till första token]
since: 0.18.0
generated: false
---

# Provider stability

The *Provider stability* page shows how often each provider fails and how quickly it starts to answer, over the last day, week
or month.

## What it is for

The *Provider stability* page helps you compare providers and see when a problem began. Use it to decide which provider comes
first in a route, to check whether a provider has got slower, and to have figures when you contact a supplier.

For the state right now, use [Health & operations](ops.md) instead. It looks at the last hour and is where a provider's circuit
is opened and closed. You change nothing on *Provider stability*.

## Who sees it

The *Provider stability* page opens only for the role *Gateway admin*. It covers the requests of all departments. You find it
through the link *Provider stability over time* on [Health & operations](/operations), and under the table of providers on
*Overview*.

## What is on it

The *Provider stability* page has a choice of period, two charts and a table that ranks the providers. The figures are read when
you open the page, change the period or choose *Refresh*.

### Period

The period on the *Provider stability* page is one of three. The choice is kept in the address, so you can bookmark it or send
it to a colleague.

| Period | Points in the charts |
|---|---|
| *Last 24 hours*, chosen from the start | One per hour |
| *Last 7 days*, today included | One per hour |
| *Last 30 days*, today included | One per day, in Swedish time |

### Time to first token p95

The chart *Time to first token p95* on the *Provider stability* page shows how quickly each provider starts to answer. The time
runs from when the gateway sends the request until the provider's first token arrives. Of 100 streamed answers, 95 started at
least this quickly.

The time does not grow with the length of the answer, and does not include the gateway's own time or failed attempts at other
providers. Answers that are not streamed arrive all at once, so they are not counted.

### Provider error rate

The chart *Provider error rate* on the *Provider stability* page shows the share of requests that failed at each provider. The
scale always reaches at least 5 percent, so that a few failures do not fill the chart.

### Reading the charts

In the charts on the *Provider stability* page each provider has a line of its own. A gap means that the provider had nothing to
show for that time, and a dot is a single hour or day with traffic. Choose a provider's name above the chart to bring its line
to the front, and choose it again to let go. *View as table* shows the figures as numbers.

The charts show at most eight providers, the ones with the most requests. The table under them lists all.

### Rank

*Rank*, in the table on the *Provider stability* page, puts the most stable provider first. The order is decided by
*Availability*. When that is equal, the quicker *First token p95* comes first, and then the provider with more requests. A
provider with few requests can rank high by chance, so look at *Requests* too.

A provider that has been deleted is still listed for the time it was used, with "(deleted)" after its name.

### Availability

*Availability*, in the table on the *Provider stability* page, is the share of requests sent to the provider that did not fail
there. It is not a measure of what the applications noticed: when a request fails at one provider and another answers it, it
counts as an error at the first and a success at the second.

It is measured only on real requests. The gateway does not test providers that nobody uses.

### Provider errors

*Provider errors*, in the table on the *Provider stability* page, is the number of requests that the provider is responsible for
having failed:

- It answered with a server error, did not answer in time, or could not be reached.
- It broke off a streamed answer, or its answer could not be read.
- It refused the credential, the account or the model.
- The gateway could not send the request, because the provider's address or stored credential cannot be used.

Not counted are requests that the provider refused because the request itself was wrong, requests that the application
cancelled, and requests that the gateway refused. A rate limit counts only when it was the last attempt, so that the request
failed.

### Why

*Why*, in the table on the *Provider stability* page, lists the causes of the failed attempts, the most common first.

| Cause | Meaning |
|---|---|
| *Credential rejected* | The provider does not accept the stored credential. |
| *Out of credit* | The account has no credit left or has reached its spending limit. |
| *Access denied* | The credential works, but may not use this model. |
| *Model not found* | The provider does not have the model. |
| *Rate limited* | The provider got more requests than it allows. |
| *Timeout* | The provider did not answer in time. |
| *No connection* | The provider could not be reached, or the connection broke. |
| *Server error* | The provider answered with an error of its own. |
| *Unreadable answer* | The answer was not in a form the gateway could read. |
| *Not sent (configuration)* | The gateway could not send the request, because the provider's address or stored credential cannot be used. |

The numbers do not have to add up to *Provider errors*. *Why* also counts rate limits that another provider took care of, but not
streamed answers that broke off.

### Requests

*Requests*, in the table on the *Provider stability* page, is how many requests were sent to the provider in the period. Those
that failed there and were then answered by another provider are included. One request from an application can therefore count at
several providers.

### First token p50 and p95

*First token p50* and *First token p95*, in the table on the *Provider stability* page, are the times to the first token over the
whole period. Half of the streamed answers started within the p50 time, and 95 of 100 within the p95 time. When p50 is low and
p95 is high, the provider is usually quick but sometimes very slow. A dash means that it streamed no answers.

### Fallback rate

*Fallback rate*, in the table on the *Provider stability* page, shows how often the provider had to step in: the share of its
requests where an earlier attempt had failed. A high rate at one provider says that another one before it in the routes is
failing. A second try at the same provider counts too, so a provider without any reserve can also have a rate above zero.

While a provider's circuit is open, requests go straight to the next one. They are then not counted as fallbacks.

## What you can do here

On the *Provider stability* page you compare providers and trace problems back in time.

### Find out when a problem began

To find out when a provider started to fail or slow down, use the charts on the *Provider stability* page:

1. Choose *Last 7 days*, or *Last 30 days* if the problem is older.
2. Choose the provider's name above the chart to bring its line to the front.
3. Point at the place where the line rises, and read the time.
4. Look at *Why* in the table for the cause.
5. Open [Usage](/usage?tab=requests) and filter by the provider to see the requests from that time. A request that another
   provider then answered is listed under that provider.

### Choose which provider comes first in a route

To choose the first provider in a route, compare the ones that offer the same model:

1. Choose *Last 30 days* on the *Provider stability* page.
2. Compare *Availability* and *First token p95*. Leave out providers with few *Requests*.
3. Open the route on [Routes](/routes) and give the best one the first priority. Keep the others after it, so that they take over
   when the first one fails.

## When something looks wrong

High error figures on the *Provider stability* page do not always reach the applications, because another provider may have
answered instead.

### A provider has low availability

If a provider has low *Availability* on the *Provider stability* page, *Why* says what to do:

- *Credential rejected* or *Not sent (configuration)*: save a new credential, or correct the address, on
  [Providers & models](/providers).
- *Out of credit*: add credit at the provider. See
  [Use a provider again at once](ops.md#use-a-provider-again-at-once).
- *Access denied* or *Model not found*: the account may not use the model, or the model has been retired. Replace it in the
  routes. See [Model availability](../../docs/model-availability.md).
- *Timeout*, *No connection* or *Server error*: the fault is at the provider or in the network on the way. Contact the supplier,
  and see that the routes have another provider to use.

### Answers are slow but the provider looks quick

If people wait long while *First token p95* on *Provider stability* is low, the provider is not slow to start. The answers may be
long, or requests may fail at another provider first: look at the *Fallback rate*. The dashboard under [Usage](/usage) shows the
time to first token as the application sees it, with failed attempts included.

### A provider is missing from the page

*Provider stability* lists only providers that had traffic in the chosen period. Choose a longer period. If the provider is still
missing, no requests have been sent to it: check that a route uses it, and that it is not disabled or drained on
[Providers & models](/providers).

### Many rate limits but a good availability

If *Why* shows many cases of *Rate limited* while *Availability* is high, the provider sets a quota and other providers take the
rest. That is often how it is meant to work. If you want more requests to go to the provider, ask the supplier for a higher
quota.

## Related

- [Health & operations](ops.md)
- [Routes](routes.md)
- [Providers](providers-providers.md)
- [Usage dashboard](usage-dashboard.md)
- [Model availability](../../docs/model-availability.md)
- [Runbook](../../docs/runbook.md#health-and-troubleshooting)
