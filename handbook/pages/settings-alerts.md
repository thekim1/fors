---
title: Settings, Alerts
kind: page
route: settings/alerts
policy: admin
topics: [settings, alerts]
also: [larm, varning, varningar, avisering, notis, meddelande i teams, larm till teams, larm till slack, webhook, budgetlarm, testlarm, skicka test, larmet kommer inte fram, inget meddelande i teams, får inga larm, leverantör slut på kredit]
since: 0.18.0
generated: false
---

# Settings, Alerts

*Alerts*, under *Settings*, shows whether the gateway sends messages to a Teams or Slack channel, or to a system of your own,
and lets you send a test.

## What it is for

*Alerts* is for finding out quickly that something needs attention, without having the admin console open. The gateway sends
an alert for two things:

- **Budgets**: a department, team or key passes one of its budget's thresholds. The alert comes once per threshold and
  period.
- **Providers**: a provider rejects its credential or is out of credit. The alert comes at most once a day for each provider
  and cause. It starts over when a new credential is saved or the provider's circuit is closed.

An alert holds names and amounts, never prompts, answers or credentials. Everyone in the channel can read the names of your
departments, teams, keys and providers.

For email, and for more kinds of event, see [Email notifications](settings-email.md). Both can be used at the same time.

## Who sees it

*Alerts*, like all of *Settings*, opens only for a *Gateway admin*. The address the alerts go to is not set in the admin
console but where Fors is deployed, by whoever runs it. The address can hold a secret, so nobody can see it on the page.

## What is on it

*Alerts* has a status, a description of what is sent, and the button *Send test alert* when alerts are on.

### Status

The status at the top of *Alerts* says what the gateway is set up to do:

| Status | Meaning |
|---|---|
| *On, to Teams* | Alerts are sent as messages for a Teams channel. |
| *On, to Slack* | Alerts are sent as messages for a Slack channel. |
| *On, as JSON* | Alerts are sent as plain data, for a system of your own. |
| *Off* | The gateway has no address to send to. |
| *Unknown: the gateway did not answer* | The admin console could not ask the gateway. |

A status that is on says that there is an address, not that messages arrive. Send a test to find out.

### Send test alert

*Send test alert*, under *Alerts*, makes the gateway send a message at once. It is there when alerts are on. In Teams and
Slack the message is called "Test alert from Fors". The page then says how the receiver answered. Each test is recorded in
the audit log.

### Try again

*Try again*, under *Alerts*, is shown when the gateway did not answer. It asks the gateway for its status once more.

## What you can do here

Under *Alerts* you check that alerts reach their channel. Turning them on, or changing where they go, is done where Fors is
deployed.

### Turn on alerts to Teams or Slack

To turn on alerts to a Teams or Slack channel, you need the help of whoever runs Fors:

1. Create an address for the channel, as
   [Get an address from Teams or Slack](../../docs/alerts.md#1-get-an-address-from-teams-or-slack) describes. Treat it as a
   password: anyone who has it can post in the channel.
2. Let whoever runs Fors set `FORS_ALERT_WEBHOOK_URL` to the address and `FORS_ALERT_WEBHOOK_FORMAT` to `Teams` or `Slack`,
   and deploy again.
3. Open [Alerts](/settings/alerts). The status is *On, to Teams* or *On, to Slack*.
4. Choose *Send test alert*, and check that the message arrived in the channel.

The thresholds for budgets are set on each budget, under [Budgets & alerts](/budgets).

## When something looks wrong

An alert is sent once, and the receiver has 5 seconds to answer. When alerts do not arrive, send a test first: the page says
what went wrong.

### The status is Off although an address was set

When *Alerts* shows *Off*, the gateway has no address. Check that the name `FORS_ALERT_WEBHOOK_URL` is spelt right, that it
is set for the gateway, and that the gateway was started again afterwards.

### The receiver did not answer

"The receiver did not answer within 5 seconds. Check the address, and that the gateway may reach it through the firewall." is
usually about a firewall. It is the gateway that must reach the address, not your browser. The message is also shown when the
connection fails at once, for example because the host name is wrong. The
[firewall request](../../docs/network-and-ports.md#gateway) says what to open.

### The receiver refused the test alert

"The receiver refused the test alert" comes with a number that says why:

| Number | What to do |
|---|---|
| 400 | Check the format. It is probably set for another receiver. |
| 401 or 403 | In Teams, the workflow expects the sender to sign in: use the template the guide names. In Slack, the app was removed or turned off. |
| 404 or 410 | The channel, workflow or address is gone. Make a new address. |

### The test was accepted but nothing arrived

If *Alerts* says "The receiver accepted the test alert. Check that the message arrived." and the channel is empty, the
problem is on the other side. Teams accepts a message first and posts it afterwards. Open the workflow's run history in the
Workflows app in Teams. A workflow belongs to a person, and can stop when that person leaves.

### The gateway did not answer

*Unknown: the gateway did not answer* means that the admin console could not reach the gateway, or that the gateway is older
than 0.16.0. Choose *Try again*, and look at [Health & operations](/operations). If the gateway stops answering after you
opened *Alerts*, a test fails with "The gateway could not be reached, or it runs an earlier version."

### A real alert never came

If the test works but an alert is missing, look under [Budgets & alerts](/budgets) and at *Needs attention* on [Overview](/).
A budget alert is listed there even if the message was not delivered, and is not sent again. A provider alert that was not
delivered is tried again when a request fails there after 15 minutes. If it was delivered, the next one for the same cause
comes after a day.

## Related

- [Alerts in Teams and Slack](../../docs/alerts.md)
- [Settings, Email notifications](settings-email.md)
- [Budgets & alerts](budgets.md)
- [Needs attention items](../reference/attention.md)
- [Health & operations](ops.md)
