---
title: Usage, Requests and costs tab
kind: page
route: usage?tab=requests
policy: read
topics: [usage]
also: [request id, x-request-id, request log, lookup, chargeback, cost per team, csv, excel, error code, anrop, anropslogg, begäran, kostnad per avdelning, kostnad per team, internfakturering, fördela kostnader, exportera, excel-fil, felkod, felsöka anrop, hitta ett anrop, misslyckade anrop, varför misslyckades anropet, anropet finns inte, kostnaden saknas]
since: 0.18.0
generated: false
---

# Usage, Requests and costs tab

The *Requests and costs* tab of the *Usage* page shows what departments, teams, keys and models have used and cost, and lists
every request.

## What it is for

The *Requests and costs* tab under *Usage* answers two kinds of question. The table at the top says who used what and what it
cost, for follow-up and for charging departments. The list under it shows each request, for finding out why one failed.

For each request the gateway keeps facts such as time, key, model, tokens, cost and outcome. It never keeps the prompt or the
answer, so nobody can read here what a person asked.

For charts over time, use the other tab. See [Usage, Dashboard tab](usage-dashboard.md).

## Who sees it

The *Requests and costs* tab under *Usage* opens for the roles that may read usage. They can all export and look up requests,
and nobody can change anything.

| Role | Requests | Filters |
|---|---|---|
| *Gateway admin* | All departments | All |
| *Department admin* | Their own departments | All but *Provider* |
| *Viewer* | Their own departments | All but *Provider* and *Key* |
| *Team admin* | None | The page is not in the menu. |

A department admin or viewer can still limit the page to one provider or key, by a click on its name in the table. Opening
the list of requests is itself recorded as a [security event](../reference/security-events.md#2006-admindataread).

## What is on it

The *Requests and costs* tab under *Usage* has the button *Export CSV*, a period and filters, four totals, a table with the
usage of each department, team or other group, and the list of requests.

### Filters

The period and the filter box on the *Requests and costs* tab under *Usage* limit everything on it: the totals, the table,
the list and the export. The period is the last 7 days until you choose another, and at most a year. The filters are
*Department*, *Team*, *Model*, *Key* and *Provider*. *Model* is the name the application asked for, which may be a route.

They are shared with the *Dashboard* tab and kept in the address, so a view can be bookmarked or sent to a colleague. The
dashboard's filter *Endpoint* does not exist here and is removed, with the message "Endpoint filter removed: requests and
costs cannot be filtered by endpoint."

### Totals

The four totals on the *Requests and costs* tab under *Usage* are for the period and the filters: *Requests*, *Cost* in US
dollars, *Tokens*, which is input and output together, and *Errors*, which is every request that did not succeed, those the
application cancelled included. *Show failed requests* sets *Outcome* to *All errors* and goes to the list.

The totals always count all requests, whatever *Outcome* is set to.

### Group by

*Group by*, on the *Requests and costs* tab under *Usage*, chooses what each row of the table adds up: *Department*, which it
starts with, *Team*, *Key*, *Model*, *Provider* or *Day*.

- Click a name to filter the whole tab on it, and then group by something else to go deeper.
- Click a number under *Errors* to list those failed requests.
- The provider "-" stands for requests that never reached a provider, most often because the gateway refused them.
- A key that has been rotated has two rows, one for the old key and one for the new.

### Outcome

*Outcome*, at the list of requests on the *Requests and costs* tab under *Usage*, chooses which requests are listed. It does
not change the totals or the table above.

| Outcome | Means |
|---|---|
| *Success* | The application got an answer. |
| *Provider error* | The provider failed or refused the request, or something failed in the gateway. |
| *Over budget* | A budget was used up. |
| *Rate limited* | The key was over one of its limits. |
| *PII blocked* | Personal data was found, and the key's PII policy is *Block*. |
| *Rejected* | The gateway refused the request for another reason. The error code says which. |
| *Cancelled* | The application hung up before the answer was complete. |

*All errors* is all of them but *Success*.

### Requests

The list *Requests* on the *Requests and costs* tab under *Usage* has the newest request first and 50 per page. It is called
*Failed requests* while *Outcome* shows failures. A click on a row opens the request's details.

| Column | Shows |
|---|---|
| *Request* | The request's id |
| *Time* | When the gateway was done with the request, in Swedish time |
| *Key* | The key, its team and its department |
| *Cost* | What it cost in US dollars |
| *Outcome* | How it ended, its HTTP status, and the error code if there is one |

### Look up

*Look up*, at the list of requests on the *Requests and costs* tab under *Usage*, opens one request by its id. Paste the id
in *Request ID* and choose *Look up*. The id begins with `req_`. Applications get it in the header `x-request-id` of every
answer, and as `request_id` in an error.

The search does not depend on the period and the filters. It finds only requests in the departments you may see.

### Request details

The details of a request open at the side of the *Requests and costs* tab under *Usage*. Some rows are there only when they
have something to show.

| Part | Shows |
|---|---|
| *Request* | Time, outcome and status, *Endpoint*, whether the answer was *Streamed*, *Error code*, the kinds of personal data under *PII found*, and what the *Content guard* flagged |
| *Owner* | The key, team and department |
| *Routing* | The model that was asked for, the *Routing rule* that decided, the *Provider* and the *Upstream model* that got the request, and *Fallbacks*: how many attempts came before the last one |
| *Cost and speed* | Tokens, cost and times |

*Made through* is shown when an integration made the request, and is the id of the integration's own key. *Run* is an id that
the application sent, to tie the requests of one job together.

The address names the open request, so you can copy it and send it to a colleague who may see the same department.

### Cost and speed

*Cost and speed*, in the details of a request on the *Requests and costs* tab under *Usage*, says what the request used:

- *Input tokens* and *Output tokens* are all that was sent and answered. *Cached input*, *Written to cache*, *Audio input*,
  *Reasoning* and *Audio output* are parts of them, not additions.
- *Latency* is the whole time, until the answer was sent. For live audio it is the length of the session.
- *Provider time* is the time spent waiting for providers, and *Gateway overhead* the rest.
- *Time to first token* is how long the application waited for a streamed answer to begin. *Provider first token* is the part
  of it that the answering provider took.

### Export CSV

*Export CSV*, at the top of the *Usage* page, downloads the file `anvandning.csv`, with what each key used and cost. All who
can open the page may use it, for the departments they see. Each export is recorded in the audit log.

- It covers the period and the filters, but not *Outcome* and, on the *Dashboard* tab, not *Endpoint*.
- The columns are cost centre, department, team, key, requests, tokens and cost in US dollars, with Swedish headings.
- It is made for a Swedish Excel: semicolons between the columns and a decimal comma.
- Keys with the same name in the same team are added up in one row.

## What you can do here

On the *Requests and costs* tab under *Usage* you follow up costs and investigate single requests. Nothing you do there
affects applications.

### Find out why a request failed

To find out why a request failed, look at it on the *Requests and costs* tab under *Usage*:

1. Ask for the request's id, paste it in *Request ID* and choose *Look up*. Without an id, set the filter *Key* to the
   application's key, choose the period, and set *Outcome* to *All errors*.
2. Open the request and read *Outcome* and *Error code*.
3. Find the code under [Error codes](../../docs/errors.md), which says what it means and what to do.
4. If the outcome is *Provider error*, look at *Provider*, and at whether other requests to it fail too.

If the code is about the key's own rules, such as `model_not_allowed`, the page for
[Keys](keys.md#why-are-requests-refused-although-the-key-is-active) says which field to look at.

### See what each department costs

To see what each department costs, use the *Requests and costs* tab under *Usage*:

1. Choose the period, such as *This month*, or your own dates for a month that has ended.
2. Let *Group by* be *Department*. Each row shows the requests, tokens and cost.
3. Click a department, and set *Group by* to *Team* or *Key* to see what the cost consists of.
4. Choose *Export CSV* for a file with the cost centres, to use as a basis for charging.

### List an application's failed requests

To list one application's failed requests, open the *Requests and costs* tab under *Usage*, set *Group by* to *Key* and click
the number under *Errors* in the application's row. The list then shows only that key's failed requests. Copy the address to
send the list to someone.

## When something looks wrong

When something on the *Requests and costs* tab under *Usage* looks wrong, check the period, the filters and *Outcome* first.
They stay set when you change tab, and links from other pages set them.

### A request cannot be found

"The request does not exist.", when you look up a request on the *Requests and costs* tab under *Usage*, has one of these
reasons:

- It belongs to a department you may not see. Ask a gateway admin.
- The key was refused: `invalid_api_key`, `key_expired`, `key_revoked`, `key_disabled`, `address_not_allowed` or
  `integration_only`. Such requests are not recorded as usage.
- It is still running, or has just ended. Try again in a moment.
- It is older than the data retention keeps.
- The id is not complete, or is the provider's own id. The gateway's ids begin with `req_`.

### An application fails but has no failed requests

If an application says that it fails, but the *Requests and costs* tab under *Usage* shows no failed requests for its key,
its requests do not get past the check of the key, or never reach the gateway. Ask for the error code. If it is about the
key, see [Why does a key stop working?](keys.md#why-does-a-key-stop-working) If there is no code, check the address the
application calls.

### The cost of a request is 0

If the cost of a request on the *Requests and costs* tab under *Usage* is 0, look at its outcome and model:

- The gateway refused it before a provider got it, or every provider failed: then nothing is charged.
- It succeeded, but its model had no price at the time. A gateway admin sets the price under
  [Providers & models](/providers?tab=models), and fills in the earlier requests under
  [Missing costs](/settings/missing-costs).
- The model's price is 0, as it can be for models you run yourself.

A cancelled request can have a cost, because the provider had started to work on it.

### Older usage is only shown per month

"Usage before … is only kept as monthly totals", on the *Requests and costs* tab under *Usage*, means that the period reaches
back to requests that the data retention has removed. Their sums are kept per month. Such a month counts in full, even if the
period starts in the middle of it, and by *Day* it is one row that cannot be clicked. Its requests can no longer be listed or
looked up. A gateway admin sets the time under [Data retention](/settings/retention).

### The days do not match the chart

The rows for *Day* on the *Requests and costs* tab under *Usage* follow UTC, but the charts on the *Dashboard* tab follow
Swedish time. A request made just after midnight in Sweden is therefore in the row of the day before. For the exact sum of a
Swedish day, choose that day as the period and read the totals.

## Related

- [Usage, Dashboard tab](usage-dashboard.md)
- [Error codes](../../docs/errors.md)
- [Keys](keys.md)
- [PII incidents](pii-incidents.md)
- [Budgets & alerts](budgets.md)
- [Data retention and request logging](../../docs/data-retention.md)
- [Requests from before a model had a price](../../docs/providers-and-models.md#requests-from-before-a-model-had-a-price)
