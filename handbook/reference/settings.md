---
title: Settings by section
kind: reference
policy: admin
topics: [settings]
also: [inställningar, konfiguration, gränsvärden]
since: 0.18.0
generated: true
sources: [src/admin-ui/src/components/settings/settingsPage.ts, src/admin-ui/src/views/SettingsView.vue, src/Fors.AdminApi/Settings/SettingsContracts.cs]
---

# Settings by section

Every section of the Settings page: what it is for, its fields and the limits the admin API sets.

## Where are the settings?

*Settings* in the menu holds what applies to the whole gateway. Only a gateway admin can open it. The sections are grouped as *Network*, *Data*, *Models*, *Monitoring* and *This console*. Each section has an address of its own and is saved on its own.

## Trusted proxies

The section *Trusted proxies* is under *Network* on the *Settings* page, at `/settings/trusted-proxies`. The reverse proxies in front of the gateway whose forwarded client address is trusted.

Its fields:

- *Proxy addresses*: An IP address or CIDR network, then Enter; paste several at once. Takes effect on the gateways within seconds.

The admin API accepts `trustedProxies` at most 100 entries.

## Data retention

The section *Data retention* is under *Data* on the *Settings* page, at `/settings/retention`. How long request data and the audit log are kept. Older data is removed every night.

Its fields:

- *Usage data, days*: Usage records, refused keys, failed attempts at providers and budget alerts. Whole months are removed. 90 to 3 650 days.
- *Audit log, days*: Who changed what in the admin UI. 90 to 3 650 days.
- *Keep the audit log for ever*: Nothing is removed from the audit log.

The admin API accepts `usageRetentionDays` from 90 to 3,650 and `auditRetentionDays` from 90 to 3,650.

## Personal data

The section *Personal data* is under *Data* on the *Settings* page, at `/settings/personal-data`. Your own kinds of personal data to look for, and what not to flag.

Its fields:

- *Name*: Clients see it when a request is blocked.
- *Replaced with*: Shown in brackets when a key redacts.
- *Pattern*
- *When it matches*
- *Never flag*: One per line: an email address, \*@example.se for a whole domain, or a phone number such as your switchboard’s.
- *Text*

The admin API accepts `filters` at most 50 entries and `exceptions` at most 200 entries.

## Request logging

The section *Request logging* is under *Data* on the *Settings* page, at `/settings/request-logging`. Whether the gateway log has a line for every request or only for those with a problem.

Its fields:

- *How long*

## Model prices

The section *Model prices* is under *Models* on the *Settings* page, at `/settings/model-prices`. How models’ list prices are kept up to date.

## Missing costs

The section *Missing costs* is under *Models* on the *Settings* page, at `/settings/missing-costs`. Fill in the cost of requests made before their model had a price.

## Model availability

The section *Model availability* is under *Models* on the *Settings* page, at `/settings/model-availability`. The daily check for models a provider no longer offers.

## Email notifications

The section *Email notifications* is under *Monitoring* on the *Settings* page, at `/settings/email`. Who is emailed when something needs attention, and through which mail server.

Its fields:

- *Send email notifications*
- *Name*
- *Email addresses*: One per line. Everyone on the list sees the others.
- *Server*
- *Port*
- *Encryption*
- *User name*: Leave empty if the server takes mail without signing in.
- *Password*
- *Sender address*
- *Address of this console*: For the link in emails. Empty: no link.
- *Send to*

The admin API accepts `host` at most 253 characters, `port` from 1 to 65,535, `userName` at most 320 characters, `password` at most 500 characters, `fromAddress` at most 254 characters, `consoleUrl` at most 500 characters and `recipients` at most 20 entries.

## Alerts

The section *Alerts* is under *Monitoring* on the *Settings* page, at `/settings/alerts`. Messages to Teams, Slack or a service of your own about budgets and provider accounts.

## Branding

The section *Branding* is under *This console* on the *Settings* page, at `/settings/branding`. The logo and organisation name at the top of the menu and on the sign-in page. Others see a change when they next open or reload the console.

Its fields:

- *Organisation name*

The admin API accepts `organisationName` at most 80 characters.

## Sign-in

The section *Sign-in* is under *This console* on the *Settings* page, at `/settings/sign-in`. The identity provider people sign in to this console with, and where each value is set.

## Version

The section *Version* is under *This console* on the *Settings* page, at `/settings/version`. The version that is running and the newest release.
