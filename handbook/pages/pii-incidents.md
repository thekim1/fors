---
title: PII incidents
kind: page
route: pii-incidents
policy: read
topics: [pii-incidents]
also: [personal data, gdpr, privacy, false positive, personal identity number, personuppgifter, personuppgiftsincident, dataskydd, personnummer, samordningsnummer, integritet, känsliga uppgifter, maskering, maskerad, blockerat anrop, falskt larm, felaktig träff, inga incidenter visas, pii_blocked]
since: 0.18.0
generated: false
---

# PII incidents

The *PII incidents* page lists the requests in which the gateway found personal data, and says what it did with each. PII is
short for personally identifiable information.

## What it is for

The *PII incidents* page shows whether personal data is sent to models, by which applications, and whether it was stopped.
Use it to follow up how a key's *PII policy* works in practice, and to find filters that react to the wrong things.

An incident here is a request with personal data in it. It is not necessarily a personal data breach in the sense of the
GDPR: the data may have been masked, stopped, or allowed to be sent.

The page never shows what was found. The gateway keeps only the kind, the number and a few facts about it, because showing
the value would mean storing it. The check is a safety net: it does not read the contents of attached files, for example.
[Personal data](../../docs/personal-data.md) says what is found.

## Who sees it

The *PII incidents* page opens for the roles that may read usage. Nobody can change anything there.

| Role | Incidents | What is different |
|---|---|---|
| *Gateway admin* | All departments | Has a link to the setting for what should not count |
| *Department admin* | Their own departments | |
| *Viewer* | Their own departments | Has no filter for *Key* |
| *Team admin* | None | The page is not in the menu. |

Opening the page is itself recorded as a [security event](../reference/security-events.md#2006-admindataread).

## What is on it

The *PII incidents* page has a period and filters, a summary with four figures and a table of counts, and the list of
requests.

### Filters

The *PII incidents* page shows the last 30 days until you choose another period, which can be at most a year. *Department*,
*Team* and *Key* limit the whole page. *Category*, the kind of personal data, and *Action*, what the gateway did, limit only
the list, so that the summary still shows every kind. The number beside the filters is how many requests the list has.

The filters are kept in the address, so a view can be bookmarked or sent to a colleague.

### Summary

The *Summary* on the *PII incidents* page covers the period, department, team and key:

- *Requests with PII* is how many requests had personal data in them.
- *Most found* is the kind that was in the most requests.
- *Blocked* and *Redacted* are how many requests the gateway stopped and masked.

The table under them has every kind and every action. *Requests* counts requests, and *Values found* how many values they
held. A request with two kinds counts once for each, so the kinds can add up to more than *Requests with PII*.

### Category

*Category*, on the *PII incidents* page, is the kind of personal data. The gateway looks for *Personal identity number*,
*Coordination number*, *Email address*, *Phone number* and *IBAN*. A gateway admin can add kinds, such as a case number, and
they are shown by the name they were given, also after they have been removed.

### Action

*Action*, on the *PII incidents* page, is what the gateway did with the request. The *PII policy* of the key decides it.

| Action | What happened | The key's policy |
|---|---|---|
| *Detected, sent on* | It was recorded, and the request was sent on unchanged. | *Allow* |
| *Redacted* | The personal data was masked before the request was sent on. | *Redact* |
| *Blocked* | The request was refused with `pii_blocked`. | *Block* |
| *Sent on-prem* | The request could go only to on-prem models. | *On-prem* |

*Detected, sent on* is also shown, whatever the policy, when all that was found belongs to filters that are set to
*Record only*.

### Incidents

The list *Incidents* on the *PII incidents* page has the newest request first and 50 per page.

| Column | Shows |
|---|---|
| *Time* | When the gateway was done with the request, in Swedish time |
| *Key* | The key, its team and its department |
| *Found* | The kinds and how many of each, and facts that help you judge them |
| *Action* | What the gateway did |
| *Model* | The model that was asked for, the provider and the endpoint |
| *Outcome* | How the request ended, and its HTTP status |
| *Request* | The request's id, which opens the request under *Usage* |

### Found

*Found*, in the list on the *PII incidents* page, shows for example "Phone number × 2", and under it facts about the values.
The facts help you tell real personal data from something that only looks like it:

| Fact | Suggests |
|---|---|
| *Called a personal identity number in the text* | It is real. |
| *Check digit right* | It is probably real. One in ten other numbers has a right one by chance. |
| *Check digit wrong* | It is mistyped, made up or something else. |
| *Could be a date and time* | It is a time stamp. |
| *Phone number written as digits only* | It may be a reference or an article number. |
| *Shared mailbox, such as info@* | It is a function's address, not a person's. |
| *Test or internal email address* | It is not a person's address on the internet. |
| *In tool call input or metadata* | It may be an id, which are common there. |

If a request holds several values, the facts of all of them are shown together.
[Real or a false positive?](../../docs/personal-data.md#real-or-a-false-positive) explains them all.

## What you can do here

On the *PII incidents* page you find out which applications send personal data and decide whether they should. What the
gateway does is changed on the key, and what counts as personal data under *Settings*.

### Follow up an application that sends personal data

To follow up an application that sends personal data, start at the *PII incidents* page:

1. Choose the period, and set *Action* to *Detected, sent on* to see what was not stopped or masked.
2. See under *Key* which application it is and which team owns it.
3. Ask the team whether the application should handle personal data. The request's id, under *Request*, lets them find the
   text in their own system.
4. If it should not be sent on as it is, open the key under [Keys](/keys) and change its *PII policy*. The choices are
   described under [PII policy](keys.md#pii-policy).

### Judge whether an incident is real

To judge whether an incident on the *PII incidents* page is real, read the facts under *Found*. If they do not settle it,
open the request by its id and ask the team that owns the key: the application has the text, but the gateway does not.

### Stop an address or a phone number from counting

To stop an e-mail address or a phone number from counting as personal data, such as the switchboard's, a gateway admin adds
it under *Never flag* in [Personal data](/settings/personal-data). It then applies to all keys, for new requests. Incidents
that are already in the list stay there. A personal identity number can never be excepted.

### Try a new filter before it blocks anything

To try a filter of your own, a gateway admin saves it under [Personal data](/settings/personal-data) with *When it matches*
set to *Record only*. For some days, choose the filter's name as *Category* on the *PII incidents* page and see what it
finds. A new name can be chosen when it has found something in the period. When the matches are right, set it to
*Follow the key’s PII policy*.

## When something looks wrong

When something on the *PII incidents* page looks wrong, it is most often the key's *PII policy* that explains it. Look at the
key first.

### There are no incidents

If the *PII incidents* page shows none, first check the period and the filters. "No incidents match these filters." means
that *Category* or *Action* hides them. "No PII found in this period." can mean three things:

- No request had personal data that the gateway recognises.
- The key's *PII policy* is *Off*. Then nothing is checked, and its requests are never shown here, whatever they hold.
- The key belongs to a department outside yours.

### An application is refused with pii_blocked

If an application gets the error `pii_blocked`, the gateway found personal data and the key's *PII policy* is *Block*. Find
the request on the *PII incidents* page with *Action* set to *Blocked*, and see under *Found* what it was. Either the
application removes the data, or the key gets another policy, such as *Redact* or *On-prem*. If it was a false positive, see
[Personal data](settings-personal-data.md).

### A request was sent on-prem but failed

If a request on the *PII incidents* page has the action *Sent on-prem* but the outcome *Rejected*, open it by its id and look
at *Error code*. The action says where the request was allowed to go, not that it got there. `no_eligible_provider` means
that the model or route that was asked for has no on-prem model available to the key. Nothing was then sent to another
provider. Add an on-prem model to the route under [Routes](/routes), or let the application use a route that has one.

### Things that are not personal data are counted

If time stamps, order numbers or shared mailboxes fill the *PII incidents* page, use what is under *Found*:

- Addresses and phone numbers: a gateway admin lists them under *Never flag* in [Personal data](/settings/personal-data).
- A filter of your own: a gateway admin makes its pattern stricter there.
- Numbers that look like personal identity numbers: these cannot be excepted. Choose a *PII policy* for the key that the
  application can live with.

### Older incidents are gone

Incidents disappear from the *PII incidents* page when the data retention removes their requests, by whole months. Unlike
costs, no monthly totals are kept of them. A gateway admin sets the time under [Data retention](/settings/retention). Copy
figures you need for a longer time before then.

## Related

- [Personal data](../../docs/personal-data.md)
- [Settings, Personal data](settings-personal-data.md)
- [Keys, PII policy](keys.md#pii-policy)
- [Usage, Requests and costs tab](usage-requests.md)
- [Security events by number](../reference/security-events.md#1002-gatewaypiiaction)
