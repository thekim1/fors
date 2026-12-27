---
title: Data API access
kind: page
route: data-access
policy: admin
topics: [data-access]
also: [data api, dataåtkomst, data-api, nyckel till data api, rapportverktyg, power bi, qlik, bi, datalager, export, hämta statistik, uttag av data, rapporter, siem, säkerhetslogg, loggar till siem, revisionslogg, internfakturering, kostnadsfördelning, återkalla nyckel, utgången nyckel, rapporten uppdateras inte, rapporten har slutat fungera, åtkomst nekad, avdelning saknas i rapporten]
since: 0.18.0
generated: false
---

# Data API access

The *Data API access* page lists the keys that reporting and security systems use to read data from Fors. Here you create
such a key, decide what it may read, and revoke it.

## What it is for

The *Data API access* page is for systems that fetch figures and events from Fors by themselves: a reporting tool such as
Power BI, a data warehouse, or the security team's log system (SIEM). They read through the Data API, a separate service that
can only read. It never returns prompts, answers or secrets.

A Data API key is not the same as a key on the [Keys](/keys) page. A Data API key starts with `fors-dk-` and reads data. A
key from *Keys* starts with `fors-sk-` and calls models. Neither can be used in place of the other.

To look at usage yourself, or to export it once, use [Usage](/usage) instead. No key is needed for that.

## Who sees it

The *Data API access* page opens only for a *Gateway admin*, who sees and manages all Data API keys. For other roles it is
not in the menu. A Data API key is not limited to a department: it reads the data of the whole organisation, whoever uses it.

Systems that sign in to the Data API through your identity provider (OAuth client credentials) have no key and are not listed
on the page. They are managed at the identity provider.

## What is on it

The *Data API access* page shows the address of the Data API, a table with one row per key, and the button *New Data API
key*. The line under the title says how many keys there are and how many of them are active.

### Data API address

*Data API address*, at the top of the *Data API access* page, is what the other system connects to. Below it are links to
*Data API guide* and *API reference*, which lists every address and field.

If the page says "The Data API address is not configured (DataApi:PublicUrl on the admin API).", the address has not been
given to the admin console, or the Data API is not installed. The Data API is optional. Whoever runs Fors sets the address
with `FORS_DATA_PUBLIC_URL`. Keys can be created without it, but the example shown with a new key then has a made-up address.

### Columns

The table on the *Data API access* page has one row per Data API key, in order of name.

| Column | Shows |
|---|---|
| *Key* | The name, the prefix and the description. The secret is never shown again. |
| *Data access* | The kinds of data the key may read. |
| *Status* | Whether the Data API accepts the key. |
| *Created / expires* | The date the key was made, and the date it expires or *No expiry*. |
| *Last used* | When a system last read data with the key, or *Never used*. It can be about five minutes behind. |

### Status

The *Status* of a Data API key is one of three. Only an active key works.

| Status | Meaning | What you can do |
|---|---|---|
| *Active* | The key works. | Edit it or revoke it |
| *Expired* | The expiry date has passed. | Give it a later date, or delete it |
| *Revoked* | Someone revoked the key. This is final. | Delete it |

### Name

*Name*, in the form for a Data API key, says which system uses the key, for example "Power BI finance". It is required, can
have at most 200 characters and must be unique. A name that is taken gives the error "There is already a key with that name."

The name appears in the log of what was read from the Data API, as `key:` followed by the name. Choose one the security team
can recognise. A changed name is used in the log from then on, and the secret stays the same.

### Description

*Description*, in the form for a Data API key, is optional text that is shown under the name in the table. It can have at
most 1,000 characters. Say who is responsible for the system, so that the next administrator knows whom to ask.

### Data access

*Data access*, in the form for a Data API key, says what the key may read. At least one kind must be ticked, and nothing is
ticked for a new key. Give each system only what it needs.

| Kind | What it gives | Suits |
|---|---|---|
| *Usage totals* | Totals per day or month by department, model, provider and residency. No rows for a key or a team. | Management reports |
| *Usage records* | One row per request: key, team, department, model, tokens, cost, response time and outcome. | BI and internal billing |
| *Security data* | Refused keys, requests where personal data was found or whose file or model was refused, the audit log, and every key's status and settings. | The security team's SIEM |
| *Catalogue* | Departments, teams, keys, providers, models, prices and budgets. Keys by name and prefix only. | Names for the other data |

*Security data* includes the names and addresses of administrators from the audit log, so treat such a key with extra care.
*Usage records* has ids instead of names for keys, teams and departments. A system that needs the names needs *Catalogue*
too.

A change to a key's data access applies within about 30 seconds.

### Expiry date

*Expiry date*, in the form for a Data API key, is the last day the key works. It stops at the end of that day. Empty means
that the key never expires. The date must be today or later: an earlier one gives the error "Choose an expiry date that is
today or later."

Fors does not warn before a Data API key expires. Note the date where those who run the other system will see it.

## What you can do here

On the *Data API access* page you give a system access to data, change what it may read, and take the access away. Every
change is recorded in the audit log.

### Give a system access to data

To give a reporting or security system access to the Data API, create a key for it:

1. Choose *New Data API key*.
2. Enter a *Name* that says which system it is.
3. Tick what it needs under *Data access*.
4. Set an *Expiry date* if the access is for a limited time.
5. Choose *Create key*. The dialog *Copy your secret now* opens, with an example request.
6. Copy the secret and store it where the other system keeps its secrets.
7. Tick *I've stored the secret somewhere safe* and choose *Done*.

The system sends the secret as a bearer token or in the header `X-Api-Key`. Make one key per system. You can then see who
reads what, and stop one system without touching the others.

### Replace a key

To replace a Data API key, for example because its secret is lost, create a new one. Data API keys cannot be rotated, and
nobody can show the secret again:

1. Create a new key with the same *Data access* and another name.
2. Put the new secret in the other system, and check that *Last used* shows that the new key is used.
3. Revoke the old key.

If the secret has leaked, revoke the old key first. The system then reads nothing until it has the new one.

### Take away access

To take away a system's access to the Data API, choose *Revoke…* in the menu beside *Edit* on the key's row, and then *Revoke
key*. The Data API refuses the key within about 30 seconds. This cannot be undone.

A revoked key stays in the table until you choose *Delete…* in the same menu. An expired key can be deleted without being
revoked first. The key's history stays in the audit log.

### Change what a key may read

To change what a Data API key may read, choose *Edit* on its row, change the boxes under *Data access* and choose *Save key*.
The secret stays the same, so the other system needs no change. A revoked key cannot be edited.

## When something looks wrong

When a system cannot read from the Data API, ask which status code it gets. The code tells a key that is refused from one
that may not read what it asks for.

### The system gets 401

The status 401 from the Data API means that the key is not accepted. Look at its *Status* on the *Data API access* page:

- *Expired*: choose *Edit* and set a later *Expiry date*, or leave it empty.
- *Revoked*: create a new key.
- *Active*: the system sends another key or none. Compare the prefix with the one in the table, and check that the header is
  `Authorization: Bearer` or `X-Api-Key`. A key from the *Keys* page does not work here.
- *Active*, and the key is right: whoever runs Fors may have turned off Data API keys with `DataApi:AllowKeys`.

### The system gets 403

The status 403 from the Data API means that the key works but may not read what the system asks for. Choose *Edit* on the
key's row and tick the kind of data that is missing under *Data access*. [Access](../../docs/data-access.md#access) says
which addresses belong to which kind.

### The system gets 429

The status 429 from the Data API, "Too many requests for this client. Wait a minute.", means that the system asks too often.
Each key has 600 requests a minute unless whoever runs Fors has set another limit. Let the system fetch more rows at a time
and less often.

### A department is missing from the totals

If a department has no row of its own in *Usage totals*, too few of its keys were used in that day or month. Departments with
fewer than five such keys are put together in one row without a name, so that nobody's personal use can be read from the
report. The number is set where Fors is deployed. *Usage records* has every request with its department.

### The latest or oldest requests are missing

If the latest requests are missing from *Usage records*, wait and read again: a request can be read about a minute after it
was recorded. If old ones are missing, they have been removed by [Data retention](/settings/retention). Totals per month
remain in *Usage totals*.

### The system cannot reach the address

If a system gets no answer at all from the Data API, the service may not be running, or a firewall stops the system. Compare
the address it uses with *Data API address* on the page. [Network and ports](../../docs/network-and-ports.md) lists what must
be open, and [the runbook](../../docs/runbook.md#data-api-optional) how the Data API is started.

## Related

- [Data access for BI, management and security](../../docs/data-access.md)
- [Keys](keys.md)
- [Data retention](settings-retention.md)
- [Security events by number](../reference/security-events.md#3001-dataread)
- [Integrations](integrations.md), for systems that call models for several teams
