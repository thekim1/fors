# Identity provider and roles

The admin UI and admin API sign people in through your existing OpenID Connect provider: Keycloak, AD FS or Entra ID.
The gateway itself never sees those users; applications call it with virtual keys. This page explains the access levels,
then how to set up each identity provider so the admin API gets the roles, departments and teams it needs.

The development Keycloak realm in `dev/keycloak` is for local runs only. In production, `FORS_OIDC_AUTHORITY` in `deploy/.env`
points at your own provider. The settings below are also in the [runbook](runbook.md), *Identity provider*. Without a
provider of your own, the optional [Keycloak project](keycloak.md) runs a production Keycloak next to the gateway, with
the realm below already set up; it can also broker Entra ID, AD FS or Active Directory, so the same token shape comes
from the organisation's directory.

## Access levels

| Who | Signs in with | Can do |
|---|---|---|
| **Gateway admin** (`gateway-admin`) | The identity provider | Everything, in every department |
| **Department admin** (`department-admin`) | The identity provider | Manage teams, keys and budgets in their own departments |
| **Viewer** (`viewer`) | The identity provider | Read usage, PII incidents and the catalogue in their own departments |
| **Team admin** (`team-admin`) | The identity provider | Create, change, rotate and revoke the keys of their own teams |
| Signed in, no role | The identity provider | Only the catalogue; every other page and API call is refused with 403 |
| Application | A virtual key (`Authorization: Bearer`) | Call the gateway's `/v1` API within the key's policies |
| Integration (BI, SIEM) | A client-credentials token or a Data API key | Read the [Data API](data-access.md) with the permissions it was given |

The four admin roles come from the `roles` claim (or a group, see [Claim mapping](#claim-mapping)). There is no default
role. A user can have several roles; the highest one counts, except team admin, which adds its teams' keys to whatever
the other roles give.

### Department scope

Department admins and viewers only see the departments listed in their `departmentCodes` claim. Each value is matched
against a department's **cost-centre code** (*Organisation* in the admin UI), so the codes in the identity provider must
be the same as those in the gateway. A department admin or viewer with no codes sees no data at all. A gateway admin sees
every department whatever their codes are.

Scoping applies to departments and everything under them: teams, keys, budgets, alerts, usage, PII incidents and the CSV
export.

**Member groups.** Instead of (or besides) a code on each account, a gateway admin can give a department **member
groups** (*Organisation › Edit department*): values of the identity provider's group claim, one per line. A user whose
group claim (`Oidc:GroupClaim`, default `groups`) holds one of them gets that department's code at sign-in, as if the
`departmentCodes` claim had listed it.

- A member group is whatever the claim holds: an object id with Entra ID, a group name with Keycloak and AD FS. It is
  compared ignoring case, like the groups in `Oidc:RoleGroups`.
- A group gives the department's scope only, **never a role**. A user in a member group who has no role still sees nothing.
- Only the token is read. A group the token does not show adds nothing, and Entra ID leaves the group claim out for a
  user in more groups than fit in a token (about 200): that user gets the codes of the `departmentCodes` claim only.
  So the result can be narrower than the configuration says, never wider.
- Only active departments count. A change applies at the user's next sign-in, like every other claim.
- `/bff/user` lists where each code came from in `departmentSources` (`claim` or `group`).
- The provider must put the groups in the token: Keycloak with a *Group Membership* mapper (claim `groups`, *Full group
  path* off), Entra ID with *Token configuration → Add groups claim* (security groups), AD FS with the `group` claim it
  already issues for the role groups.

Platforms connected as an [integration](integrations.md) read the same member groups from the gateway and apply the
same rule, so a department's members are set in one place.

### Team scope

Team admins manage the keys of the teams listed in their `teamCodes` claim. Each value is matched exactly against a
team's **team code**, which a gateway admin or the department's admin sets on the team (*Organisation › Edit team*).
A team without a code has no team admins. Codes are unique across all teams.

A team admin can do everything with those keys that a department admin can: create them (the secret is shown once),
change every setting (models, residencies, PII policy, attachments, provider tools and storage, content guard, request
policy, limits, IP ranges, expiry), rotate and revoke them (an integration's credential key they only revoke). They cannot reveal a stored secret, edit the team, set
budgets or read usage; the admin UI shows them **Keys** and the **Catalogue** only.

The team code alone decides: a team admin's department codes do not give them other teams' keys. A user who is both
viewer of a department and team admin of a team elsewhere reads the department's usage and manages only the team's keys.
A department admin who is also team admin manages the keys of their departments and of their teams, but edits only the
teams of their own departments.

### What each role can do

| Area | Gateway admin | Department admin | Viewer |
|---|---|---|---|
| Overview, usage, PII incidents, CSV export | All departments | Own departments | Own departments |
| Catalogue (models and base URL) | Yes | Yes | Yes |
| Teams | Create, edit, delete | Create, edit, delete in own departments | – |
| Departments | Create, edit, delete | See own | See own |
| Keys: create, edit, rotate, revoke | Yes | In own departments | – |
| Keys: reveal a stored secret (audited) | Yes | – | – |
| Keys: choose allowed providers | Yes | Left unchanged | – |
| Team codes (who are a team's team admins) | Yes | For teams in own departments | – |
| Budgets and alerts | Yes | For own departments, teams and keys | – |
| Providers, models, routes, routing rules | Yes | – | – |
| Settings, request logging | Yes | – | – |
| Operations (provider health, circuits) | Yes | – | – |
| Audit log | Yes | – | – |
| Data API access (clients and keys) | Yes | – | – |
| Integrations: create, edit, delete; credential keys and their scopes | Yes | – (revoke credential keys of own teams) | – |
| Keys: assign a key to an integration (assigned key) | Yes | In own departments | – |
| API reference (`/openapi`, `/scalar`) | Yes | – | – |

A **team admin** has a column of their own: keys of their own teams (create, edit, rotate, revoke; allowed providers
left unchanged, as for department admins) and the catalogue. Every other row is –.

Every change is written to the audit log with the user's `sub` claim (or name) as the actor.

### Sessions

A sign-in lasts 8 hours (a secure, HttpOnly cookie; no sliding expiry). The UI offers to extend it before it runs out,
but a session never lasts more than `Admin:MaxSessionHours` (12) from sign-in: then the user signs in at the identity
provider again. Roles, department codes and team codes are read at sign-in, so a role change in the identity provider applies at the
latest after that limit, or at once when the user signs out and in again. Sessions are stored on the server (Redis): signing
out ends the session, also for a copied cookie.

## What the admin API needs from the provider

Register one client (in the examples called `fors-admin`):

- **Flow**: authorization code with PKCE (S256). A client secret is optional; with one, enter it in the
  [setup wizard](#setup-mode), or declare it with the authority: `init-deployment.sh --oidc-authority ...
  --oidc-client-secret-file`, where it becomes the `Oidc__ClientSecret` secret file (Portainer: `FORS_OIDC_CLIENT_SECRET`).
- **Redirect URI**: `https://<admin host>/signin-oidc`
- **Post-logout redirect URI**: `https://<admin host>/signout-callback-oidc`

Register these exact addresses, never a wildcard: the admin API builds them from the request's `Host` header. Also set
`FORS_ADMIN_SIGNIN_HOSTS` (`Admin:SignInHosts`) to the admin host, which refuses a sign-in on any other name.
- **Scopes**: `openid`, `profile` and `email` are always requested; add one more with `FORS_OIDC_EXTRA_SCOPE` (or the
  wizard's extra scopes).
- **Sign-out**: the provider's discovery document must have an `end_session_endpoint`.

And these claims **in the ID token** (not only in the access token):

| Claim | Value |
|---|---|
| `roles` | `gateway-admin`, `department-admin`, `viewer` and/or `team-admin` |
| `departmentCodes` | The cost-centre codes the user may see; repeated claims, a JSON array or a single string |
| `teamCodes` | Team admins only: the team codes whose keys they manage; same formats |
| `name`, `email` | Shown in the UI |
| `sub` | The actor in the audit log |

### Claim mapping

If the provider cannot issue claims with exactly those names and values, map them in the gateway instead of changing the
provider: in the setup wizard (it takes the claim names and extra scope too), or in `deploy/.env` (the Portainer stack's variables; for local runs,
the same keys as `Oidc:<Setting>` in AppHost user secrets), which wins and locks the wizard's field. The role groups are
deployment values only:

| Env variable | Setting | Default | Purpose |
|---|---|---|---|
| `FORS_OIDC_ROLE_CLAIM` | `Oidc:RoleClaim` | `roles` | Claim holding the role names |
| `FORS_OIDC_DEPARTMENT_CLAIM` | `Oidc:DepartmentClaim` | `departmentCodes` | Claim holding the department codes |
| `FORS_OIDC_TEAM_CLAIM` | `Oidc:TeamClaim` | `teamCodes` | Claim holding the team codes; set it to the group claim to use group names as team codes |
| `FORS_OIDC_GROUP_CLAIM` | `Oidc:GroupClaim` | `groups` | Claim holding group names |
| `FORS_OIDC_GROUPS_GATEWAY_ADMIN` | `Oidc:RoleGroups:gateway-admin` | | Groups that grant the role, `;`-separated, case-insensitive |
| `FORS_OIDC_GROUPS_DEPARTMENT_ADMIN` | `Oidc:RoleGroups:department-admin` | | As above |
| `FORS_OIDC_GROUPS_VIEWER` | `Oidc:RoleGroups:viewer` | | As above |
| `FORS_OIDC_GROUPS_TEAM_ADMIN` | `Oidc:RoleGroups:team-admin` | | As above |
| `FORS_OIDC_EXTRA_SCOPE` | `Oidc:ExtraScopes:0` | none | One more scope to request, for example `groups` or `allatclaims` |

Group mapping means you do not need roles in the identity provider at all: put people in AD groups and list the groups.
For example, `FORS_OIDC_GROUPS_GATEWAY_ADMIN=GG-Llm-Admins` and `FORS_OIDC_GROUPS_VIEWER=GG-Llm-Readers;GG-Economy`.
The [Keycloak project](keycloak.md#realm-files) sends group names in `groups` too, including groups from an LDAP
federation; there, a group with realm-role mappings is the simpler way and also serves other systems in the same realm.
The admin API reads the group claim only to derive roles and team codes and does not keep it in the session.

**Teams from AD groups.** With one AD group per team, team codes need no attribute in the identity provider: set
`FORS_OIDC_TEAM_CLAIM=groups` (the group claim), give each team its group name as team code (for example
`GG-Llm-Team-Kontaktcenter`) and list the groups whose members are team admins in `FORS_OIDC_GROUPS_TEAM_ADMIN`, or
list the team groups themselves there to make every member a team admin. Every group then counts as a team code, but
only codes that a team has grant anything.

### Sign-in values in the database

The authority, client id, client secret, claim names and extra scope can also be stored in the database instead of the
deployment ([setup mode](#setup-mode) in the admin console sets them). Each value comes from the deployment's
`Oidc:*` setting when that is set (an empty value, as Compose passes an unset variable, counts as unset), else from the
database, else from the defaults in the table above; *Settings* shows each value's source (`GET /api/settings/sign-in`).
The role groups (`Oidc:RoleGroups:*`) are always deployment values. A stored client secret is encrypted with the shared
Data Protection key ring and never shown; if the key ring cannot read it (a replaced certificate without the old one), the
admin API logs why and refuses sign-in as not configured rather than signing in without it. A change, stored or in the
deployment, applies to the next sign-in on every admin API instance without a restart; sessions already open stay valid.
Without any authority the admin API still starts, and a sign-in answers `409 sign_in_not_configured`.

### Setup mode

Setup mode sets the sign-in values above in a browser wizard (the admin console's `/setup`), so a deployment need not type
the authority, client id or client secret into its variables. The API is in [admin-api.md](admin-api.md#setup-mode-bffsetup).

- **Setup is an explicit state** in the database, open only before its first completion and after a re-open, for one hour
  from its opening. Nothing else opens it: a missing settings row, a stored secret the key ring cannot read, a deployment
  value that was removed or a restored database leaves it closed, the admin API logs why, and sign-in is refused as not
  configured until it is fixed (by the deployment's values, or by re-opening). The one exception: a database restored from
  before the last re-open, while `Setup:Reopen` still holds the newer value, opens setup once more for an hour. Empty the
  variable before a restore.
- **A declared deployment does not see the wizard** unless you re-open setup on it (`Setup:Reopen`). A deployment that sets `Oidc:Authority` (`FORS_OIDC_AUTHORITY`) declares
  its sign-in: at its start setup counts as completed, no setup code is printed and `/bff/setup` answers 404. The default
  client `fors-admin` is public, so a client secret cannot tell; every deployment before setup mode sets the authority, so an
  upgrade changes nothing. A deployment that should use the wizard leaves the authority unset.
- **The setup code** is printed on the admin API's standard output while setup is open, with the wizard's address and when
  it expires: `adminapi: setup mode is open until … Setup code: XXXXX-XXXXX-XXXXX-XXXXX-XXXXXX`. Read it in the container's log
  (`docker compose logs adminapi`, Portainer's log view, `kubectl logs`); every instance prints the same code, because it is
  an HMAC of the setup secret (`Setup__Secret`, generated by the deployment) over a nonce in the database. It never goes
  through the logger, so it is not in the OTLP export (a collector that ships container output would carry it; it is void
  once setup closes). Without a setup secret there is no setup mode: the admin API logs an error and setup stays closed. The
  code is worth a gateway admin while setup is open, since its holder chooses the identity provider.
- **Wrong codes are throttled, never counted**: after 20 wrong codes in a minute an instance answers further wrong ones
  `429`, on top of the per-address limit. The code is compared first, so the right code always gives a session at once: a
  flood of wrong codes cannot keep the deployer out, and nothing is stored. 128 bits need no hard stop. Wrong codes are a
  sampled security event.
- **A test sign-in before saving.** The wizard sends the candidate values; the admin API checks the provider's discovery
  document and keys (`https` only outside Development, no redirects, nothing of the answer returned) and starts a real
  authorization-code sign-in with PKCE at the candidate provider with the candidate client and the admin API's own redirect
  URI (`/signin-oidc`, so nothing extra is registered). The callback must come from the browser that started the test (a
  cookie binds it). It exchanges the code, validates the id token and runs the same claim mapping as a real sign-in, with
  the candidate's claim names and the deployment's role groups. The wizard shows who signed in, the roles, groups and
  departments, and whether the person comes out as a `gateway-admin`. A failure names the step, never the provider's answer.
- **Whose secret goes where.** A stored client secret is sent only to the provider and client it was stored for; for another
  authority or client id the secret is typed again (or an empty one given, for a public client). A deployment's
  `Oidc:ClientSecret` goes only to the deployment's own authority. Both are checked again before the token request.
- **Saving** needs a passed test with exactly the saved values by a person who came out as a gateway admin. Values the
  deployment sets are not stored, so a stale stored authority never sits beside a deployment one. Setup is then completed
  and closed; the audit entry names the tested person (whoever the chosen provider says signed in), with the setup session
  as its session.
- **Afterwards** the provider, client and secret change only in setup mode, never from an admin session: there is no write
  route under `/api`. To re-open, give `Setup:Reopen` (`FORS_SETUP_REOPEN`) a new value, for example today's date, and restart
  the admin API: setup opens once, for an hour, with a new code; the value is consumed then, so a restart with the same value
  opens nothing. While it is open the existing sign-in keeps working. Or set the value in the deployment, which always wins.
- **In the deploy forms** (the Portainer stack, `init-deployment.sh` with `compose.prod.yaml`, Kubernetes): without
  `FORS_OIDC_AUTHORITY` (`Oidc__Authority`) a new deployment starts for the wizard; each form generates the setup secret
  and passes `FORS_SETUP_REOPEN` (`Setup__Reopen`). Where the code is and what to check:
  [runbook](runbook.md#first-start-without-an-authority-the-setup-wizard); upgrading: [upgrade guide](upgrade-guide.md#0110-setup-mode-and-integration-manifests-without-an-owner).
- Security events `admin.setup.opened`, `admin.setup.code_refused`, `admin.setup.session`, `admin.setup.test` and
  `admin.setup.completed` (2008–2012, [data-access.md](data-access.md)) record each step with the address.

**What the setup code is worth, and what is accepted** (an independent security review of the implementation, 2026-11-16):

- **The code is a gateway-admin credential for the hour.** Its holder chooses the identity provider, and on a re-open with
  a provider the deployment sets, the claim names it does not set; either can make the holder a gateway admin. That is the
  design: the code is read from the container's output, which only someone with access to the host or its logs has. Treat
  that output as you treat the deployment's secrets, finish setup soon after the admin API starts, and watch for
  `admin.setup.session` events you did not cause. A deployment that sets `Oidc:Authority` never opens setup unless `Setup:Reopen` is used. Sessions
  signed in before a change of provider stay valid until they end (`Admin:MaxSessionHours`).
- **A code holder can make the admin API call an `https` address of their choice** (the candidate's discovery document, keys
  and token endpoint) and learn whether it answered, from the failure's step. Nothing of an answer comes back, no redirect is
  followed, and only hosts with a certificate the admin API trusts get past the TLS step.
- **Anyone can send requests to the sign-in paths** (`/bff/login`, the callback `/signin-oidc`, `/bff/logout`), so they
  are bounded before anything is signed in. The admin API reads the sign-in values for them at most once every 2
  seconds per instance, however many requests arrive; an instance other than the one that completed setup therefore
  follows a change of the values within 2 seconds. A callback that claims to be a setup test's answers 404 with nothing
  more read while setup is closed, and while it is open at most 20 a minute per client address reach the database
  (`429` beyond that). The address is the one behind the trusted proxies, whatever `Admin:AuditSourceAddress` keeps: the
  setting decides what is written down, not how the limit counts, so with `None` one caller's flood does not hold back
  another's callback. Behind a proxy that is not among the trusted proxies every caller has the proxy's address and
  shares its count, as for the other limits.
- **A passed test stands for the claim mapping it ran with** (the claim names and the deployment's role groups, besides
  the values): if those differ when setup is completed, for example during a rolling change of `Oidc:RoleGroups`, the
  answer is `values_changed` and the test is run again.
- **A restored or emptied database can open setup again** on a deployment that does not set the authority: a backup from
  before setup was completed, an emptied database, or a backup older than the `Setup:Reopen` value still in the deployment.
  Only a new code is printed. Empty `Setup:Reopen` before a restore, and complete setup or set the authority afterwards.

## Keycloak

Use a realm you already have (for example one federated to Active Directory), or the optional
[Keycloak project](keycloak.md), whose realm file `deploy/keycloak/realm/10-gateway.json` does every step below. The
development realm `dev/keycloak/fors-realm.json` is a working example too.

1. **Client.** *Clients → Create client*: client ID `fors-admin`, OpenID Connect. Turn on *Standard flow* only. *Client
   authentication* on gives a confidential client (copy the secret from *Credentials*), off a public one. Under
   *Advanced → Proof Key for Code Exchange Code Challenge Method*, choose `S256`.
   Set *Valid redirect URIs* to `https://<admin host>/signin-oidc`, *Valid post logout redirect URIs* to
   `https://<admin host>/signout-callback-oidc` and *Web origins* to `https://<admin host>`.
2. **Roles.** Create realm roles `gateway-admin`, `department-admin`, `viewer` and `team-admin`, and give them to users or groups.
   With AD federation, the LDAP provider's *role-ldap-mapper* can create these roles straight from AD groups.
3. **Role claim.** In the client's dedicated scope (*Client scopes → fors-admin-dedicated*), add a *User Realm Role* mapper:
   token claim name `roles`, multivalued, *Add to ID token* on.
   Alternative: a *Group Membership* mapper (claim `groups`, *Full group path* off, *Add to ID token* on) plus
   `FORS_OIDC_GROUPS_*`.
4. **Department codes.** Store them in a user attribute `departmentCodes`. In Keycloak 24 and later, first declare it under
   *Realm settings → User profile*, or Keycloak drops it. With AD, an LDAP *user-attribute-mapper* can fill it from an AD
   attribute that holds the cost-centre code. Then add a *User Attribute* mapper: user attribute and token claim name
   `departmentCodes`, multivalued, *Add to ID token* on.
   **Team codes** work the same way: a user attribute `teamCodes` (declared in the user profile) and a *User Attribute*
   mapper to the claim `teamCodes`. Or use groups, see [Claim mapping](#claim-mapping).
5. **Gateway.** Enter the authority `https://keycloak.example.se/realms/<realm>`, the client id and, for a
   confidential client, the secret in the [setup wizard](#setup-mode), which shows the redirect URIs of step 1 and tests
   the sign-in. Or declare them:
   ```bash
   FORS_OIDC_AUTHORITY=https://keycloak.example.se/realms/<realm>
   FORS_OIDC_CLIENT_ID=fors-admin
   ```

## Entra ID

1. **App registration.** *Entra ID → App registrations → New registration*, single tenant. Under *Authentication*, add the
   *Web* platform with both redirect URIs: `https://<admin host>/signin-oidc` and
   `https://<admin host>/signout-callback-oidc`. Under *Certificates & secrets*, create a client secret (the Web platform
   needs one).
2. **App roles.** Under *App roles*, create four roles with the values `gateway-admin`, `department-admin`, `viewer` and `team-admin`
   (allowed member types *Users/Groups*). Assign users or groups to them in *Enterprise applications → (the app) → Users
   and groups*; assigning groups needs Entra ID P1 or P2. The roles arrive in the `roles` claim of the ID token, so no
   mapping is needed. To make sure only assigned users can sign in, set *Assignment required?* to *Yes* on the enterprise
   application.
3. **Email.** Under *Token configuration*, add the optional claim `email` to the ID token.
4. **Department codes.** Entra has no ready-made claim for this. Put the cost-centre code in a user attribute (for example
   `extensionAttribute1`, synced from AD with Entra Connect), then in *Enterprise applications → (the app) → Single
   sign-on → Attributes & Claims* add a claim named `departmentCodes` with that attribute as source. For the claim to be
   issued without a custom signing key, set `"acceptMappedClaims": true` in the app registration's *Manifest*. If the
   claim gets another name, set `FORS_OIDC_DEPARTMENT_CLAIM` to it.
5. **Gateway.** Enter the authority `https://login.microsoftonline.com/<tenant id>/v2.0`, the application (client) id
   and the client secret in the [setup wizard](#setup-mode). Or declare them:
   ```bash
   FORS_OIDC_AUTHORITY=https://login.microsoftonline.com/<tenant id>/v2.0
   FORS_OIDC_CLIENT_ID=<application (client) id>
   ```
   and the secret with `init-deployment.sh --oidc-client-secret-file <file>` (Portainer: `FORS_OIDC_CLIENT_SECRET`). The
   secret's expiry date can be noted in the wizard as a reminder.

Prefer app roles to the `groups` claim: Entra puts group object ids (not names) in it, and replaces the list with a link
when a user is in more than 200 groups. If you use groups anyway, list the object ids in `FORS_OIDC_GROUPS_*`.

## AD FS

AD FS 2016 or later.

1. **Application group.** *AD FS Management → Application Groups → Add*: *Server application accessing a web API*. Name the
   server application `fors-admin` (its client identifier goes in `FORS_OIDC_CLIENT_ID`), add the redirect URIs
   `https://<admin host>/signin-oidc` and `https://<admin host>/signout-callback-oidc`, and generate a shared secret. For
   the web API, use the client identifier as its identifier, so the ID token is issued for the same application.
2. **Permissions.** On the web API, permit the server application the scopes `openid`, `profile`, `email` and
   `allatclaims`. `allatclaims` copies the claims from the rules below into the ID token; request it with
   `FORS_OIDC_EXTRA_SCOPE=allatclaims`.
3. **Issuance transform rules** on the web API:
   - *Send LDAP Attributes as Claims* (store *Active Directory*): `Token-Groups - Unqualified Names` → outgoing type
     `Group`, `E-Mail-Addresses` → `E-Mail Address`, `Display-Name` → `Name`, and the AD attribute that holds the
     cost-centre code (for example `departmentNumber`) → outgoing type `departmentCodes` (typed in by hand).
   - Or, instead of groups: *Send Group Membership as a Claim*, one rule per role: the AD group, outgoing type `Role`,
     value `gateway-admin` (and so on). Then set `FORS_OIDC_ROLE_CLAIM=role` and leave the group settings empty.
4. **Gateway.** Enter the authority, client identifier, shared secret, the scope `allatclaims` and the group claim in the
   [setup wizard](#setup-mode); the role groups are always deployment values. Or declare them all:
   ```bash
   FORS_OIDC_AUTHORITY=https://adfs.example.se/adfs
   FORS_OIDC_CLIENT_ID=fors-admin
   FORS_OIDC_EXTRA_SCOPE=allatclaims
   FORS_OIDC_GROUP_CLAIM=group
   FORS_OIDC_GROUPS_GATEWAY_ADMIN=GG-Llm-Admins
   FORS_OIDC_GROUPS_DEPARTMENT_ADMIN=GG-Llm-DepartmentAdmins
   FORS_OIDC_GROUPS_VIEWER=GG-Llm-Readers
   ```
   and the shared secret with `init-deployment.sh --oidc-client-secret-file <file>`. AD FS writes the group claim as
   `group`; with qualified names (`Token-Groups - Qualified by Domain Name`) the values look like `DOMAIN\GG-Llm-Admins`.

## Check the setup

Only Keycloak is tested end to end: local accounts, a brokered sign-in through a stand-in provider and LDAP
federation against a test directory ([Keycloak](keycloak.md#identity-providers-brokered-or-direct)). The Entra ID and AD FS steps are the intended mapping;
check them against your own provider:

1. Sign in to the admin UI, then open `https://<admin host>/bff/user`. It shows the `roles` and `departmentCodes` the API
   received after mapping, without the tokens, and in `departmentSources` whether each code came from the claim or from
   a department's member group.
2. Sign in once as each role and check what you can see and change against the table above.
3. Sign in as a department admin and check that other departments' usage and keys are not visible.
4. Sign in as a team admin and check that only the keys of the teams with their team codes are listed. In local runs the
   Keycloak user `team-admin` manages the seeded team *Digitalisering & AI* (team code `digitalisering-ai`).
5. If you use member groups: sign in as a user who has no department code but is in a member group, and check that the
   department shows and that `/bff/user` lists its code with the source `group`. In local runs (a new Keycloak volume
   and a newly seeded database) the Keycloak user `group-member` is in the group `IFO-medarbetare`, a member group of
   the seeded department *Individ- och familjeomsorgen* (3000).
6. A user who can sign in but sees nothing has no role (or no department codes); an error on sign-in is usually a redirect
   URI or the authority URL. *Health and troubleshooting* in the [runbook](runbook.md#health-and-troubleshooting) has more.

**Local development against your provider.** Set `Oidc:Authority`, `Oidc:ClientId`, `Oidc:ClientSecret` and any mapping
settings in the AppHost user secrets. The AppHost then does not start the bundled Keycloak and passes the `Oidc:*`
settings to the admin API. Register the local admin callback URL (shown in the Aspire dashboard) at the provider.
