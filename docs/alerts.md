# Alerts in Teams and Slack

*From 0.16.0*

Fors can send a message to a Teams or Slack channel when something needs attention:

- **Budgets:** a department, team or key passes one of its budget's thresholds. Once per threshold in each budget period. Requests are refused when what they may cost no
  longer fits in the budget, which is often just below 100 %, so have a threshold such as 90 to know before that.
- **Provider accounts:** a provider rejects its stored credential or is out of credit, also while a fallback still answers. At most once
  per provider and cause in 24 hours, and again if a new credential fails too.

A message holds names and amounts. In a Teams or Slack channel it also has a link to the admin console. It never holds prompts, answers, credentials or a provider's error
text. The channel is outside Fors, though: everyone in it sees the names of your departments, teams, keys and providers.

To send email instead, or be told about more than this, see [Email notifications](email-notifications.md).

## 1. Get an address from Teams or Slack

**Teams**

1. Open the **Workflows** app and search for the template **Send webhook alerts to a channel**. The templates that take alerts from specific
   people or from an organisation expect the sender to sign in, which Fors does not do.
2. Choose the team and channel, and save.
3. Copy the webhook address.

A workflow belongs to a person, not to the team: add a co-owner, or the messages can stop when that person leaves.

**Slack**

1. Create an app for your workspace at <https://api.slack.com/apps>.
2. Open **Incoming Webhooks** and turn on **Activate Incoming Webhooks**.
3. Choose **Add New Webhook to Workspace**, pick the channel and copy the address.

## 2. Give it to Fors

Anyone who has the address can post in the channel, so treat it as a password.

| Installation | Address | Format |
|---|---|---|
| Portainer | `FORS_ALERT_WEBHOOK_URL` in the stack's environment variables | `FORS_ALERT_WEBHOOK_FORMAT` in the same place |
| Docker Compose | The file `deploy/secrets/gateway/Gateway__AlertWebhookUrl`, readable by uid 1654, or `FORS_ALERT_WEBHOOK_URL` in `deploy/.env` | `FORS_ALERT_WEBHOOK_FORMAT` in `deploy/.env` |
| Kubernetes | `Gateway__AlertWebhookUrl` in the secret `fors-gateway-secrets` | `Gateway__AlertWebhookFormat` in `fors-gateway-config` |

The format is `Teams`, `Slack` or `Json` (the default). A Portainer stack from before 0.16.0 needs the new stack file, since the variables
are not in the old one. Then deploy again, so the gateway starts with the new values.

The gateway must reach the address: `hooks.slack.com` for Slack, or the host in the address from Teams, on port 443. Add it to your
[firewall request](network-and-ports.md). For the link in the messages, `FORS_ADMIN_PUBLIC_URL` must be set.

## 3. Send a test

In the admin console, open **Settings > Alerts** and choose **Send test alert**. The page tells how the receiver answered.

| What you see | What to do |
|---|---|
| *Off* | The gateway has no address. Check the variable's name and that the gateway was started again. |
| *The receiver did not answer* | Usually a firewall. The gateway needs to reach the address, not your browser. |
| *Refused* with 400 | The format is probably wrong for this receiver. |
| *Refused* with 401 or 403 | Teams: the template expects the sender to sign in. Slack: the webhook or the app was removed or turned off. |
| *Refused* with 404 or 410 | The workflow, webhook or channel is gone. Make a new address. |
| Accepted, but no message in Teams | Teams accepts first and posts afterwards. Open the workflow's run history in the Workflows app. |

Each alert is sent once, with a time limit of 5 seconds. A budget alert that is not delivered is still under **Budgets & alerts** and on the
Overview; a provider alert is tried again at the next failure after 15 minutes. The gateway's log has a line for every alert that was
not delivered, never with the address.

## Other receivers

With the format `Json`, the gateway posts the alert's own fields to any address: an automation tool, your ticket system or a service of
your own. The fields are in the [Admin API reference](admin-api.md). A monitoring system can also alert on Fors' metrics; see *Alerting*
in the [runbook](runbook.md).
