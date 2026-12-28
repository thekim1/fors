---
title: Settings, Sign-in
kind: page
route: settings/sign-in
policy: admin
topics: [settings, access]
also: [login, log in, SSO, single sign-on, OIDC, OpenID Connect, identity provider, Entra ID, Keycloak, AD FS, claim, scope, client secret, logga in, inloggning, inloggningen fungerar inte, kan inte logga in, identitetsleverantör, behörighet, roller, grupper, klienthemlighet, hemligheten har gått ut, byta inloggning, setup, installationsguide, setup-kod, ser bara katalogen]
since: 0.18.0
generated: false
---

# Settings, Sign-in

*Sign-in* under *Settings* shows how people sign in to the admin console: which identity provider is used, and where in its
answer Fors finds roles, departments and teams. The section only shows the values. They are changed in setup mode or in the
deployment.

## What it is for

The *Sign-in* section under *Settings* is for finding out why someone cannot sign in, or gets the wrong access. People sign
in with your organisation's identity provider, such as Keycloak, Entra ID or AD FS. The provider sends claims, which are
named values about the person, and Fors reads the person's roles, departments and teams from them.

It is about the admin console only. Applications do not sign in: they use [keys](keys.md).

## Who sees it

The *Sign-in* section under *Settings* is for gateway admins. Nobody can change the values there, not even a gateway admin.
That way, someone who gets hold of an admin session cannot change who may sign in.

## What is on it

The *Sign-in* section under *Settings* has one row per value. *Not set* means that there is none. Each value has a mark that
says where it comes from, and the text below the rows says when the values were last changed in setup.

### Where a value comes from

The mark after each value in the *Sign-in* section says where it is set, and so where you change it.

| Mark | Meaning | Change it |
|---|---|---|
| *Set by the deployment* | It is one of the deployment's settings, `Oidc:*`. It always wins. | In the deployment |
| *Set in setup* | It was entered in the setup wizard and is stored in the database. | In setup mode |
| *Default* | Nobody has set it, and Fors uses its own value. | In setup mode or in the deployment |

### Provider address

*Provider address*, in the *Sign-in* section, is the identity provider's address (its issuer), where people are sent to sign
in. It must start with `https://`. There is no default: without an address nobody can sign in.

### Client ID

*Client ID*, in the *Sign-in* section, is the name the admin console is registered under at the identity provider. The
default is `fors-admin`. It must be the same as at the provider, or the provider refuses the sign-in.

### Role claim

*Role claim*, in the *Sign-in* section, is the claim that holds the person's roles. The default is `roles`. Fors knows the
roles `gateway-admin`, `department-admin`, `viewer` and `team-admin`. A person without any of them can sign in, but sees
only the catalogue.

A role can also come from a group. Which groups give which role is always set in the deployment, under `Oidc:RoleGroups`,
and is not shown in this section. [Claim mapping](../../docs/identity-and-roles.md#claim-mapping) lists the settings.

### Group claim

*Group claim*, in the *Sign-in* section, is the claim that holds the person's groups. The default is `groups`. Fors uses the
groups for two things: roles, by the groups the deployment maps to them, and departments, by the *Member groups* that a
gateway admin gives a department under [Organisation](/organisation).

### Department claim

*Department claim*, in the *Sign-in* section, is the claim that holds the codes of the departments a department admin or
viewer may see. The default is `departmentCodes`. A code must be exactly the same as the department's *Cost center* under
[Organisation](/organisation).

### Team claim

*Team claim*, in the *Sign-in* section, is the claim that holds the codes of the teams whose keys a team admin manages. The
default is `teamCodes`. A code must be exactly the same as the *Team code* of the team under [Organisation](/organisation).
If this is the same claim as the *Group claim*, group names are used as team codes.

### Extra scopes

*Extra scopes*, in the *Sign-in* section, are what Fors asks the identity provider for besides `openid`, `profile` and
`email`, which it always asks for. There are none by default. Some providers send groups or other claims only when a certain
scope is asked for, such as `allatclaims` for AD FS.

### Client secret

*Client secret*, in the *Sign-in* section, says whether the admin console has a secret at the identity provider. The secret
itself is never shown.

| Text | Meaning |
|---|---|
| "None (public client)" | No secret is used. That is right if the provider has a public client. |
| "Set" | There is one. If it was entered in setup, the date is shown, and the expiry date if someone entered one. |
| "Stored, but the admin API cannot read it" | There is a stored secret that cannot be used, and nobody can sign in until it is entered again. |

The expiry date is only a reminder. Fors does not warn when it comes near, so put it in your own calendar too.

## What you can do here

In the *Sign-in* section under *Settings* you check the values. To change them you need access to the deployment.

### Check a person's access

To see what a person's sign-in gave them, ask them to open *Your access* in the menu under their name. It lists their roles,
and the codes of their departments and teams. Compare it with the claims in the *Sign-in* section and with what the identity
provider sends. A change at the provider applies when the person signs in again. A session lasts at most 12 hours, unless
the deployment has set another limit.

### Change the sign-in in setup mode

To change a value with the mark *Set in setup* or *Default*, open setup mode. You need access to the deployment and to the
admin API's log.

1. Give `FORS_SETUP_REOPEN` (`Setup:Reopen`) a new value in the deployment, for example today's date, and restart the admin
   API. Setup opens for one hour.
2. Find the setup code in the admin API's log, on the line that starts with `adminapi: setup mode is open until`.
3. Open `/setup` at the console's address, or choose *Set up sign-in* on the sign-in page, and enter the *Setup code*.
4. On the step *Sign-in values*, change what you need. *Claims and scopes* holds the claims and the extra scopes. If you
   change the address or the client ID, enter the client secret again if there is one.
5. Choose *Test sign-in*, and sign in as a gateway admin in the window that opens.
6. On the step *Save*, choose *Save and close setup*.

The current sign-in keeps working until you save. The new values apply to the next sign-in, and people who are signed in
stay so. Whoever has the setup code can choose the identity provider, so treat it as a password.

### Change a value set by the deployment

To change a value with the mark *Set by the deployment*, change its setting where Fors is deployed and restart the admin
API. Setup mode shows such a value but cannot change it. [Claim mapping](../../docs/identity-and-roles.md#claim-mapping)
lists the settings, and the
[runbook](../../docs/runbook.md#identity-provider-existing-keycloak-ad-fs-entra-id-active-directory) says where they are
written.

### Renew the client secret

To renew the client secret before it expires, create a new one at the identity provider and keep the old one for now. Then
enter the new one where the old one is set. In setup mode, follow
[Change the sign-in in setup mode](#change-the-sign-in-in-setup-mode), where you can also enter when the new secret expires.
If the values are marked *Set by the deployment*, the secret is the file `Oidc__ClientSecret` (in Portainer the variable `FORS_OIDC_CLIENT_SECRET`), and the
admin API is restarted with the new one. Sign out and in again to check that it works, and then remove the old secret at the
provider.

## When something looks wrong

When nobody can sign in, the *Sign-in* section under *Settings* cannot be opened either. Use the message on the sign-in page
and the admin API's log.

### The sign-in could not be completed

The message "The sign-in could not be completed" on the sign-in page means that the identity provider sent the person back,
but the sign-in failed. If it happens once, try again: it was interrupted or took too long. If it happens to everyone, the
usual causes are:

- The client secret has expired or is wrong.
- The identity provider does not let the person or the console sign in.
- The clocks of the admin API and the identity provider differ.

Open setup mode and choose *Test sign-in*: a test that fails says which step failed and what to do. If the provider shows an
error page of its own instead, the *Client ID* is often wrong, or the redirect address `https://<admin host>/signin-oidc` is
not registered there.

### Sign-in is not set up

The message "Sign-in is not set up." on the sign-in page means that Fors has no identity provider it can use. Either no
provider address is set, the address is not a full `https://` address, or the stored client secret cannot be read. The admin
API's log says which. Set the address in the deployment, or open setup mode and enter the values.

A client secret becomes unreadable when the certificate that protects stored secrets is replaced, for example after a
restore. Enter it again in setup mode.

### Someone signs in but sees only the catalogue

If a person can sign in but sees only the catalogue, they have no role that Fors knows. *Your access* in the menu under
their name then says "None: you see the catalogue only." Check at the identity provider that the person has the role, and
that it is sent in the claim shown as *Role claim*. The claims must be in the ID token. If your roles come from groups,
check that the groups are sent in the *Group claim* and that the deployment maps the group to the role.

### Someone sees no departments or teams

If a department admin or viewer sees no data, their department codes are missing or wrong. The same goes for a team admin
without keys and the team codes. *Your access* in the menu under their name shows the codes Fors got. No codes means that
the identity provider does not send the claim shown as *Department claim* or *Team claim*. Codes that are there must be
exactly the same as the ones under [Organisation](/organisation).

### Setup does not open

If the sign-in page has no *Set up sign-in* after a restart, setup mode is not open. It opens for one hour, once for each
new value of `FORS_SETUP_REOPEN`: give it another value than the last one and restart again. If it still does not open, the
admin API's log says why, for example that the setup secret is missing. The
[runbook](../../docs/runbook.md#health-and-troubleshooting) lists the causes.

## Related

- [Organisation](organisation.md)
- [Roles and what they can open](../reference/roles.md)
- [Identity provider and roles](../../docs/identity-and-roles.md)
- [Setup mode](../../docs/identity-and-roles.md#setup-mode)
- [Keycloak](../../docs/keycloak.md)
