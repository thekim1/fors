---
title: Budgets & alerts
kind: page
route: budgets
policy: manage
topics: [budgets, alerts]
also: [spending limit, cost limit, quota, token quota, alert, threshold, budget, budgetar, budgettak, kostnadstak, kostnad, kostnader, kvot, tokenkvot, larm, varning, varningar, larmnivå, gräns, höja budgeten, budgeten är slut, budgeten är förbrukad, pengarna är slut, kvittera larm, bekräfta larm, period, månadsbudget, anrop nekas, för dyrt]
since: 0.18.0
generated: false
---

# Budgets & alerts

The *Budgets & alerts* page limits what departments, teams and keys can spend. A budget warns when it is close to its limit,
and refuses requests when it is used up.

## What it is for

The *Budgets & alerts* page is where you make sure that costs do not run away. A budget has an owner, a limit and a period.
The owner is a department, a team or a key. Every request counts against all the active budgets above it: those of its key,
its team and its department. If one of them has no room left, the request is refused with `budget_exceeded`, whatever the
others allow.

There are two kinds. A cost budget counts US dollars. A token quota counts tokens, and is for models that cost nothing, such
as on-prem ones, whose capacity has to be shared.

An owner without a budget has no limit of its own.

## Who sees it

The *Budgets & alerts* page opens for gateway admins and department admins. Both can add, change and delete budgets and
acknowledge alerts, but not for the same owners.

| Role | Budgets and alerts on the page |
|---|---|
| *Gateway admin* | All |
| *Department admin* | Those of their own departments, and of the teams and keys in them. That includes the department's own budget. |
| *Viewer* and *Team admin* | None. The page is not in the menu. |

[Roles and what they can open](../reference/roles.md) describes the roles.

## What is on it

The *Budgets & alerts* page has the open alerts at the top and the table of budgets below. *New budget* opens an empty form,
and a click on a row opens the form for that budget. The filter *Owner* shows only the budgets of departments, teams or
keys.

### Open alerts

*Open alerts* on the *Budgets & alerts* page lists the alert levels that have been passed and that nobody has acknowledged,
newest first. Each says whose budget it is, which level it passed, and how much was used of the limit at that time.

*Acknowledge* takes the alert away for everyone, here and under *Needs attention* on *Overview*, and is recorded in the
audit log. It does not change the budget: requests are still refused if it is used up. An alert from an earlier period stays
until someone acknowledges it.

### Columns

The table on the *Budgets & alerts* page has one row per budget.

| Column | Shows |
|---|---|
| *Owner* | The name, and whether it is a department, a team or a key. It also says if it is a token quota, or inactive. |
| *Period* | How often the budget starts over. |
| *Used* | The share that is used in the current period. The marks on the bar are the alert levels. |
| *Used / limit* | The amount used and the limit, in US dollars or tokens. |
| *Resets* | The date the next period starts. An hourly budget starts over at the next whole hour. |

Amounts are estimates from recorded usage and the prices in Fors, not invoices.

### Applies to

*Applies to*, in the form for a budget, is the kind of owner: *Department*, *Team* or *Key*. The field below it is the owner
itself, which you find by typing its name.

- A department's budget covers all its teams and their keys.
- A team's budget covers all its keys.
- A key's budget covers the key and the keys that replace it when it is rotated, so a rotation does not start it over.

Budgets do not have to add up. The teams' budgets can together be larger than the department's, and the first one that is
used up stops the requests.

### Counts

*Counts*, in the form for a budget, says what the limit is in.

- *Cost (USD)* counts what the requests cost, by the prices of the models. It is the choice for a new budget. A model
  without a price counts as 0, so a cost budget does not limit it.
- *Tokens* counts tokens in requests and answers together. Use it for models that cost nothing.

An owner can have both kinds at the same time.

### Limit

*Limit (USD)* or *Limit (tokens)*, in the form for a budget, is how much can be used in one period. It must be above 0. The
highest is 1,000,000,000 US dollars or 1,000,000,000,000 tokens. Tokens are whole numbers. Dollars can have two decimals,
with a comma or a point.

Prices and budgets are in US dollars, so what a budget allows does not change with the exchange rate.

### Counts requests to

*Counts requests to* is shown in the form when *Counts* is *Tokens*. *All models* is the choice for a new quota. The others
count only the requests that are handled in one place: on-prem, in the EU or externally. "On-prem models only" is the usual
way to share a server of your own.

When such a quota is used up, requests that could go to a model in that place are refused, also when the route has models
elsewhere. Requests that can only go to other places are not affected.

### Period

*Period*, in the form for a budget, is how often the budget starts over: *Hourly*, *Daily*, *Weekly*, *Monthly*, *Quarterly*
or *Yearly*. *Monthly* is the choice for a new budget. Periods follow the calendar in Swedish time: a week starts on Monday,
a month on the first. What is left over is not moved to the next period.

A budget made or turned on in the middle of a period counts what the owner has used since the period started, also while the
budget was off.

An owner can have one cost budget per period, for example one per day and one per month. It can have one token quota per
period and choice in *Counts requests to*.

### Alert levels

*Alert levels (%)*, in the form for a budget, are the percentages of the limit that raise an alert. Write whole numbers from
1 to 100 with commas between them. A new budget has 50, 80 and 100. At least one is needed. The levels only warn: requests
are refused at the limit, whatever the levels are.

Each level raises one alert per period. If you raise the limit, levels that have already raised an alert do not do it again
until the next period.

Requests are often refused just before 100 percent, so include a level such as 90 to be warned in time.

### Active

*Active*, in the form for a budget, is on for a new budget. Turn it off to keep the budget and its settings without using
it. An inactive budget refuses no requests and raises no alerts. The table says *Inactive* under its owner.

## What you can do here

On the *Budgets & alerts* page you set limits, raise them when they are too low and take care of alerts. A change reaches
the gateway within seconds and is recorded in the audit log.

### Set a budget

To limit what a department, a team or a key can spend:

1. Choose *New budget*.
2. Choose what it *Applies to*, and search for the owner in the field below.
3. Choose what it *Counts*, and enter the limit.
4. Choose the *Period*.
5. Check the *Alert levels (%)*. Add 90 if you want a warning just before requests are refused.
6. Choose *Create budget*. It is shown in the table with what is already used in the period.

If more than the limit is already used, requests are refused at once. A cost budget for a key can also be set in the key's
panel on the [Keys](/keys) page.

### Raise a budget that is used up

To let requests through again before the period ends, raise the limit:

1. Click the budget in the table.
2. Enter a higher limit and choose *Save budget*.

Requests are accepted again within seconds, if no other budget is in the way. Check the budgets of the key, its team and its
department: all of them must have room. The next period starts with the higher limit too, so lower it later if it was only
for now.

### Share an on-prem server

To stop one team from using all the capacity of an on-prem server, give each team a token quota:

1. Choose *New budget*, and choose the team.
2. Under *Counts*, choose *Tokens*, and enter the limit.
3. Under *Counts requests to*, choose "On-prem models only".
4. Choose a short *Period*, such as *Hourly* or *Daily*, so that a team that has used its share does not wait long.
5. Choose *Create budget*.

A quota counts over the whole period. To stop one application from filling the server at a given moment, set
[*Requests at once*](keys.md#limits) on its key. That limit is for each key, and a team has none of its own.

### Take care of an alert

When an alert is open on the *Budgets & alerts* page, first find out why:

1. Look at the budget in the table, and at how long it is until it resets.
2. Look at [Usage](/usage) to see which key or model the cost comes from.
3. Raise the limit, ask the team to use less, or let it be.
4. Choose *Acknowledge*.

### Get told about alerts

Alerts can also come to you. They are shown under *Needs attention* on *Overview* for everyone who can see the budget. For
email, a department admin chooses *Email notifications* on their department under [Organisation](/organisation), and a
gateway admin makes lists of recipients under [Settings](/settings/email). Alerts can also go to a channel in
[Teams or Slack](../../docs/alerts.md).

### Remove a budget

To remove a budget, click it in the table, choose *Delete budget…* in the menu at the bottom of the form, and then
*Delete budget*. The owner's spending is then no longer limited by it. Recorded usage is kept. Alerts that the budget has
already raised stay under *Open alerts* until someone acknowledges them. If you may need the budget again, turn off *Active*
instead.

## When something looks wrong

Problems on the *Budgets & alerts* page are mostly about requests that are refused, or alerts that come late or not at all.

### Requests are refused with budget_exceeded

The error `budget_exceeded` means that a budget has no room for the request. The message says which, for example "The team's
budget (USD 500 per month) is used up. Contact the budget owner." Find that budget on the *Budgets & alerts* page and raise
its limit, or wait until it resets. A message about a token quota means that tokens are counted, not cost.

The application should not try again before that.

### Requests are refused before the budget is full

Requests can be refused although a budget shows less than 100 percent. The gateway sets aside what a request may cost before
it is sent, counted on the longest answer it asks for (1,024 tokens if it does not say, unless the deployment has set
another number), and gives back what was not used. If that amount does not fit in what is left, the request is refused.
Requests that are running at the same time have amounts set aside too.

A small request may still get through. If it happens often far below the limit, the application asks for very long answers:
lower the *Max output tokens* on its key or team, or raise the budget.

### No alert came

If a budget passed a level without an alert on the *Budgets & alerts* page, check these:

- The alert is made from recorded usage, so it can take some ten seconds.
- The level has already raised an alert in this period, and someone has acknowledged it. The limit may have been raised
  after that.
- The level is 100, and requests were refused just before it. Add a lower level, such as 90.
- The level is not among the *Alert levels (%)* of the budget.
- The budget is inactive.

If the alert is here but no email came, check that emails are turned on for the department, as
[Get emails about a department](organisation.md#get-emails-about-a-department) says. A gateway admin can also look at the
settings for [email](/settings/email), and for [alerts](/settings/alerts) to Teams or Slack.

### The amount used looks too low

If a budget shows less than you expect, the models may have no price: they then count as 0. A gateway admin sees them as
*No price* under *Needs attention* on *Overview*. Check also that the budget is for the right owner and period, and, for a
token quota, what it counts under *Counts requests to*. Amounts are estimates and can differ from the provider's invoice.

### The budget cannot be saved

When the form for a budget cannot be saved, the message says why:

| Message | What to do |
|---|---|
| "There is already a budget for the same period. Change the existing budget." | Close the form and click the owner's other budget in the table. It can be an inactive one. |
| "There is already a token quota for the same period and residency. Change the existing one." | Change that quota, or choose another *Period* or another choice in *Counts requests to*. |
| "The budget's owner does not exist." | The owner is gone, or it is outside your departments. Choose another. |
| "Someone changed this, after you opened it. Nothing was saved." | Choose *Load the new values* and make your change again. What you typed is replaced. |

A gateway admin sees the name of the person who changed the budget.

## Related

- [Keys](keys.md#budgets)
- [Organisation](organisation.md)
- [Needs attention items](../reference/attention.md#budget-alert)
- [Error codes](../../docs/errors.md#limits-and-budget)
- [Email notifications](../../docs/email-notifications.md)
- [Alerts in Teams and Slack](../../docs/alerts.md)
