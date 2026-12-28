---
title: Keys
kind: page
route: keys
policy: manage-keys
topics: [keys]
also: [api key, virtual key, token, secret, credential, nyckel, nycklar, api-nyckel, hemlighet, skapa nyckel, byta nyckel, rotera, återkalla, spärra nyckel, förnya nyckel, giltighetstid, utgången nyckel, nyckeln fungerar inte, nyckeln har slutat fungera, tappat bort nyckeln, för många anrop]
since: 0.18.0
generated: false
---

# Keys

The *Keys* page lists the keys that applications use to call the gateway. Here you create a key, decide what it may do, and
replace or stop it.

## What it is for

The *Keys* page is where an application gets its access to the gateway. Each application should have a key of its own. The key
says which team pays, which models the application may call, where its requests may be sent, what they may contain and how
many it may send. If something goes wrong with one application, you can then stop its key without touching the others.

A key has two parts. The name and the prefix, such as `fors-sk-…`, are shown in lists and reports. The secret is what the
application sends with each request, and whoever has it can use the key.

A key can also belong to an integration, such as a platform for chatbots. See [Used through](#used-through).

## Who sees it

The *Keys* page opens for the roles that manage keys. Each of them sees and changes only the keys it is responsible for.

| Role | Keys on the page | What is different |
|---|---|---|
| *Gateway admin* | All keys | Can show a stored secret, choose providers, and change an integration's credential keys. |
| *Department admin* | The keys of the teams in their departments | Can set a key's budget. |
| *Team admin* | The keys of their own teams | Cannot see or set budgets. |
| *Viewer* | None | The page is not in the menu. |

[Roles and what they can open](../reference/roles.md) describes the roles.

## What is on it

The *Keys* page has a search box with filters, the table of keys and the button *New key*. The line under the title says how
many keys there are and how many of them are active. A click on a row opens the key's panel at the side, and *New key* and
*Edit* open the form.

### Search and filters

The search box on the *Keys* page finds keys by name, prefix, team, department or integration. The filters narrow the list:

- *Status* shows the keys with one status. *Disabled* is offered only when there is such a key.
- *Team* shows one team's keys.
- *Expires* shows the active keys that expire within 14 days, or the active keys with no expiry date.
- *Used* shows the active keys that nobody has used for 90 days. A key that was never used counts from the day it was made.

The filters are kept in the address, so you can bookmark a view or send it to a colleague. Each person still sees only the
keys their role gives them.

### Columns

The table on the *Keys* page has one row per key and 25 rows per page. All columns but *Access* can be sorted.

| Column | Shows |
|---|---|
| *Key* | The name, the prefix and, for an integration's key, its role and the integration. |
| *Owner* | The team and its department. |
| *Status* | What state the key is in. |
| *Expires* | The date the key stops working, or *Never*. It is highlighted when that is within 14 days. |
| *Access* | The models the key may use and where its requests may go. |
| *Last used* | When a request last used the key, or *Never used*. |

### Status

The *Status* of a key says whether the gateway accepts it. Only a key that is active or in its grace period works.

| Status | Meaning | What the application gets |
|---|---|---|
| *Active* | The key works. | Answers |
| *Grace period* | The key was replaced and still works until the time shown under *Expires*. | Answers, then `key_revoked` |
| *Expired* | The expiry date has passed. | `key_expired` |
| *Revoked* | Someone revoked the key, or its grace period ended. This is final. | `key_revoked` |
| *Disabled* | Someone turned *Key is enabled* off. | `key_disabled` |

An active key can still be refused with `key_disabled`: that happens when its team, department or integration is turned off.

### Team

*Team*, in the form for a key, is the team that owns the key and is billed for its usage. The key also counts against the
team's and the department's budgets. The list holds the teams you may create keys for. It is chosen when the key is created
and cannot be changed later. To move an application to another team, create a key there and revoke the old one.

### Name

*Name*, in the form for a key, is what the key is called in the list and in usage reports. It is required and can have at
most 200 characters. Name it after the application that uses it, and the environment if there are several. A person's name
says little to the next administrator and ends up in reports.

### Expiry date

*Expiry date*, in the form for a key, is the last day the key works. It stops at the end of that day, and requests then fail
with `key_expired`. Empty means that the key never expires. From 14 days before, the date is highlighted in the list, and the
key is shown under *Needs attention* on *Overview*.

An expired key cannot be rotated or revoked, but it works again if you edit it and give it a later date.

### Key is enabled

*Key is enabled* is shown when you edit a key. Turn it off to pause the application without revoking the key: its requests
fail with `key_disabled` until you turn it on again.

### Allow all models

*Allow all models*, in the form for a key, is on for a new key, and then includes models that are added later. Turn it off to
choose the models and routes the key may use. At least one must be chosen. A request for another model is refused with
`model_not_allowed`.

Choose a route rather than a model when you can. A route is a name that keeps working when the model behind it is replaced.

### Advanced

*Advanced*, in the form for a key, holds the settings most keys do not need: *Description*, *Integration*, *Access*, *Limits*
and *Request policy*. It is closed from the start. The line on it says what differs from a new key's settings, so nothing is
hidden when it is closed.

A new key may reach any residency and provider, sends requests with personal data to on-prem models only, and is limited to
60 requests per minute.

### Used through

*Used through*, under *Advanced*, ties a key to an integration, such as a platform for chatbots. The field is there when an
integration exists, and it cannot be changed after the key is created. The key's role in the integration is one of two:

- *Assigned*: the key of one chatbot or knowledge base. It has no secret, because the integration uses it by reference. Its
  usage, limits and budgets are its own. Used directly, it is refused with `integration_only`.
- *Credential*: what the integration's own services sign in with. Only a gateway admin can create or change one, and it must
  belong to the integration's owner team. *Integration access* says what it may read.

[Integrations](../../docs/integrations.md) explains how the two work together.

### Data residency

*Data residency*, under *Access* in the form for a key, says where the key's requests may be handled: *On-prem*, *EU* or
*External*. No choice means anywhere. When no provider in the chosen places can take a request, it is refused with
`no_eligible_provider`.

*Require residency header*, below it, makes the application say with each request how far it may be sent, in the header
`x-fors-max-residency`. The header can only narrow what the key allows. It is off for a new key.

### PII policy

*PII policy*, under *Access* in the form for a key, says what happens to a request in which the gateway finds personal data,
such as a personal identity number.

| Choice | What happens |
|---|---|
| *Off* | Nothing is checked. Use it only for public data. |
| *Allow* | The kind of data is recorded, and the request is sent on. |
| *Redact* | The personal data is masked before the request leaves the gateway. |
| *Block* | The request is refused with `pii_blocked`. |
| *On-prem* | The request is sent to on-prem models only. This is the choice for a new key. |

The check does not read the contents of attached files. [Personal data](../../docs/personal-data.md) says what is found.

### Content guard

*Content guard*, under *Access* in the form for a key, checks requests for attempts to make a model ignore its instructions
and for unsuitable content. *Off* is the choice for a new key. *Record* notes what is found and sends the request on. *Block*
refuses the request with `content_blocked`. [Content guard](../../docs/content-guard.md) says what has to be set up first.

### Attached files

*Attached files*, under *Access* in the form for a key, says which files a request may carry: *All files*, which is the choice
for a new key, *Images only* or *Text only*. Other files are refused with `attachment_not_allowed`. It is a safeguard and not
a guarantee: some chat applications read a file themselves and paste its text into the message.

### Provider features

*Provider features*, under *Access* in the form for a key, holds two choices that are both off for a new key.

- *Allow provider tools* lets requests use tools the provider runs itself, such as web search. They send the conversation to
  other services. When it is off, such a request is refused with `tool_not_allowed`.
- *Allow provider storage* lets requests ask the provider to keep the conversation. When it is off, such a request is refused
  with `storage_not_allowed`.

### Allow all providers

*Allow all providers*, under *Access* in the form for a key, is on for a new key, and then includes providers that are added
later. Turn it off to choose providers. The list of models then only shows what those providers have. Only a gateway admin
sees the field.

### Allowed client addresses

*Allowed client addresses*, under *Access* in the form for a key, limits where the key can be used from. Enter IP addresses or
networks such as `203.0.113.0/24`, at most 100. Empty means anywhere. A request from another address is refused with
`address_not_allowed`.

If the gateway is behind a reverse proxy, a gateway admin must first list the proxy under [Trusted proxies](/settings/trusted-proxies).
Until then a key with addresses is refused, because every request seems to come from the proxy.

### Limits

*Limits*, under *Advanced* in the form for a key, protects the gateway and shared servers from one busy application. An empty
field means no limit. A request above a limit is refused with `rate_limited`, and the application should wait and try again.

| Field | Counts | For a new key |
|---|---|---|
| *Requests per minute* | Requests started in a minute | 60 |
| *Tokens per minute* | Tokens in requests and answers in a minute | No limit |
| *Requests at once* | Requests in progress at the same time | No limit |

### Request policy

*Request policy*, under *Advanced* in the form for a key, changes the application's requests on their way to the model. It
comes on top of the team's own policy: what you set on the key wins, and the rest comes from the team.

- *Max output tokens* is the longest answer a request can get.
- *System prompt* is placed before the application's own instructions.
- *Default parameters* are used when a request leaves them out, written as JSON.
- *Forced parameters* are always used, whatever the request says, written as JSON.

### Secret key

*Secret key*, in a key's panel, lets a gateway admin see the secret again. *Show* displays it, *Hide* hides it and *Copy*
copies it. Both showing and copying are recorded in the audit log with your name.

The section is not there for other roles, for a revoked key or for a key assigned to an integration. A key made before
secrets were stored cannot be shown: rotate it to get one that can.

### Budgets

*Budgets*, in a key's panel, shows what the key has spent of its own budgets. A key can have one cost budget per period, in US
dollars. Choose *Period*, enter *Limit (USD)* and choose *Add budget*. Alerts come at 50, 80 and 100 percent. When a budget is
used up, requests are refused with `budget_exceeded` until the next period or until the budget is raised.

A key without a budget is still limited by its team's and department's budgets. Team admins do not see the section.

## What you can do here

On the *Keys* page you give applications access, replace their keys and stop keys that should no longer work. Every change is
recorded in the audit log.

### Give an application access

To give an application access to the gateway, create a key for it:

1. Choose *New key*.
2. Choose the *Team* that pays, and enter a *Name* that says which application it is.
3. Set an *Expiry date* if the access is for a limited time.
4. Turn off *Allow all models* and choose models, if the application should not use all of them.
5. Open *Advanced* if the application handles sensitive data or needs other limits.
6. Choose *Create key*. The dialog *Copy your secret now* opens.
7. Copy the secret and store it safely, tick *I've stored the secret somewhere safe*, and choose *Done*.

Only a gateway admin can show the secret again later. Never send it by e-mail or chat.
[Your first model, key and request](../../docs/first-request.md) shows how the application uses it.

### Replace a key without a stop

To replace a key without stopping the application, rotate it. The old and the new key then both work for a while:

1. Open the key and choose *Rotate*.
2. Choose how long the old key works: *Keep old key for 24 hours* or *Keep old key for 7 days*. Choose *Revoke old key now* only
   if the secret has leaked.
3. If the old key has an expiry date, check the date under *New key expires*. The one suggested gives the new key as long a
   life as the old one had.
4. Choose *Rotate key*, copy the new secret and choose *Done*.
5. Put the new secret in the application before the old key stops.

The new key has the same settings, and its budgets and what it has spent carry over. The old key never works longer than its
own expiry date. A key can only be rotated once: rotate the new one next time.

### Stop a key for good

To stop a key for good, for example when an application is retired or its secret has leaked, revoke it:

1. Open the key.
2. Choose *Revoke…* in the menu beside *Edit*, and then *Revoke key*.

Requests with the key then fail with `key_revoked`. This cannot be undone. If the application still needs access, rotate the key
instead. To stop it only for a time, choose *Edit* and turn off *Key is enabled*.

### Make a key like another

To make a key with the same settings as another, open that key and choose *Duplicate…* in the menu beside *Edit*. The form
opens with the settings filled in and "(copy)" after the name. Check the name and the expiry date and choose *Create key*. The
copy gets a secret of its own. Budgets are not copied. Only a gateway admin can duplicate an integration's credential key.

### Find keys that are no longer needed

To find keys that can probably be revoked, choose the filter *Used* on the *Keys* page. It shows the active keys that nobody
has used for 90 days. Ask the team that owns the key before you revoke it. If you are unsure, turn off *Key is enabled* first
and wait: that can be undone.

## When something looks wrong

A refused request always comes with an error code, and the code says what to look at on the key. Ask for the code first.

### Why does a key stop working?

When a key has stopped working, open it from the *Keys* page and look at its *Status*:

- *Expired*, code `key_expired`: edit the key and give it a later *Expiry date*.
- *Revoked*, code `key_revoked`: it cannot be restored. If it was rotated, the application still uses the old secret and needs
  the new one. Otherwise create a new key.
- *Disabled*, code `key_disabled`: edit the key and turn on *Key is enabled*.
- *Active*, code `key_disabled`: its team, department or integration is turned off. An administrator can turn it on again
  under [Organisation](/organisation) or [Integrations](/integrations).
- *Active*, code `invalid_api_key`: the application sends no key or a wrong one. Compare the prefix with the one in the list.

### Why are requests refused although the key is active?

An active key is refused when a request breaks one of the key's own rules. The error code says which:

| Code | Look at |
|---|---|
| `model_not_allowed` | *Allow all models* and *Allow all providers* |
| `rate_limited` | *Limits* |
| `budget_exceeded` | *Budgets* on the key, and those of its team and department |
| `address_not_allowed` | *Allowed client addresses*, and the trusted proxies |
| `no_eligible_provider` | *Data residency* and *PII policy*: no provider they allow has the model |
| `pii_blocked` | *PII policy* |
| `attachment_not_allowed` | *Attached files* |
| `tool_not_allowed` or `storage_not_allowed` | *Provider features* |

[Error codes](../../docs/errors.md) lists them all. The *Requests and costs* tab under [Usage](/usage?tab=requests) shows the
request itself.

### The secret is lost

If the secret of a key is lost, a gateway admin can open the key and choose *Copy* under *Secret key*. Anyone else who manages
the key can rotate it instead, which gives a new secret. A secret that may have been seen by someone else should not be used
again: rotate the key with *Revoke old key now*.

### A key is missing from the list

If a key is missing from the *Keys* page, first clear the filters and the search. If it is still not there, it belongs to a
team outside your departments or teams. A link to such a key opens the page with the message "The key in the link does not
exist, or you may not see it." Ask a gateway admin.

### Buttons are greyed out

*Rotate*, *Edit* and *Revoke…* are greyed out when the key's status does not allow them, and a line under the buttons says
why. A revoked key cannot be changed. An expired key can be edited, but not rotated or revoked. A key assigned to an
integration has no secret and is not rotated. A key that has been rotated already cannot be rotated again: rotate the new one.
In the form, *Save key* is greyed out when the key is an integration's credential key and you are not a gateway admin.

## Related

- [Roles and what they can open](../reference/roles.md)
- [Needs attention items](../reference/attention.md#key-expires-soon)
- [Error codes](../../docs/errors.md)
- [Call the gateway](../../docs/calling-the-gateway.md)
- [Client addresses](../../docs/client-addresses.md)
- [Integrations](../../docs/integrations.md)
