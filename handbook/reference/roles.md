---
title: Roles and what they can open
kind: reference
policy: signed-in
topics: [roles, access]
also: [behörighet, roller, rättigheter, åtkomst, vem får göra vad]
since: 0.18.0
generated: true
sources: [src/admin-ui/src/utils/labels.ts, src/Fors.AdminApi/Security/AdminAuthentication.cs, src/admin-ui/src/router/index.ts]
---

# Roles and what they can open

The four roles of the admin console, the pages each can open and the policies behind them.

## What is a role?

A role decides which pages of the admin console a person can open and what they can change there. People get their role from the identity provider they sign in with, never in the admin console. A person can have several roles and then gets what each of them gives. The roles are *Gateway admin*, *Department admin*, *Viewer* and *Team admin*. *Your access* in the menu under your name shows your own.

## What can a gateway admin do?

The role *Gateway admin* is called `gateway-admin` at the identity provider. In short: everything, in every department. It opens the pages *Overview*, *Usage*, *Provider stability*, *PII incidents*, *Health & operations*, *Keys*, *Organisation*, *Integrations*, *Data API access*, *Catalogue*, *Routes*, *Routing rules*, *Providers & models*, *Budgets & alerts*, *Audit log* and *Settings*.

## What can a department admin do?

The role *Department admin* is called `department-admin` at the identity provider. In short: manage teams, keys and budgets in your departments. It covers only the departments the sign-in names. It opens the pages *Overview*, *Usage*, *PII incidents*, *Keys*, *Organisation*, *Catalogue* and *Budgets & alerts*.

## What can a viewer do?

The role *Viewer* is called `viewer` at the identity provider. In short: read usage, PII incidents and the catalogue in your departments. It covers only the departments the sign-in names. It opens the pages *Overview*, *Usage*, *PII incidents* and *Catalogue*.

## What can a team admin do?

The role *Team admin* is called `team-admin` at the identity provider. In short: create, change, rotate and revoke the keys of your teams. It covers only the teams the sign-in names, and gives no page with usage or costs. It opens the pages *Keys* and *Catalogue*.

## Which role opens which page?

A page that a role cannot open is not in that person's menu, and its address shows *No access*.

| Page | Gateway admin | Department admin | Viewer | Team admin |
|---|---|---|---|---|
| Overview | Yes | Yes | Yes | No |
| Usage | Yes | Yes | Yes | No |
| Provider stability | Yes | No | No | No |
| PII incidents | Yes | Yes | Yes | No |
| Health & operations | Yes | No | No | No |
| Keys | Yes | Yes | No | Yes |
| Organisation | Yes | Yes | No | No |
| Integrations | Yes | No | No | No |
| Data API access | Yes | No | No | No |
| Catalogue | Yes | Yes | Yes | Yes |
| Routes | Yes | No | No | No |
| Routing rules | Yes | No | No | No |
| Providers & models | Yes | No | No | No |
| Budgets & alerts | Yes | Yes | No | No |
| Audit log | Yes | No | No | No |
| Settings | Yes | No | No | No |

## Which policies does the admin API check?

The admin API checks a policy for every request, so hiding a page is never the only protection. A handbook page's `policy` is the one its page in the console needs.

| Policy | Used for | Roles |
|---|---|---|
| `admin` | Gateway-wide settings, providers, models, routes and rules | Gateway admin |
| `manage` | Departments' teams and budgets | Gateway admin, Department admin |
| `read` | Usage, costs and incidents | Gateway admin, Department admin, Viewer |
| `manage-keys` | Keys | Gateway admin, Department admin, Team admin |
| `list-teams` | The list of teams | Gateway admin, Department admin, Viewer, Team admin |
| `any-role` | Help | Gateway admin, Department admin, Viewer, Team admin |
