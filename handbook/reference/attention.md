---
title: Needs attention items
kind: reference
policy: manage
topics: [overview, alerts]
also: [behöver åtgärdas, varning, larm, varningar på översikten]
since: 0.18.0
generated: true
sources: [src/admin-ui/src/utils/attention.ts, src/Fors.AdminApi/Attention/AttentionContracts.cs]
---

# Needs attention items

Every kind of item under Needs attention on the Overview page: what it means, what it says and where it leads.

## What is Needs attention?

*Needs attention* on *Overview* lists what a gateway admin or a department admin has to look at: a provider that rejects its credential, a route that fails, a budget that has passed a threshold, a key that expires soon. Items that make requests fail now come first. An item goes away by itself when its cause is gone. A budget alert also goes away when someone acknowledges it, and a model that is no longer offered when someone chooses *Keep as it is*. Each section here is one kind of item. A word in braces, such as {models}, is filled in with the name or figure the item is about.

## Credential rejected

The *Needs attention* item *Credential rejected* means: a provider rejects its stored credential.

It reads “The provider does not accept the stored credential. Requests use other providers where a route has one, and fail otherwise. Save a new credential.”

Its button is *Open provider*.

## Out of credit

The *Needs attention* item *Out of credit* means: a provider's account is out of credit.

It reads “The provider says the account has no credit left or has reached its spending limit. Requests use other providers where a route has one, and fail otherwise. Add credit, then close the circuit to use the provider at once.”

Its button is *Open Health & operations*.

## Circuit open

The *Needs attention* item *Circuit open* means: a provider's circuit is open for another reason.

It reads “Requests try this provider only after all others, until the circuit closes.”

Its button is *Open Health & operations*.

## Model no longer offered

The *Needs attention* item *Model no longer offered* means: a provider no longer lists models; failing routes and rules have no working target because of it.

It reads one of:

- “{number} models are no longer offered by the provider. {routes and rules} have no working target left.”
- “{number} models are no longer offered by the provider. Routes use their other targets.”

Its button is *Review*.

## Route fails

The *Needs attention* item *Route fails* means: an enabled route has no working target.

It reads “None of its targets works, so every request to the route fails.”

Its button is *Open route*.

## Routing rule fails

The *Needs attention* item *Routing rule fails* means: none of an enabled rule's targets and fallbacks works.

It reads “None of its targets and fallbacks works, so every request the rule matches fails.”

Its button is *Open rule*.

## Budget alert

The *Needs attention* item *Budget alert* means: a budget passed a threshold and nobody has acknowledged it.

It reads one of:

- “{key, team or department} token quota passed {percent}%: {amounts}. Requests are refused until the period ends or the limit is raised.”
- “{key, team or department} token quota passed {percent}%: {amounts}.”
- “{key, team or department} budget passed {percent}%: {amounts}. Requests are refused until the period ends or the limit is raised.”
- “{key, team or department} budget passed {percent}%: {amounts}.”

Its button is *Review*.

## Emails not delivered

The *Needs attention* item *Emails not delivered* means: email notifications are on, but the last one was not delivered.

It reads one of:

- “The mail server could not be reached. Check its address and port, and that the firewall lets the admin API reach it.”
- “The mail server did not answer in time. Check the port and encryption, and that the firewall lets the admin API reach it.”
- “No secure connection could be made. The server may not offer this kind of encryption on this port, or its certificate is not trusted.”
- “The mail server refused the user name or password, or does not allow signing in this way.”
- “The mail server does not let the sender address send.”
- “The mail server refused one or more recipients. Check the addresses.”
- “The mail server refused the message.”
- “The stored password can no longer be read. Enter it again.”
- “The last email was not delivered.”

Its button is *Open settings* or *Open department*.

## Key expires soon

The *Needs attention* item *Key expires soon* means: a key expires soon.

It reads “The key of {team} stops working {date and time}. Rotate it or change its date.”

Its button is *Open key*.

## Model retires

The *Needs attention* item *Model retires* means: an enabled model has a retirement date that is near or has passed.

It reads one of:

- “{provider} retired the model {date}. Replace it with another one.”
- “{provider} retires the model {date}. Replace it with another one.”

Its button is *Open model*.

## Routing rule ignored

The *Needs attention* item *Routing rule ignored* means: the gateway ignores an enabled rule.

It reads “The gateway does not use this rule. {reason}”

Its button is *Open rule*.

## Routing rule

The *Needs attention* item *Routing rule* means: an enabled rule names models that do not exist, beside others that work.

It reads “The rule uses {models}, which do not exist.”

Its button is *Open rule*.

## Routing rule needs an owner

The *Needs attention* item *Routing rule needs an owner* means: none of a rule's owners exists any more, so it never applies.

It reads “The key, team or department it was for no longer exists, so it never applies.”

Its button is *Open rule*.

## No price

The *Needs attention* item *No price* means: the cost of a provider's enabled models is not counted.

It reads “The cost of {models} is not counted in usage and budgets. Set a price, 0 for a free model.”

Its button is *Set price*.
