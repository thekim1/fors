---
title: Settings, Missing costs
kind: page
route: settings/missing-costs
policy: admin
topics: [settings]
also: [recalculate cost, backfill, unpriced, zero cost, saknade kostnader, kostnad saknas, fylla i kostnader, räkna om kostnad, efterhandsberäkna, modell utan pris, kostnaden är noll, gratis anrop, fel kostnad i rapporten]
since: 0.18.0
generated: false
---

# Settings, Missing costs

*Missing costs* under *Settings* finds requests that were recorded with no cost because their model had no price, and fills
in the cost.

## What it is for

*Missing costs* under *Settings* corrects the cost of earlier requests. A request to a model without a price is recorded with
the cost 0. When you add the price later, earlier requests are not changed by themselves, so reports show too low a cost.
Here you fill in what is missing.

Only a cost of 0 is filled in. A cost that was already charged never changes, so this does not correct a price that was
wrong.

## Who sees it

Only a *Gateway admin* can open *Settings* and fill in costs. Other roles do not have it in the menu, but they see the new
costs in the reports they can open.

## What is on it

*Missing costs* under *Settings* has a period, the button *Find missing costs* and, after a search, a table of the models
with missing costs.

### Period

The period on *Missing costs* under *Settings* is the last 30 days from the start. You can also choose the last 90 days, this
month, or dates of your own with *From*, *To* and *Use these dates*. A search can cover at most one year, or the answer is
"Choose a time range of at most one year." If you change the period, search again.

Data that has been removed by [data retention](/settings/retention) cannot be searched. The text under the table says which
dates were searched.

### Find missing costs

*Find missing costs*, on *Missing costs* under *Settings*, searches the period and shows the result. It changes nothing. The
table has one row per model:

| Column | Shows |
|---|---|
| *Model* | The model and its provider, with a box that is ticked from the start. "before its first price" says how many of the requests were made before the model had any price. |
| *Requests* | How many requests lack a cost. |
| *Missing cost* | What they would have cost, in US dollars. |

The cost is counted at the price that applied when the request was made. For a request from before the model's first price,
that first price is used.

### Fill in the costs

The button under the table on *Missing costs* says how many costs it fills in, for the ticked models. It asks first, and
*Fill in costs* does it. This cannot be undone.

Reports and the budget pages show the added cost at once. Budget limits do not count it in the current period, so no key is
stopped for what it used earlier. A budget can therefore show more spent than its limit counts. The period, the models, the
number of requests and the sum are recorded in the audit log.

### What is not included

*Missing costs* under *Settings* leaves some requests out:

- Requests to a model that still has no price, or only a price with a date in the future.
- Requests made while the model had the price 0. That is a price, and they stay free.
- Live audio sessions, and requests that only count tokens.
- Requests to a model that has been deleted.
- Months that are only kept as monthly totals.

For requests from before version 0.16.0 the cost can be too low, because some of what they used was not recorded.

## What you can do here

On *Missing costs* under *Settings* you fill in costs after a model has got its price.

### Fill in costs after adding a price

To fill in the cost of requests made before a model had a price:

1. Add the price to the model under [Providers & models](/providers?tab=models), and check that it is right. The costs you
   fill in cannot be corrected here afterwards.
2. Open *Missing costs* under *Settings* and choose a period that covers the time without a price.
3. Choose *Find missing costs*.
4. Untick models that were meant to be free then.
5. Choose the button under the table, read what will happen, and choose *Fill in costs*.
6. Wait while the costs are filled in. The page then searches again, and the models you filled in are gone from the table.

## When something looks wrong

If the result of a search on *Missing costs* is not what you expect, first check the period and then the model's price
history.

### No costs are found although the cost is 0

"No costs are missing in this period." can be shown although reports have requests without a cost. The model may have no
price that applies yet: see *Price history* on the model. Otherwise the requests are outside the period, or are of a kind
that is not included, such as requests made while the price was 0.

### Filling in stopped halfway

If filling in stops with an error, what has been filled in so far is kept. Choose *Find missing costs* again: the table shows
what is left. A request is never charged twice, since only a cost of 0 is filled in.

## Related

- [Settings, Model prices](settings-model-prices.md)
- [Providers & models, Models](providers-models.md)
- [Budgets & alerts](budgets.md)
- [Needs attention items](../reference/attention.md#no-price)
- [Requests from before a model had a price](../../docs/providers-and-models.md#requests-from-before-a-model-had-a-price)
