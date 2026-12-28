---
title: Organisation
kind: page
route: organisation
policy: manage
topics: [organisation]
also: [department, team, cost center, cost centre, org chart, team admin, member group, förvaltning, förvaltningar, avdelning, enhet, grupp, organisation, ansvarskod, kostnadsställe, medlemsgrupp, medlemsgrupper, teamkod, teamadministratör, skapa team, lägga till team, ta bort team, ta bort förvaltning, kan inte ta bort, omorganisation, byta namn, inaktivera, systemprompt, e-postavisering, mejl till förvaltningen, ser inte min förvaltning, förvaltningen saknas]
since: 0.18.0
generated: false
---

# Organisation

The *Organisation* page holds the departments and their teams. Departments own teams, teams own keys, and every request is
charged to the team and the department of its key.

## What it is for

The *Organisation* page is where you describe who uses the gateway and who pays for it. A department (_förvaltning_) has a
cost center. Its teams are the groups that own applications. Each key belongs to one team, so the structure decides three
things:

- **Costs:** what a key uses is counted on its team and department, in reports and against their budgets.
- **Access:** department admins and viewers see their departments, and team admins manage the keys of their teams.
- **Common rules:** a team's request policy applies to all its keys, and a routing rule can apply to a team or a department.

People are not listed here. Their roles come from the identity provider they sign in with. The page only holds the codes and
groups that connect a person to a department or a team.

## Who sees it

The *Organisation* page opens for gateway admins and department admins. A department admin sees only the departments that
their sign-in names.

| Role | Sees | Can change |
|---|---|---|
| *Gateway admin* | All departments and teams | Departments, teams and email notifications |
| *Department admin* | Their own departments and those departments' teams | The teams and the email notifications. The buttons *New department* and *Edit* for the department are not there. |
| *Viewer* and *Team admin* | Nothing | The page is not in the menu. |

[Roles and what they can open](../reference/roles.md) describes the roles.

## What is on it

The *Organisation* page lists the departments on the left, with cost center code and number of teams. The chosen department
is shown beside the list: its budget, its member groups, its teams and its email notifications. On a narrow screen you see
either the list or the department. The chosen department is in the address, so you can send a link to it.

### Department budget

The department's panel on the *Organisation* page shows one budget: the active monthly one or, without that, another active
budget of the department. The bar says how much is used, and its marks are the alert levels. "No budget set for this
department." means that there is no active budget. You set and change budgets under [Budgets & alerts](/budgets), where all
of them are listed.

### Teams

The table *Teams* on the *Organisation* page has one row per team in the chosen department.

| Column | Shows |
|---|---|
| *Team* | The name and the description. A click on the name opens the form. |
| *Keys* | How many keys the team has, revoked and expired ones included. |
| *Status* | *Active* or *Inactive*. |

The button *Keys* on a row opens the [Keys](/keys) page with that team's keys. The menu beside it holds *Delete team…*.

### Name

*Name*, in the forms for a department and a team, is what they are called in lists, reports, emails and alerts. It is
required and can have at most 200 characters. Use the official name of the department. Two teams in the same department
cannot have the same name. A changed name does not affect the keys, but a routing rule whose condition compares the name
must be changed too.

### Cost center

*Cost center*, in the form for a department, is the code (_ansvarskod_) that the department's costs are charged to. It is
required, can have at most 50 characters, and no other department can have it.

The code also decides who sees the department. The identity provider sends each department admin's and viewer's codes, and
they must be exactly the same as the ones here. If you change the code, those people lose the department until their codes
at the identity provider are changed too and they have signed in again. People who come in through a member group get the
new code when they sign in again. The CSV export under *Usage* shows the code the department has now, for older costs too.

### Member groups

*Member groups*, in the form for a department, gives people the department through a group at the identity provider instead
of a code on each account. Write one group per line, exactly as the provider sends it: Entra ID sends object ids, and AD FS
and Keycloak send group names. Capital letters do not matter. At most 50 groups with at most 256 characters each.

- A user in one of the groups sees the department after their next sign-in.
- A group never gives a role. Someone without a role still sees nothing of the department.
- An inactive department's groups give nothing.

The provider must send the groups in the group claim, which is shown under [Sign-in](/settings/sign-in).
[Department scope](../../docs/identity-and-roles.md#department-scope) says how to set that up.

### Department

*Department*, in the form for a new team, is the department the team belongs to. The list holds the departments you manage,
and the one you were looking at is already chosen. It cannot be changed after the team is created. To move a team, create a
new one in the other department, create new keys there and revoke the old ones.

### Description

*Description*, in the form for a team, says what the team uses the gateway for. It is optional, can have at most 1,000
characters and is shown under the team's name on the *Organisation* page. It has no effect on requests.

### Team code

*Team code*, in the form for a team, decides who the team's team admins are. A person with the role *Team admin* and this
code in their sign-in creates, changes, rotates and revokes the team's keys themselves. The code is compared exactly,
capital letters included. It can have at most 100 characters, and only one team can have it.

Without a code the team has no team admins, and only department admins and gateway admins manage its keys. If you change or
clear the code, the team admins who have the old one lose the team's keys on the *Keys* page. The keys themselves keep
working.

The code comes from the team claim, which is shown under [Sign-in](/settings/sign-in). If that claim holds groups, use the
group's name as the team code. [Team scope](../../docs/identity-and-roles.md#team-scope) says more.

### Monthly budget

*Monthly budget (USD)* is shown in the form for a new team. It is optional and gives the team a cost budget per calendar
month, with alerts at 50, 80 and 100 percent. When it is used up, requests with the team's keys are refused with
`budget_exceeded`. Leave it empty for no budget. You change it later under [Budgets & alerts](/budgets).

### Active

*Active* is shown when you edit a department or a team. Turn it off to retire it without deleting anything. All its keys
then stop: requests are refused with `key_disabled` and the message "The team or department that owns the API key is
deactivated." The keys still look active on the *Keys* page. An inactive department stops the keys of all its teams, and is
not emailed.

Turn *Active* on again, and the keys work as before.

### Request policy

*Request policy*, in the form for a team, changes the requests of all the team's keys on their way to the model. All of it
is optional and empty for a new team. A key can have a policy of its own, and what is set there wins.

- *Max output tokens* is the longest answer a request can get, from 1 to 1,000,000. A request that asks for more is lowered
  to it, and one that does not say gets it. It is used for text answers, not for pictures or audio.
- *System prompt* is placed before the application's own instructions, at most 8,000 characters. A key with its own system
  prompt uses only that one.
- *Default parameters* are used when a request leaves them out, written as JSON such as `{"temperature": 0.2}`.
- *Forced parameters* are always used, whatever the request says, written as JSON.

Each of the two last fields takes at most 20 parameters. The model, the messages, streaming, provider tools and provider
storage cannot be set: the form answers, for example, "A policy cannot set 'model'." Default and forced parameters are
combined with the key's own by name.

### Email notifications

*Email notifications*, at the bottom of a department on the *Organisation* page, says whether the department is emailed
about its own keys and budgets, and where. Department admins and gateway admins see it and choose *Change* to set it.

*On* or *Off* is the department's own choice. The section also shows the addresses, when the last email was sent, and why
the last one was refused if it was. An email holds names and amounts, never questions or answers.

### Send email notifications

*Send email notifications*, in the form for a department's email, turns the emails on. It is off from the start. An email is
sent when a key in the department expires within 14 days, and when a budget or token quota of the department, its teams or
its keys passes an alert level. The department is told once about each thing. Turning it off keeps the addresses.

Nothing is sent until a gateway admin has turned on email notifications for Fors under [Settings](/settings/email).

### Email addresses

*Email addresses*, in the form for a department's email, is where the notifications go. Write one per line, at most 20.
Everyone sees the others' addresses. At least one is needed to turn the emails on. A shared mailbox is better than a
person's address, because it keeps working when someone leaves.

## What you can do here

On the *Organisation* page you add and change departments and teams, retire the ones that are no longer used, and choose
where a department is emailed. Every change is recorded in the audit log.

### Add a department

Only a gateway admin can add a department:

1. Choose *New department*.
2. Enter the *Name* and the *Cost center*. The code must be the one that the identity provider sends for the department's
   people.
3. Enter *Member groups* if people should see the department through a group.
4. Choose *Create department*. The department opens.
5. Add its teams, and set a budget under [Budgets & alerts](/budgets) if it should have one.

People with the code or the group see the department. Those who come in through a group sign in again first.

### Add a team

A department admin adds teams to their own departments, and a gateway admin to all:

1. Choose the department in the list, and then *Add team*.
2. Check the *Department* and enter a *Name*.
3. Enter a *Team code* if the team should manage its own keys.
4. Enter a *Monthly budget (USD)* if the team should have a spending limit.
5. Choose *Create team*.
6. Choose *Create key*. The *Keys* page opens with the form for a new key, and the team is chosen. The team needs a key
   before it can send requests. Choose *Done* to stay.

If the message is "The team exists, but its budget was not saved", choose *Set budget* and add the budget there.

### Let a team manage its own keys

To let people in a team manage the team's keys without seeing the rest of the department, make them team admins:

1. Click the team's name on the *Organisation* page.
2. Enter a *Team code*, and choose *Save changes*.
3. At the identity provider, give the people the role `team-admin` and the same code in the team claim.
4. Ask them to sign in again. They then see the *Keys* page with only their teams' keys.

They do not see costs or budgets. [Team scope](../../docs/identity-and-roles.md#team-scope) says how to use groups instead.

### Change a department

To change a department's name, cost center or groups, a gateway admin chooses the department on the *Organisation* page and
then *Edit*. *Save changes* applies the change. Before you change the *Cost center*, make sure that the codes at the
identity provider can be changed at the same time: people with the old code lose the department at once.

### Change a team

To change a team, click its name in the table on the *Organisation* page, change what you need and choose *Save changes*.
Keys and their secrets are not affected. A changed *Request policy* applies to the team's requests within seconds, so try it
on one key first if you are unsure: a key has a request policy of its own under *Advanced*.

### Get emails about a department

To have a department emailed when its keys expire or its budgets fill up:

1. Choose the department on the *Organisation* page.
2. Under *Email notifications*, choose *Change*.
3. Turn on *Send email notifications*.
4. Enter the *Email addresses*, one per line.
5. Choose *Save changes*. The section shows *On* and the addresses.

The first email holds everything that already needs attention.
[Email notifications](../../docs/email-notifications.md#departments) says more.

### Retire a team or a department

To stop a team or a department that has had keys, make it inactive:

1. Open the form for the team (click its name) or the department (choose *Edit*).
2. Turn off *Active* and choose *Save changes*. All its keys stop within seconds.

This can be undone. If only some applications should stop, revoke their keys on the *Keys* page instead.

### Delete a team or a department

A team can be deleted only if it has never had a key, and a department only if it has no teams. Deleting cannot be undone.

1. Choose *Delete team…* in the menu on the team's row, or *Delete department…* in the menu beside *Edit*.
2. Choose *Delete team* or *Delete department* in the dialog.
3. If routing rules belong only to it, choose what happens to them: *Deactivate them (recommended)* keeps the rules switched
   off until a gateway admin gives them a new owner, and *Delete them* removes them.

Routing rules that have other owners too keep applying to those. Only a gateway admin can delete a department.

## When something looks wrong

Most problems on the *Organisation* page are about who sees a department, or about something that stands in the way of a
delete.

### Someone does not see their department

If a person does not see their department on the *Organisation* page, in *Usage* or elsewhere, ask them to open
*Your access* in the menu under their name. It lists their roles and department codes.

- **No role:** give them the role *Department admin* or *Viewer* at the identity provider. A member group does not give a
  role.
- **The code is missing:** give them the department's code at the identity provider, or add their group to *Member groups*.
- **The code is there:** compare it with the *Cost center*. They must be exactly the same.
- **They are in a member group but the code is missing:** check that the group is written as the provider sends it and that
  the department is active. Entra ID leaves out the groups for a person who is in very many.

Changes at the identity provider and in *Member groups* apply when the person signs in again.

### A team admin does not see their team's keys

If a team admin does not see the team's keys, ask them to open *Your access* in the menu under their name. Under *Teams* it
lists their team codes. The code must be exactly the same as the *Team code* on the *Organisation* page, capital letters
included. If it is missing, it is not in the team claim. After a change at the identity provider they must sign in again.

### Delete is greyed out

*Delete team…* is greyed out while the team has keys, and revoked and expired keys count too. Keys cannot be deleted, so a
team that has had a key stays. Turn off *Active* on it instead. *Delete department…* is greyed out while the department has
teams.

A delete can also be refused with "The team owns an integration and cannot be deleted." Give the integration another owner
team under [Integrations](/integrations), or ask a gateway admin to do it.

### Every key in a team stopped working

If all keys in a team are refused with `key_disabled` although they look active on the *Keys* page, the team or its
department is inactive. Look for *Inactive* in the table and beside the department's name on the *Organisation* page, open
the form and turn on *Active*. If the code is `budget_exceeded` instead, look at the budgets of the team and the department.

### The form cannot be saved

When the form for a department or a team cannot be saved, the message says why:

| Message | What to do |
|---|---|
| "The change conflicts with existing data." | Another department has the same *Cost center*, or another team in the department has the same *Name*. |
| "Another team already has this team code." | Choose another *Team code*. The other team can be in a department you do not see. |
| "Someone changed this, after you opened it. Nothing was saved." | Choose *Load the new values* and make your change again. What you typed is replaced. |

A gateway admin can see the name of the person who changed a team.

### The department gets no emails

If a department gets no emails, look at *Email notifications* on the *Organisation* page:

- *Off*: choose *Change* and turn on *Send email notifications*.
- "Nothing is sent yet": a gateway admin has to turn on email notifications under [Settings](/settings/email).
- "The last email was refused": the text after it says why. Correct the addresses if the mail server refused a recipient.
  After a refusal Fors tries again after 15 minutes, or within 5 when you save.
- *On* and no message: the department is told once about each thing, so perhaps nothing new has happened. Look in the junk
  folder. If the mail server fails for everyone, only a gateway admin sees it, under [Settings](/settings/email).

An inactive department is never emailed.

## Related

- [Keys](keys.md)
- [Budgets & alerts](budgets.md)
- [Settings, Sign-in](settings-sign-in.md)
- [Roles and what they can open](../reference/roles.md)
- [Identity provider and roles](../../docs/identity-and-roles.md)
- [Email notifications](../../docs/email-notifications.md)
