---
title: Integrations
kind: page
route: integrations
policy: admin
topics: [integrations]
also: [integration, integrationer, koppla system, ansluta system, plattform, rag, rag-plattform, chattbot, chatbot, kunskapsbas, manifest, förinställning, preset, credential key, assigned key, tjänstenyckel, tilldelad nyckel, inloggningsnyckel, ägarteam, byta ägare, flytta integration, stänga av integration, pausa integration, ta bort integration, integrationen går inte att ta bort, chattboten svarar inte, chattboten har slutat fungera, Källa]
since: 0.18.0
generated: false
---

# Integrations

The *Integrations* page lists the other systems that use gateway keys for the teams they serve, such as a platform for
chatbots. Here you connect such a system, choose the team that runs it, and pause or remove it.

## What it is for

The *Integrations* page is for a system that serves several departments through the gateway, such as a platform where each
department has chatbots of its own. The integration ties the system's keys together, while the cost of each chatbot stays
with the team that owns it. An application that only one team uses needs no integration: an ordinary key on [Keys](keys.md)
is enough.

An integration has two kinds of key:

- **Credential keys** are what the system's own services sign in with. They have a secret and belong to the owner team.
- **Assigned keys** are one for each chatbot or knowledge base. They belong to the departments' own teams and have no secret.
  The system names the assigned key with each request, and the request then counts on that key: its models, limits, budgets
  and usage.

Pausing the integration stops all its keys at once. [Integrations](../../docs/integrations.md) describes how a system is
built to use this.

## Who sees it

The *Integrations* page opens only for a *Gateway admin*, who sees and changes every integration. For other roles it is not
in the menu.

Department admins and team admins still use integrations, on the [Keys](/keys) page. They see the names of the active
integrations in the form for a key, and can make assigned keys for their own teams. Only a gateway admin can make or change a
credential key.

## What is on it

The *Integrations* page has a table with one row per integration, in order of name, and the buttons *New integration* and
*Add from manifest*. The line under the title says how many integrations there are. On a phone, *Add from manifest* is in the
menu beside *New integration*.

### Integration

*Integration*, in the table on the *Integrations* page, shows the system's name, its description and the date it was created.
In the form it is the name of the group with the fields *Name*, *Description*, *Owner team* and *Integration is active*.

### Name

*Name*, in the form for an integration, is what the system is called. The people who manage keys see it when they assign a
key to the integration, so use the name they know the system by. It is required, can have at most 100 characters and must be
unique. A name that is taken gives the error "There is already an integration with that name."

A manifest finds an integration by its exact name. If you rename the integration, the same manifest creates a new one with
the old name the next time it is used.

### Description

*Description*, in the form for an integration, is optional text that is shown under the name in the table. It can have at
most 1,000 characters. Say what the system is and who to contact about it.

### Owner team

*Owner team*, on the *Integrations* page, is the team that runs the system. The credential keys belong to this team, and
requests the system makes on its own behalf are charged to it. Requests made for a chatbot are charged to the chatbot's own
team instead. The table shows the team and its department.

You can change the owner team later. The credential keys then move to the new team, and the assigned keys stay where they
are. The owner team of a new integration, and the team you move one to, must be active and in an active department. Otherwise
it is refused with "Choose an active team in
an active department: the gateway refuses the keys of an inactive one."

A team that owns an integration cannot be deleted.

### Keys

*Keys*, in the table on the *Integrations* page, shows how many credential keys and assigned keys the integration has.
Revoked keys are not counted, but disabled and expired ones are. To see the keys themselves, open [Keys](/keys) and search
for the name of the integration.

### Integration is active

*Integration is active*, in the form for an integration, is on for a new integration. Turn it off to stop the whole system
without revoking any key: every credential key is then refused with `key_disabled`, and with them all requests for the
chatbots. No new keys can be added to the integration while it is off. Turn it on again and the same keys work as before.

### Status

*Status*, in the table on the *Integrations* page, is *Active* or *Inactive*. *Inactive* means that *Integration is active*
is off, so the gateway refuses all the integration's keys. The status says nothing about each key: an active integration can
have keys that are disabled or have expired.

### Start from a preset

*Start from a preset*, under *Add from manifest* on the *Integrations* page, fills in the manifest of a known system for you.
The presets are files installed with the admin API, and Fors comes with one for Källa. Choosing a preset replaces the text in
*Manifest (JSON)*, which you can then edit. *None, paste a manifest* is the choice when you have a manifest of your own. If
it is the only choice, no presets are installed or they could not be read.

### Manifest

*Manifest (JSON)*, under *Add from manifest* on the *Integrations* page, is the text that says which integration and
credential keys to create. It can have at most 64,000 characters. The shortest one names an integration and one key:

```json
{
  "schemaVersion": 1,
  "integration": { "name": "My.Platform" },
  "credentialKeys": [{ "name": "api" }]
}
```

Names in a manifest can have letters without accents, digits, dots, underscores and hyphens, and start with a letter or
digit. A key for which the manifest gives no other settings has no limits, no check for personal data, and may be used from
anywhere.

With `owner` the integration gets a team you choose by its code. Without it, a new integration is placed in a team made from
its own name, or in one that already has that code. The preview says which, and you can change it afterwards under *Owner
team*. [Provisioning from a manifest](../../docs/integrations.md#provisioning-from-a-manifest) describes every setting.

### Preview

*Preview*, under *Add from manifest* on the *Integrations* page, shows what the manifest would create. Nothing is saved. Each
key has one of three states:

| State | Meaning |
|---|---|
| *Will be created* | The key is missing and is created. |
| *Exists, unchanged* | The integration has the key. It is left as it is, also where its settings differ from the manifest. |
| *Revoked, not created again* | The key was revoked. It is not brought back. |

Warnings under the list say which settings differ, and which team the integration is placed in when the manifest names none.
If you edit the manifest, the preview is out of date and you have to choose *Preview* again.

### Create

*Create*, under *Add from manifest* on the *Integrations* page, creates what the preview shows as missing: the integration,
its credential keys and, if needed, the owner team and its department. It is greyed out until there is a preview of the
manifest as it stands, and when everything already exists. It never changes or removes anything. Each thing created is
recorded in the audit log.

### Copy the secrets now

*Copy the secrets now* is the dialog that opens after *Add from manifest* has created credential keys. It shows the secret of
each new key, with a *Copy* button for each. Give each secret to the service it is named after. *Done* works when you have
ticked *I've stored the secrets somewhere safe*, and until then the dialog cannot be closed.

## What you can do here

On the *Integrations* page you connect a system, move it to another team, pause it and delete it. Every change is recorded in
the audit log.

### Connect a system by hand

To connect a system without a manifest, create the integration and then its first credential key:

1. Choose *New integration* on the *Integrations* page.
2. Enter a *Name* and choose the *Owner team*.
3. Choose *Create integration*. It appears in the table with 0 credential keys.
4. Open [Keys](/keys) and choose *New key*.
5. Enter a *Name* that says which service will use the key.
6. Open *Advanced*, choose the integration under *Used through* and then *Credential*. *Team* changes to the owner team.
7. Under *Integration access*, tick what the service may read. Leave both boxes empty if it only sends requests to models.
8. Choose *Create key*, and give the secret to those who run the system.

Make one credential key per service. You can then replace one of them without touching the others.

### Connect a system from a manifest

To connect a system with all its credential keys in one step, use a manifest. Those who run the system usually have one, or
it is among the presets:

1. Choose *Add from manifest* on the *Integrations* page.
2. Choose a preset, or paste the text in *Manifest (JSON)*.
3. Edit it if needed, for example to name an owner team.
4. Choose *Preview*, and read the list of keys and the warnings.
5. Choose *Create*. The dialog *Copy the secrets now* opens.
6. Copy each secret and store it safely, tick *I've stored the secrets somewhere safe*, and choose *Done*.

The same manifest can be used again later, for example when the system has got a new service. Only what is missing is
created.

### Let a department connect its chatbot

To let a department's chatbot use the gateway through an integration, someone who manages keys for the department's team
makes an assigned key:

1. Choose *New key* on the [Keys](/keys) page.
2. Choose the *Team* that pays for the chatbot, and enter the chatbot's name.
3. Turn off *Allow all models* and choose models, if the chatbot should not use all of them.
4. Open *Advanced* and choose the integration under *Used through*. Keep the role *Assigned*, which only a gateway admin can
   change.
5. Choose *Create key*. There is no secret to copy.
6. Choose the key for the chatbot in the other system.

One question to a chatbot is often several requests, so set *Requests per minute* with that in mind.
[Used through](keys.md#used-through) says more about the two roles.

### Move an integration to another team

A gateway admin moves an integration to another team, for example when someone else takes over the system. Choose *Edit* on its
row, choose the new *Owner team* and then *Save integration*.

- Every credential key that is not revoked moves with it, and its next request is charged to the new team.
- Usage so far stays with the previous team and department, and so does what they have spent of their budgets.
- The new team's budgets, request policy and routing rules apply to the credential keys from then on.
- Assigned keys do not move. They belong to the departments' own teams.

The system needs no change, since its secrets stay the same.

### Pause a system

To pause a system that uses an integration, choose *Edit* on its row, turn off *Integration is active* and choose *Save
integration*. All its requests are then refused with `key_disabled`, and so are its chatbots. Turn it on again to let it
continue. To stop only one chatbot, turn off *Key is enabled* on its key instead.

### Delete an integration

To delete an integration that is no longer used, first revoke all its keys:

1. Search for the integration's name on [Keys](/keys).
2. Open each key and choose *Revoke…* in the menu beside *Edit*.
3. On the *Integrations* page, choose *Delete…* in the menu beside *Edit*, and then *Delete integration*.

This cannot be undone. The revoked keys keep their history but are no longer tied to the integration, and the audit log keeps
the integration's history.

## When something looks wrong

When a system that uses an integration has problems, ask for the error code and the message. They say whether the whole
system is stopped or one chatbot.

### All of the system's chatbots have stopped

When every chatbot of an integration has stopped, look at the integration and at the credential key the system signs in with:

- `key_disabled` with "The integration the API key belongs to is deactivated.": turn on *Integration is active*.
- `key_disabled` with "The API key is temporarily disabled.": turn on *Key is enabled* on the credential key.
- `key_disabled` with "The team or department that owns the API key is deactivated.": turn the owner team or its department
  on again under [Organisation](/organisation), or move the integration to another team.
- `key_expired` or `key_revoked`: open the credential key on [Keys](/keys). Give an expired key a later date. If a revoked
  one was rotated, put the new key's secret in the system. Otherwise create a new credential key.
- `invalid_api_key`: the system sends no key or a wrong one.
- `address_not_allowed`: the credential key's *Allowed client addresses* do not include the server the system calls from.

### One chatbot has stopped

When one chatbot of an integration has stopped and the others work, find out the error code. It is in the answer that the system
got, so look in its log. Then open the chatbot's assigned key on [Keys](/keys):

| Code | What to do |
|---|---|
| `key_disabled` | Turn on *Key is enabled*, or turn on the team or department that owns the key. |
| `key_expired` | Edit the key and give it a later *Expiry date*. |
| `key_revoked` | Create a new assigned key and choose it in the other system. |
| `delegation_not_allowed` | Check that the key is assigned to this integration, that its *Data residency* has a place in common with the credential key's, and that the system signs in with a credential key. |
| `integration_only` | The key was used directly. It only works through the integration. |

Other codes, such as `budget_exceeded` and `model_not_allowed`, mean the same as for any key.

### The integration cannot be deleted

The message "The integration has keys that are not revoked and cannot be deleted. Deactivate it instead, or revoke its keys
first." means that at least one key still works or can work again. Search for the integration on [Keys](/keys) and revoke what is left. A key
that has expired must first get a later date, because an expired key cannot be revoked.

A key that was rotated with a grace period counts until the period has ended. Wait until then, or revoke the key.

### The manifest is refused

When *Preview* shows errors for a manifest, each error names the setting it is about:

- "The manifest is not valid: …": the text is not correct JSON, or a setting is misspelt. The message says where.
- "'schemaVersion' must be 1.": the line with the version is missing or wrong.
- "There is no team with the code …": use the code of a team that exists, or add `teamName` and `departmentCode` so that the
  team is created. A new department also needs `departmentName`.
- "… has the unknown scope …": the message lists the ones that exist.

### The manifest did not change a key

*Add from manifest* never changes a credential key that exists. The preview then shows *Exists, unchanged* and a warning that
names the settings that differ. Change them on the key itself, on the [Keys](/keys) page.

### A secret was lost before it was stored

If the secret of a credential key is lost, a gateway admin can open the key on [Keys](/keys) and choose *Copy* under *Secret
key*. This is recorded in the audit log. If someone else may have seen the secret, rotate the key instead and give the system
the new one.

### The integration cannot be chosen for a key

If an integration is missing from *Used through* in the form for a key, it is probably inactive: turn on *Integration is
active*. If someone has just created it, reload the page. For a key that already exists the choice is not offered at all: a
key's integration is set when the key is created.

## Related

- [Keys](keys.md)
- [Organisation](organisation.md)
- [Integrations: how they work](../../docs/integrations.md)
- [Error codes](../../docs/errors.md)
- [Data API access](data-access.md), for systems that read usage data instead of calling models
