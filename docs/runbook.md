# Operational runbook

## Ownership and production prerequisites

Assign a service owner, on-call function, DPO/security contacts and records owner.
Approve RPO/RTO, retention, IdP, providers, egress policy and restore procedures.
Use a managed Linux Docker host (Docker 28+, Compose supporting `!override`/`!reset`),
municipal PKI and external HTTPS OIDC. The development Keycloak realm is not production IAM.
`Ollama:Enabled` is local run-mode only; publishing with it enabled fails explicitly.
For production Ollama/vLLM, provide an independently managed approved HTTPS endpoint
with municipal network/egress controls rather than deploying an unhardened HTTP container.
Read [security/compliance](security-and-compliance.md) before introducing real data.

## Quick start (recommended)

Download a release bundle ([Releases](#releases)), or build and push the images yourself
([Build and release](releasing.md#build-the-images-yourself)), then run `deploy/init-deployment.sh` on the Docker host and
`docker compose -f deploy/compose.prod.yaml --env-file deploy/.env up -d --wait`.
The script generates everything in *Nonsecret deployment inputs* and *Certificate and secret
layout* below (internal CA, certificates, secrets, `deploy/.env`) and prints the OIDC redirect
URIs to register. Sign-in to the admin console is either declared with `--oidc-authority` (and
`--oidc-client-secret-file` for a confidential client) or, without them, set in the setup wizard after the first `up`
(*First start without an authority* below). It never overwrites existing secrets; `--renew-certs` re-issues service
certificates (generated leaves last 825 days, the CA and Data Protection certificate 10 years).
`deploy/certs/ca.key` signs them: move it off the host after setup and bring it back only for
`--renew-certs` (anyone who can read it can issue certificates the services trust). `--renew-ca`
replaces the internal CA and re-issues its certificates; run it once on installations set up before
the CA got its `keyUsage` extension (strict clients such as Python 3.13 refuse such a CA), then
restart the stack.
For municipal PKI, replace the generated certificate files (same names) before starting.
The sections below describe the same layout for operators who provision it by other means.

## Portainer and other hosts without shell access

`deploy/compose.portainer.yaml` is the same hardened stack configured **only through environment
variables**, for operators who cannot run `init-deployment.sh` (Portainer, managed Docker hosts).
Paste it into a Portainer stack (Web editor) or deploy the repository's file via Git, and set the
variables listed at the top of the file. **A new stack needs only `FORS_DOMAIN`** (or `FORS_GATEWAY_HOST`) and the images;
the `compose.portainer.yaml` attached to a GitHub release pins its images, so with it `FORS_DOMAIN` alone is enough. The
rest is optional: host names, ports, claim mapping, and the sign-in variables. With `FORS_DOMAIN=example.se` the gateway API is `llm.example.se`, the admin UI
`llm-admin.example.se` and the gateway's public URL `https://llm.example.se`; `FORS_GATEWAY_HOST`, `FORS_ADMIN_HOST` and
`FORS_GATEWAY_PUBLIC_URL` each override their default, and a stack that sets `FORS_GATEWAY_HOST` needs no `FORS_DOMAIN`. The images must be in a registry the
host can pull from. The `compose.portainer.yaml` attached to a GitHub release already points at that
release's images (by digest), so the image variables are optional there.

A one-shot `bootstrap` container creates the internal CA, certificates, passwords, key pepper and
Redis ACL in the `fors-certs` and `fors-secrets` volumes on first start; the services still read them
as read-only files, never as environment variables. It is idempotent: secrets are never regenerated,
service certificates are re-issued when they expire within 30 days, the hostnames change or the CA changed
(restart the stack to renew; redeploying runs bootstrap again). An internal CA without the `keyUsage` extension
(created before it was added) is replaced automatically and all certificates are re-issued. The CA key stays in the
`fors-certs` volume because bootstrap needs it; restrict who can read Docker volumes on the host. `FORS_OIDC_CLIENT_SECRET`, if used, is the one secret
you enter yourself; it is stored in the Portainer stack's environment, so restrict who can view it (or enter it in the
setup wizard, where it is stored encrypted instead).

- **Sign-in.** Without `FORS_OIDC_AUTHORITY` the stack starts for the setup wizard: the end of the `bootstrap`
  container's log names its address (`https://<admin host>:9443/setup`, or `https://<admin host>/setup` behind a proxy),
  and the setup code is in the `adminapi` container's log (*Containers › adminapi › Logs*, the line
  `adminapi: setup mode is open until … Setup code: …`). See *First start without an authority* below. To declare the
  sign-in instead, set `FORS_OIDC_AUTHORITY` (and `FORS_OIDC_CLIENT_ID`, `FORS_OIDC_CLIENT_SECRET` as needed) before the
  first deploy: the wizard then never opens, and the bootstrap's log says so. `FORS_OIDC_CLIENT_SECRET` is written only
  together with `FORS_OIDC_AUTHORITY`; the bootstrap names it when it is left out, and an example value left in either.
- **Re-opening setup** (to change the provider, client or secret later): set `FORS_SETUP_REOPEN` to a new value (for
  example today's date) and *Update the stack*; a new code is in the `adminapi` log, valid for an hour. The value is
  consumed, so leaving it in place opens nothing more. Empty it before restoring a database.

- **Back up** `fors-secrets/.pepper` and `fors-certs/data-protection.pfx` (for example
  `docker run --rm -v <stack>_fors-secrets:/s alpine cat /s/.pepper`). Deleting the stack's volumes loses
  them, and a database restored without them is unusable.
- Ports default to `0.0.0.0`; behind Nginx Proxy Manager or another proxy follow *Reverse proxy and PKI*
  (two hostnames, HTTPS upstreams) and firewall the ports to the proxy.
- PKI-issued certificates are not supported by this variant; use `compose.prod.yaml` with
  `init-deployment.sh` for that.
- **Following the newest release.** Each release also tags its images `:latest` (pre-releases do not), so the image
  variables can be `ghcr.io/<owner>/<repo>/gateway:latest` (and `adminapi`, `migrations`, `dataapi`) instead of a version.
  To upgrade, read the [upgrade guide](upgrade-guide.md) for the new version, then **Update the stack** with **Re-pull image
  and redeploy** switched on; *Settings > Version* in the admin UI says when a new release is out. Without the re-pull,
  Portainer keeps the `:latest` it pulled before. To roll back or hold a version, set the variables to that version's tag.
  Keep all four on the same tag: the migrations image must match the services. It updates the database schema and the
  grants by itself before the services start. A release that changes the stack file says so in the upgrade guide.
- `compose.portainer.yaml` is generated: edit `compose.portainer.template.yaml`,
  `portainer/bootstrap.sh` or the postgres/redis config files, then run `deploy/build-portainer-stack.sh`
  (CI fails if the generated file is stale).

## Identity provider (existing Keycloak, AD FS, Entra ID, Active Directory)

The development Keycloak realm (`dev/keycloak`) is for local runs only; **production uses an existing OIDC
provider or the optional [Keycloak project](keycloak.md)** (`deploy/keycloak`), either set as `FORS_OIDC_AUTHORITY` in
`deploy/.env` (the Portainer stack's variable, Kubernetes' `Oidc__Authority`) or entered in the setup wizard (*First
start without an authority* below). The admin API needs a client
(authorization code + PKCE; redirect URIs `https://<admin host>/signin-oidc` and
`/signout-callback-oidc`) and these
claims **in the ID token** (step-by-step setup per provider and what each role may do:
[Identity provider and roles](identity-and-roles.md)):

| Claim | Meaning |
|---|---|
| `roles` | `gateway-admin`, `department-admin`, `team-admin` and/or `viewer` |
| `departmentCodes` | Department codes a `department-admin`/`viewer` may see (strings or a JSON array) |
| `teamCodes` | Team codes whose keys a `team-admin` may manage (strings or a JSON array) |
| `name`, `email` | Display |

If the provider cannot emit those names or values, remap them instead of changing the provider
(in the setup wizard, which takes them with the provider, or as settings in `deploy/.env`, which win and lock the wizard's field; for local
runs the same keys as `Oidc:<Setting>` in AppHost user secrets):

| Setting | Env variable | Purpose |
|---|---|---|
| `Oidc:RoleClaim` / `DepartmentClaim` | `FORS_OIDC_ROLE_CLAIM` / `FORS_OIDC_DEPARTMENT_CLAIM` | Read roles/department codes from a differently named claim (`role`, `department`) |
| `Oidc:TeamClaim` | `FORS_OIDC_TEAM_CLAIM` | Claim holding team admins' team codes (default `teamCodes`; `groups` uses group names as team codes) |
| `Oidc:GroupClaim` | `FORS_OIDC_GROUP_CLAIM` | Claim holding group names (default `groups`) |
| `Oidc:RoleGroups:<role>` | `FORS_OIDC_GROUPS_GATEWAY_ADMIN`, `_DEPARTMENT_ADMIN`, `_VIEWER`, `_TEAM_ADMIN` | Groups (`;`-separated, case-insensitive) that grant a role, so no IdP-side roles are needed |
| `Oidc:ExtraScopes:0` | `FORS_OIDC_EXTRA_SCOPE` | Additional scope to request (`groups`) |
| `Oidc:ClientSecret` | `--oidc-client-secret-file` (init script) | Confidential client; stored as the `Oidc__ClientSecret` secret file. Only with the deployment's authority; without one, enter the secret in the setup wizard |

Users without a granted role can sign in but are refused (403) by the role policies; there is no default role.

**Active Directory.** Do not talk LDAP directly; use one of:

1. *An existing Keycloak federated to AD (recommended if one exists).* Create a client `fors-admin` in
   the realm. Add the AD groups to the realm via the LDAP provider's *group-ldap-mapper* (or
   *role-ldap-mapper* to get realm roles named `gateway-admin` etc. directly) and a token mapper:
   either *User Realm Role* with claim `roles`, or *Group Membership* (full path off) with claim
   `groups` plus `FORS_OIDC_GROUPS_*`. Map an AD attribute (for example `department`) to a user attribute with the
   LDAP *user-attribute-mapper* and expose it with a *User Attribute* mapper, claim `departmentCodes`, multivalued.
   Add all mappers to the ID token. Authority: `https://<keycloak>/realms/<realm>`.
2. *AD FS* (OpenID Connect application group): issue the AD group membership (`group` claim, names
   as the token shows them, e.g. `DOMAIN\\GG-Llm-Admins`) and a department attribute as claims in the ID token. Set
   `FORS_OIDC_GROUP_CLAIM=group`, `FORS_OIDC_DEPARTMENT_CLAIM=<claim>` and `FORS_OIDC_GROUPS_*`. Authority:
   `https://<adfs>/adfs`.
3. *Entra ID (hybrid AD)*: app roles named `gateway-admin` etc. arrive in `roles` with no mapping; the
   department needs an optional or custom claim. Authority: `https://login.microsoftonline.com/<tenant>/v2.0`.

Only the Keycloak realm defaults are tested end to end; the AD FS and Entra settings are the intended
mapping and should be verified against the real IdP: sign in, then check `/bff/user`, which shows the
`roles` and `departmentCodes` the API received. Test all three roles and department scoping.

### First start without an authority: the setup wizard

A deployment that does not set `FORS_OIDC_AUTHORITY` (Kubernetes: `Oidc__Authority`) starts with sign-in not configured
and opens **setup mode** for an hour at the admin API's first start. Rules, risks and the API:
[identity and roles](identity-and-roles.md#setup-mode).

1. **Read the setup code** on the admin API's output (it never goes through the logger or OTLP):
   `docker compose -f deploy/compose.prod.yaml --env-file deploy/.env logs adminapi | grep 'Setup code'`; Portainer:
   the `adminapi` container's log; Kubernetes: `kubectl -n <ns> logs deploy/adminapi | grep 'Setup code'` (every pod
   prints the same code). The line reads `adminapi: setup mode is open until 2026-11-16 07:20 UTC. Setup code: …`.
2. **Open `https://<admin host>/setup`** (with `:9443` without a proxy) and enter the code. The wizard shows the redirect
   URIs to register at the provider (`/signin-oidc`, `/signout-callback-oidc`), takes the authority, client id, client
   secret and, when the token differs from the defaults, the claim names and extra scope.
3. **Test the sign-in** in the same browser. Saving needs a passed test by a person who comes out as `gateway-admin`
   (a role in the token, or a group in `FORS_OIDC_GROUPS_GATEWAY_ADMIN`). Saving completes setup and closes it.

The code is a gateway-admin credential for the hour: treat the container's output like the deployment's secrets, and
finish soon after the start. A restart within the hour prints the same code; while setup was never finished, a start
after the hour opens a new hour with a new code. The admin API reaches the candidate provider's discovery document, keys
and token endpoint over HTTPS, so its egress must allow that host ([network and ports](network-and-ports.md#outbound-egress)).
The wizard does not set the Data API's token issuer: set `FORS_DATA_AUTHORITY` for it.

**Re-opening.** Give `FORS_SETUP_REOPEN` (Kubernetes: `Setup__Reopen`) a new value, for example today's date, and restart
the admin API (`up -d`, *Update the stack*, `deploy.sh`): setup opens once more for an hour with a new code, and the
existing sign-in keeps working meanwhile. Values the deployment sets stay locked. Re-opening needs the setup secret
(`Setup__Secret`), which the Portainer bootstrap and `init-deployment.sh` generate; an installation from before setup
mode gets it as the [upgrade guide](upgrade-guide.md#0110-setup-mode-and-integration-manifests-without-an-owner) describes.

**Local development against an existing provider.** Set `Oidc:Authority` (and `Oidc:ClientId`,
`Oidc:ClientSecret`, any mapping settings above) in AppHost user secrets. The AppHost then does not start
the bundled Keycloak and passes all `Oidc:*` settings to the admin API. Register the local admin
callback URL (see the dashboard) at the provider. The test users from `dev/keycloak` no longer apply.

## Updates without downtime and Kubernetes

A single Compose stack is briefly down during an update. To avoid that, run two slots of the gateway and admin API
(`compose.rolling.yaml`, `init-deployment.sh --rolling`) behind your proxy and update with `deploy/rolling-update.sh`;
see [Updates without downtime](zero-downtime-updates.md). On Kubernetes, rolling updates are built in:
[Kubernetes](kubernetes.md). Check the release's *Rolling update* line in the [upgrade guide](upgrade-guide.md) first.

## Reverse proxy and PKI

Every port, firewall rule and egress destination, per setup: [Network and ports](network-and-ports.md).

`deploy/init-deployment.sh` supports three ways of exposing the stack. Pick the one that
matches your environment; they combine (a proxy in front, with PKI certificates behind it).

| Setup | Command | Public URLs |
|---|---|---|
| Direct, internal CA (default; tests, small sites) | `init-deployment.sh` | `https://host:8443` (gateway), `https://host:9443` (admin UI) |
| Behind a reverse proxy (Nginx Proxy Manager, nginx, F5, ingress) | `init-deployment.sh --proxy` | `https://llm.example.se`, `https://llm-admin.example.se` (443) |
| Certificates from your PKI | `init-deployment.sh --gateway-cert ... --gateway-key ... --admin-cert ... --admin-key ... [--ca-file chain.pem]` | as above |

**Proxy mode.** Both services only speak HTTPS, so the proxy terminates the public TLS
(with its own certificate for the public name) and **re-encrypts** to
`https://<docker-host>:8443` (gateway) and `https://<docker-host>:9443` (admin UI). Requirements:

- Two distinct hostnames, one per service: the proxy routes by name.
- Preserve the `Host` header (`proxy_set_header Host $host;`, the default in Nginx Proxy
  Manager). The admin UI builds its OIDC redirect URIs from it, so register
  `https://<admin host>/signin-oidc` and `/signout-callback-oidc` in the IdP.
- Send the client address in `X-Forwarded-For` (`proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;`,
  the default in Nginx Proxy Manager) and list the proxy's address under **Settings > Trusted proxies** in the admin
  UI. Without that, every request appears to come from the proxy: keys restricted to client addresses are refused
  and refused credentials are recorded with the proxy's address. See *Client addresses and trusted proxies* below.
  (No ASP.NET Core forwarded-header setting is involved; scheme and host need no forwarding because the upstream hop is HTTPS.)
- Gateway host: disable response buffering and allow long reads (streamed completions can run
  for minutes), and allow bodies of 100 MB: that covers the 100 MB of document conversion
  (`Gateway__MaxDocumentRequestBodyBytes`), the 50 MB of image edits (`Gateway__MaxImageRequestBodyBytes`) and the
  26 MB audio upload limit (`Gateway__MaxAudioRequestBodyBytes`); raise the proxy's limit with any of them.
  Disable request buffering as well, so uploaded recordings and documents are not written to the proxy's temporary
  files. Pass the WebSocket upgrade for live audio (`/v1/realtime`): the `Upgrade` and `Connection` headers, as in the
  nginx example; the gateway pings every 30 s, so the 600 s read timeout does not cut a quiet session.
- The upstream certificate is signed by the internal CA, so the proxy must either skip
  upstream verification (the nginx default; Nginx Proxy Manager does this) or trust
  `deploy/certs/ca.pem` and use `proxy_ssl_name gateway;` / `adminapi;`. With F5, import
  the CA into the server-side SSL profile.
- Every published port is bound to `0.0.0.0` in this mode: 8443/9443, the second slots 8444/9444 with `--rolling`,
  the Data API's 10443 and the Keycloak project's 11443 (its bind defaults to the admin API's). Restrict them to the
  proxy with the host firewall (or pass `--bind <address>` / put the proxy on the same host with `--bind 127.0.0.1`);
  the full list is in [Network and ports](network-and-ports.md).

`deploy/proxy/nginx.conf.example` holds the complete nginx configuration (the script writes a filled-in
`proxy/nginx.conf`). In **Nginx Proxy Manager**, create two Proxy Hosts:

| Setting | Gateway host | Admin UI host |
|---|---|---|
| Scheme / Forward host / port | `https` / Docker host / 8443 | `https` / Docker host / 9443 |
| SSL tab | your certificate, Force SSL, HTTP/2 | same |
| Websockets Support | **on** (live audio, `/v1/realtime`) | off |
| Advanced (custom nginx configuration) | `proxy_buffering off; proxy_request_buffering off; proxy_read_timeout 600s; proxy_send_timeout 600s; client_max_body_size 100m;` | `proxy_buffer_size 32k; proxy_buffers 8 32k; proxy_busy_buffers_size 64k; large_client_header_buffers 4 32k;` (the sign-in's cookies outgrow nginx's 4 KB default: without it, `502 Bad Gateway` after signing in until the user clears their cookies) |

### Client addresses and trusted proxies

A key can be restricted to client addresses (admin UI: key form, *Allowed client addresses*; one IP address or CIDR
network per line). The gateway compares them with the client address, which is the TCP connection's address unless the
connection comes from a **trusted proxy** (admin UI: *Settings > Trusted proxies*, gateway admins only). Then the gateway
reads `X-Forwarded-For` from the right, skips addresses that are themselves trusted proxies, and takes the first one that
is not as the client. Entries further left are never believed, because a client can put anything there.

- **List every proxy hop you operate**, for example both a load balancer and the nginx behind it. Find the address the
  gateway sees: the Settings page shows the address the admin API received the page request from, which is the proxy when
  the admin UI goes through the same proxy; otherwise look at *Source address* of refused credentials (Data API
  `security/auth-failures`, or the `gateway.auth.failed` security event).
- **Never trust addresses that clients also use.** A trusted address can claim to be any client. Trusting a whole office
  network, or `0.0.0.0/0` (refused by the admin API), would let anyone in it get past every key's address restriction.
- **Docker networks:** a proxy container on the same Docker network reaches the gateway from its container address, and a
  proxy on the host through the bridge's gateway address (often `172.17.0.1` or `172.18.0.1`), not the host's LAN address.
- **Changes apply within seconds** on every gateway instance (the admin API publishes a configuration change). A wrong list
  only affects keys with an address restriction; they are refused with `403 address_not_allowed`. Keys without a restriction
  keep working whatever the list holds.
- **IPv4 and IPv6:** an IPv4 client reaching a dual-stack socket is matched against IPv4 entries (`::ffff:192.0.2.1` counts as
  `192.0.2.1`). If clients may arrive over IPv6, list their IPv6 networks too.
- **Not a replacement for network controls.** Address restrictions limit where a leaked key works; they do not authenticate
  the caller. Keep the firewall rules on 8443/9443 described above.
- **Source address logging.** `Gateway:Security:SourceAddress` (truncated by default) applies to the recorded address only;
  the allow-list check always uses the full address in memory.

**PKI certificates.** Pass the certificate chain and key for each public name (the
leaf certificate file should include intermediates). `--ca-file` appends your root and
intermediates to the services' trust store, which also needs to cover the IdP and
approved providers if those use a private CA (`SSL_CERT_FILE` replaces the system store).
Because a PKI certificate seldom covers the internal name `gateway`, the admin API then reaches
the gateway's operations endpoint through its public URL (`FORS_GATEWAY_OPERATIONS_URL`
in `deploy/.env`): the container must be able to resolve and reach that name. Postgres and Redis
always keep internal certificates. PKI-supplied certificates are not touched by `--renew-certs`;
replace the files (or re-run with the options) before they expire and restart the services.

## Releases

Each [GitHub release](https://github.com/thekim1/fors/releases) has the bundle `fors-X.Y.Z.tar.gz` (Compose files, scripts,
Kubernetes manifests and these guides), `compose.portainer.yaml`, an SPDX SBOM and `SHA256SUMS`. The Compose files point at
that release's images on GHCR by digest, and the images can be pulled without signing in.

To upgrade a Compose installation, extract the new bundle next to the old one, move `deploy/.env`, `deploy/certs` and
`deploy/secrets` across, read the [upgrade guide](upgrade-guide.md), and run the same `up -d --wait`.

`GATEWAY_IMAGE`, `ADMINAPI_IMAGE`, `MIGRATIONS_IMAGE` and `DATAAPI_IMAGE` in `deploy/.env` override the pinned images, for
example to mirror them into an approved private registry. For a registry that needs a sign-in, log the host in:
`echo <token> | docker login <registry> -u <user> --password-stdin`.

How a release is made, and how to build the images yourself: [Build and release](releasing.md).

## Nonsecret deployment inputs

Set `GATEWAY_IMAGE`, `ADMINAPI_IMAGE`, `MIGRATIONS_IMAGE` (and `DATAAPI_IMAGE` with the Data API) to approved `repository@sha256:...`.
Set `FORS_CERTS_DIR`, `FORS_SECRETS_DIR` to absolute operator-managed directories.
Set `FORS_GATEWAY_PUBLIC_URL` (HTTPS). Sign-in: `FORS_OIDC_AUTHORITY` (HTTPS) and `FORS_OIDC_CLIENT_ID` declare it (empty
leaves it to the setup wizard, see *First start without an authority*); `FORS_SETUP_REOPEN` (empty) re-opens the wizard.
`FORS_ADMIN_SIGNIN_HOSTS` (admin API `Admin__SignInHosts`) names the hosts a sign-in may start on, separated by commas;
`init-deployment.sh` writes the admin host. Set it: the redirect URI is built from the request's `Host` header, and with this
set a sign-in on another name gets 400 instead of being sent to the provider. Empty allows any name, so that only the redirect
URIs registered at the provider decide.
Optional `FORS_GATEWAY_BIND/PORT` and `FORS_ADMIN_BIND/PORT` default to loopback:8443/9443.
`FORS_PROVIDER_ALLOWED_HOSTS` and `FORS_PROVIDER_ALLOW_PRIVATE` limit
[which addresses a provider may have](network-and-ports.md#which-addresses-a-provider-may-have).
For [integrations](integrations.md): `FORS_ADMIN_PUBLIC_URL` (gateway `Gateway__AdminUrl`, the admin console's address
handed to platforms on `/v1/fors/context`; `init-deployment.sh` writes it, empty leaves it out) and
`FORS_INTEGRATION_REQUESTS_PER_MINUTE` (admin API `Admin__IntegrationRequestsPerMinute`, default 60, per credential key
on `/integration/v1`), and `FORS_INTEGRATION_API_URL` (gateway `Gateway__IntegrationApiUrl`, the Integration API's address
as platforms reach it, for example `https://adminapi:8443/integration/v1`; empty leaves it out), the gateway's
`Gateway__OidcAuthority` (set from `FORS_OIDC_AUTHORITY`: the sign-in provider's address as `oidc_authority`; empty
hands out the one saved in the setup wizard), and
`FORS_INTEGRATION_MANIFESTS_DIR` / `FORS_INTEGRATION_SECRETS_DIR` (migration service; integration manifests to provision
on every deploy and where the new credential keys' secrets are written, see
[Provisioning from a manifest](integrations.md#provisioning-from-a-manifest); `FORS_INTEGRATION_MANIFEST` in the
Portainer stack).
Base interpolation also uses `GATEWAY_PORT`/`ADMINAPI_PORT` (set 8443). Its discarded
`POSTGRES_PASSWORD`, `REDIS_PASSWORD`, `KEY_PEPPER` placeholders may be empty: the override
**replaces** these environments and file secrets are authoritative. Never put actual
secrets in those variables, generated `.env` or Compose command arguments.

Loopback publication is intentionally conservative. Use separate approved listeners,
TLS pass-through or an explicitly configured trusted reverse proxy. The override does
not trust arbitrary forwarded headers; do not enable generic forwarded-header trust.
If TLS is terminated by a proxy, separately configure trusted proxy IPs/headers and
verify cookie/redirect origins; direct HTTPS deployment avoids this requirement.

## Certificate and secret layout

Directories are mounted read-only. PostgreSQL UID/GID 70, Redis 999, .NET apps 1654.
Ensure parent traversal and service-only read permissions; private files 0600 and
directories 0700 on Linux. Windows ACLs must restrict the source before transfer.
Do not mount another service's secrets into an app.

| Directory | Required files |
|---|---|
| certs/postgres | ca.pem, postgres.crt, postgres.key (SAN postgres) |
| certs/redis | ca.pem, redis.crt, redis.key (SAN redis) |
| certs/gateway | ca.pem, gateway.crt/key (SAN gateway, localhost and public name), data-protection.pfx |
| certs/adminapi | ca.pem, adminapi.crt/key (SAN adminapi, localhost and public name), data-protection.pfx |
| certs/migrations | ca.pem, data-protection.pfx |
| certs/dataapi | ca.pem, dataapi.crt/key (SAN dataapi, localhost and the Data API host); no Data Protection certificate |
| secrets/postgres | bootstrap_password, migrator_password, gateway_password, admin_password, data_password (Data API) |
| secrets/redis | users.acl based on users.acl.example, containing password SHA256 hash, not plaintext |
| secrets/migrations | ConnectionStrings__gatewaydb (fors_migrator), Security__KeyPepper, optional DataProtection__CertificatePassword |
| secrets/gateway | ConnectionStrings__gatewaydb (fors_gateway), ConnectionStrings__redis, Security__KeyPepper, optional DataProtection__CertificatePassword |
| secrets/adminapi | ConnectionStrings__gatewaydb (fors_admin), ConnectionStrings__redis, Security__KeyPepper, Setup__Secret (setup mode; at least 32 characters, generated once, no backup needed), Oidc__ClientSecret if a confidential client is declared (only with `Oidc__Authority`), optional DataProtection__CertificatePassword |
| secrets/dataapi | ConnectionStrings__gatewaydb (fors_data) only: no pepper, no Redis |

Use a secret manager to deliver files on a protected memory-backed mount. Application
files use `__` for config nesting. The HMAC pepper and Data Protection certificate must
be identical across relevant services; do not regenerate them on upgrade.

DB connection: `Host=postgres;Database=gatewaydb;Username=<role>;Password=<secret>;
SSL Mode=VerifyFull;Root Certificate=/run/certs/ca.pem;GSS Encryption Mode=Disable`.
Redis connection: `redis:6379,user=gateway,password=<secret>,ssl=true,sslHost=redis,abortConnect=false`.
`ca.pem` supplies trust for Redis/internal HTTPS (SSL_CERT_FILE); include the needed
municipal/intermediate trust, and maintain public CA trust for external providers.
Never disable certificate validation. The .NET chiseled images omit Kerberos libraries;
GSS encryption is disabled because verified TLS/SCRAM is the chosen authentication.

Data Protection uses a stable encryption certificate with private key, optionally a
password from file. Keep it separately backed up and tightly controlled. Demo
certificates are not production PKI. Database initialization creates three roles only
on an empty volume; the migration job applies schema and exact table/column permissions
at every start (`deploy/postgres/app-roles.sql`, part of the migrations image; revoked and granted again on every run): the gateway role reads only
what it routes and accounts with (not the audit log, Data API keys or the stored secrets of client keys) and cannot add Data Protection
keys (the admin API creates and rotates them); the admin role cannot change `UsageRetainedFrom`, which
only the retention function moves.
Changing password files alone does **not** change existing database role passwords.

Every environment but `Development` needs that certificate (`DataProtection__CertificatePath`), also a test environment
called `Staging`: without it the services do not start. Outside `Production` a throwaway environment can do without:
`DataProtection__AllowUnprotectedKeys=true` stores the key ring unencrypted in the database. (`Testing`, the environment of the repository's
own tests, needs none either.) A certificate added later encrypts the keys made from then on, not the ones already stored: the current key
stays as it is until the next is made, up to 90 days later.

Register `/signin-oidc` and `/signout-callback-oidc` for the admin public HTTPS origin,
code+PKCE, `roles` and `departmentCodes` claims. Test all three RBAC roles and department
scoping. IdP MFA and logout confirmation must be reviewed with users.

## Data API (optional)

The read-only Data API serves BI, management and security integrations over HTTPS; design and endpoints are in
[data-access.md](data-access.md). It runs as its own service with its own database role (`fors_data`, `SELECT` only,
and column by column on tables that hold secrets), so it can be deployed in a different network zone or left out.

1. **Start it.** `init-deployment.sh` and the Portainer bootstrap already create its certificate, password and
   connection string. Set `COMPOSE_PROFILES=data` (in `deploy/.env` or the Portainer stack) and `DATAAPI_IMAGE`, then
   `docker compose ... up -d --wait`. It listens on `FORS_DATA_BIND:FORS_DATA_PORT` (loopback:10443; 0.0.0.0 with
   `--proxy` or Portainer). Its certificate comes from the internal CA; for one from your PKI, put the Data API
   behind your proxy or API gateway on a third host name: `init-deployment.sh --proxy --data-host <name>` adds it to
   `proxy/nginx.conf` (without `--data-host` the name is the gateway's, which a proxy that routes by name cannot share),
   and on Kubernetes `example/ingress-dataapi.yaml` does the same. Existing installations need one superuser step
   first, see the upgrade guide.
2. **Register clients at your identity provider**, one per integration (an ETL job, a SIEM connector), using
   OAuth 2.0 client credentials. Each token needs:
   - `aud` = `fors-data-api` (`FORS_DATA_AUDIENCE`). Keycloak: an *Audience* mapper; Entra ID: the application ID URI of
     an app registration that represents the Data API.
   - The permissions it may use, as values of `scope`, `scp` or `roles`: `usage.aggregate` (management dashboards),
     `usage.detail` (data warehouse), `security.read` (SIEM), `catalog.read` (dimensions). Keycloak: realm roles
     mapped to a `roles` claim (see the `fors-data-dev` client in `dev/keycloak/fors-realm.json`); Entra ID: app roles
     granted to the client as application permissions.
   - Tokens are accepted from `FORS_DATA_AUTHORITY` (defaults to `FORS_OIDC_AUTHORITY`, never to the provider saved in
     the setup wizard; without either, only Data API keys).
   Alternatively (or for integrations that cannot do client credentials) a gateway admin creates a **Data API key** in
   the admin UI (*Access → Data API access*). Set `FORS_DATA_PUBLIC_URL` (admin API `DataApi__PublicUrl`) to the
   Data API's public address so the UI can show a ready-made example request.
3. **Settings** (`DataApi__*` in the service environment; the Compose files expose `FORS_DATA_AUTHORITY`,
   `FORS_DATA_AUDIENCE`, `FORS_DATA_MINIMUM_GROUP_SIZE`, `FORS_DATA_TIME_ZONE` and `FORS_DATA_PUBLISH_API_REFERENCE`): `MinimumGroupSize` (5; departments with fewer active keys in a period
   are reported without their department), `TimeZone` (Europe/Stockholm; day and month boundaries), `SettleSeconds`
   (60), `MaxPageSize` (10 000), `RequestsPerMinute` per client (600), `Detail__IncludePiiCategories` (false), `AllowKeys` (true; Data API keys),
   `KeyCacheSeconds` (30; how long a revoked key may still work), `PublishApiReference` (false; `/openapi/v1.json` and `/scalar`, without credentials).

Every read is logged as a `data.read` security event (client, path, status, cursor), so the SIEM sees who pulled what.

## Security events and SIEM

The gateway and admin API write security events (refused keys, PII actions, policy refusals, admin changes) as
log records in the category `Fors.Security`; event names and fields are listed in
[data-access.md](data-access.md#phase-1-security-events). To ship them:

1. Run an OpenTelemetry Collector (contrib distribution) that the services can reach. Start from
   `deploy/otel/collector-siem.example.yaml`: it keeps only the security category and sends it to syslog
   (RFC 5424 over TLS), with Splunk HEC, Elastic and Azure Monitor (Sentinel) as commented alternatives.
2. Set `FORS_OTEL_ENDPOINT` (for example `https://otel-collector.internal:4317`) in `deploy/.env` or the Portainer
   stack. Both services then export logs, traces and metrics over OTLP; when it is empty nothing is exported. The
   gateway keeps a tenth of its traces (see *Alerting*, which also lists the metrics to alert on).
   Traces cover requests and provider calls, not single Redis commands: Redis command tracing holds every traced
   request in memory for 10 s, about 400 MB at 16 000 requests/s. Turn it on for a short investigation only, with
   `Aspire__StackExchange__Redis__DisableTracing=false`.
   `SSL_CERT_FILE` points the services at the internal CA bundle, so the collector's certificate must chain to a CA in
   `ca.pem`.
3. Check that events arrive: a request with a made-up key produces a `gateway.auth.failed` event within
   `Gateway:Security:AuthFailureFlushSeconds` (10 s).

Push over OTLP is best-effort. The durable record is in the database: `AuthFailures` (refused keys, counted per
reason, endpoint, key and client network), `UsageRecords` (PII actions and refusals) and `AuditLog`.

`FORS_SOURCE_ADDRESS` (`Truncated` by default, `Full` or `None`) sets how much of the client address is kept for
refused keys; record the choice in your DPIA. Behind a reverse proxy the gateway sees only the proxy's address until the
proxy is listed under *Settings > Trusted proxies* (see *Client addresses and trusted proxies*). The gateway ignores
`ASPNETCORE_FORWARDEDHEADERS_ENABLED`, which would believe `X-Forwarded-For` from any caller.

## Alerting

Fors has no metrics endpoint for anything to scrape. The services push logs, traces and metrics over OTLP to the
collector set in `FORS_OTEL_ENDPOINT` (*Security events and SIEM* above), so the collector decides where they go:

- **An OTLP backend** (Elastic, Grafana, Datadog, Azure Monitor and most current agents): add a `metrics` pipeline
  with that backend's exporter.
- **Prometheus:** add the collector's `prometheus` exporter and scrape the collector, not the containers. Names change
  on the way: `fors.gateway.requests` becomes `fors_gateway_requests_total`.

**Without a monitoring system**, let the gateway send its own alerts about budgets and provider accounts to Teams, Slack or a service of
yours: set `FORS_ALERT_WEBHOOK_URL` and `FORS_ALERT_WEBHOOK_FORMAT`, and send a test under *Settings > Alerts*. How, and where to keep an
address that holds a secret: [Alerts in Teams and Slack](alerts.md). The admin API can also email what needs attention, set up under
*Settings > Email notifications*: [Email notifications](email-notifications.md).

Other alert rules live in the monitoring system. `/health/ready` is for the load balancer, and the admin UI's *Health &
operations* page is for people who already have it open; neither pages anyone. Start with these and tune the thresholds to your normal
traffic:

| Signal | Alert when | Likely cause |
|---|---|---|
| `fors.gateway.requests`, `outcome="ProviderError"` as a share of all | It rises for 5 minutes | A provider is failing and fallback is exhausted; see *Monitor > Health & operations* for open circuits |
| `fors.gateway.fallbacks` | It jumps above its usual rate | A provider is failing; fallback is still answering |
| `fors.gateway.failed_attempts` by `provider` and `cause` | Any with `cause="CredentialRejected"` or `"OutOfCredit"` | The provider's credential or account needs someone to act; requests may still be answered by a fallback |
| `fors.gateway.usage_queue.depth` | It keeps growing for 5 minutes, or passes 5 000 (of 10 000) | The database is slow or down; a full queue holds callers back (*Queue grows* below) |
| `fors.gateway.request.duration`, `fors.gateway.time_to_first_token` (ms), p95 | Well above the usual for 10 minutes | A slow provider; compare `fors.gateway.provider.time_to_first_token` and `fors.gateway.overhead` to see whether the gateway or the provider adds the time |
| `fors.gateway.requests`, `outcome="BudgetExceeded"` or `"RateLimited"` | A sudden rise | A budget or limit has been reached; not an outage, but the owners want to know |
| `gateway.auth.failed` (log, `Fors.Security`) | Bursts | Probing with made-up keys or a revoked key still in use. Route to the SIEM, not the pager |

`fors.gateway.requests` counts accepted requests; refused keys are only in `gateway.auth.failed` and the
`AuthFailures` table.

**Traces.** The gateway keeps a share of the traces that start there: `FORS_OTEL_TRACES_SAMPLER`
(`parentbased_traceidratio`) and `FORS_OTEL_TRACES_SAMPLER_ARG` (`0.1`, so a tenth; Kubernetes: `OTEL_TRACES_SAMPLER*`
in `fors-gateway-config`). A request that carries a `traceparent` follows its caller's decision, so a platform such as
Källa sets the rate for its own requests. A request that is not sampled records no spans, which keeps tracing cheap on
the request path; metrics are unaffected because they count every request. Raise the share (`1.0` keeps all) only for
an investigation. The admin API and Data API keep every trace; their traffic is small. Local runs under Aspire set no
sampler and keep every trace.

## Health and troubleshooting

Check container health and `/health/ready` with the appropriate CA. `/health/live` is
process liveness; `/version` reports assembly metadata (on the admin API only when signed in). Authenticated Drift/Hälsa
shows gateway reachability/version and usage writer queue alongside DB/Redis checks.
An unreachable gateway must appear unhealthy/unknown, not as a fabricated version/zero queue.
OTel is opt-in through an approved collector endpoint; the hardening override deliberately
does not deploy/expose a public Aspire dashboard.

### Memory for request bodies

A request's body is held in memory while it is read, checked and sent on. The bodies in progress may together take a quarter of the
memory .NET may use, about 19 % of the container's limit, or `Gateway__MaxBufferedBodyBytes`. One key may take half of that, but always
one body of the largest size (128 MB with the default limits), so with less than twice that one key can take most or all of it.
Buffers are counted at the size they have, which is up to twice the body; copies made while a request is checked and sent on are not
counted, nor are bodies up to 64 KB. A larger one there is no room for gets 503
`service_unavailable` with `Retry-After: 5` and the text "busy with other large requests". If that happens in ordinary use, give the
gateway more memory or add an instance, and limit the requests in progress of the key that sends them. The limit is per instance.

A stream counts as in progress until it ends. The count each instance keeps has no time limit, unlike the shared one in Redis, which
forgets a request after 15 minutes: a key at its limit of concurrent requests is refused while streams longer than that still run.

### When Postgres or Redis is down

What the gateway does by itself, and what you do. A request it cannot serve gets 503 `service_unavailable` with `Retry-After: 5`.

| | Postgres is away | Redis is away |
|---|---|---|
| Keys the gateway has in memory | Work for up to 60 minutes after they were last read from the database (`Gateway__KeyStaleMinutes`, 0-1440), as long as Redis is connected | Refused at once: without the counters no rate limit or budget can be checked |
| Other keys | 503 after at most 5 seconds | Refused at once |
| `GET /v1/models` | Works for keys in memory | Works |
| Revoked or changed keys | A change reaches the gateway over Redis and drops **all** keys from its memory. They are read again when the database is back, and are refused until then | A key in memory is used for at most 5 seconds before the database is asked, so a revocation applies within that time. A connection that dies without being closed is noticed after about 20 seconds (`keepAlive` in the Redis connection string, 5 seconds unless set). When the connection is back, keys and configuration are read again |
| Configuration (models, routes, budgets) | Stays as it was | Stays as it was, and is read again from the database when it is older than 30 seconds |
| Budgets | Checked as usual. A budget that is used for the first time, or for the first time in its period, needs the database: 503 until it is back, and up to half a minute longer | Not checked, so nothing is let through. The counters are rebuilt from the usage records if Redis lost them |
| Usage records | Wait in the usage journal in Redis and are written afterwards | Are written to the database |
| `/health/ready` | 200 `Degraded` once the gateway has loaded its configuration, so a load balancer keeps it in service. 503 for a gateway that has just started | 503 |
| You | Restore the database. Do not restart the gateways: they would lose the keys in memory, and a new one is not ready without the database. Watch *journaled batches* go back to 0 | Restore Redis. The gateways reconnect by themselves |

Until the gateway has noticed that Postgres is away, a request with a key that has not been used for a minute can wait up to 5 seconds before it is served.

If both are away, every model request is refused. When the Redis connection breaks for less than a second, requests that were waiting for an answer from it get the same 503, and the others wait until it is back.

| Symptom | Action |
|---|---|
| Migration failed | Keep APIs stopped; check schema/role/TLS/secret permissions, inspect sanitized error type, correct and rerun migrator |
| Redis denied command | Confirm restricted ACL matches shipped store operations; never grant `+@all`, CONFIG, KEYS or FLUSHALL |
| TLS/health probe failed | SAN/CA/expiry/file ownership; include localhost SAN for in-container HTTPS probes |
| OIDC redirect/401/403 | Authority metadata, client/callback URLs, Secure cookies, role and department claims; do not dump tokens |
| 402 budget_exceeded | Inspect every department/team/key budget and rotation lineage; rotation does not reset spend |
| 429 | RPM/TPM or admin quota; respect Retry-After, do not remove limits to fix a test |
| Queue grows / DB outage | Restore DB connectivity ([what still works meanwhile](#when-postgres-or-redis-is-down)); bounded queue back-pressures callers |
| 503 `service_unavailable` | "Busy with other large requests": see [memory for request bodies](#memory-for-request-bodies). Otherwise Postgres or Redis cannot be reached from that gateway: see [the table above](#when-postgres-or-redis-is-down). The gateway logs "The database cannot be asked about keys" or "Request … refused: Postgres or Redis cannot be reached" |
| Requests go to an unexpected model | Check the `x-fors-rule` response header and the usage record's `RoutingRuleName`; use the routing rule dry run (`POST /api/routing-rules/test`) with the same headers, key and budget values; look for gateway warnings about ignored rules |
| A setting such as `temperature` has no effect | The model may not have it: the `x-fors-ignored` response header names the parameters that were left out ([what Claude models take](calling-the-gateway.md#claude-models-through-chat-completions)). One from a request policy only goes to [the kinds of request that have it](admin-api.md#organisation) |
| Rules not applying after a reorganisation | A rule whose team/department was removed is *orphaned* and disabled until it is reassigned (`GET /api/routing-rules?orphaned=true`) |
| No providers | Residency/capability/enable/drain/circuit settings; inspect request_id metadata, not content |
| Requests to a model fall back or fail with a provider 404 | The provider may have retired the model. Run *Discover models* on the provider, or look under **Providers & models** for *No longer offered*; disable or replace the model ([model availability](model-availability.md)). If the provider still serves it without listing it, choose *Keep as it is* |
| 500 `internal_error` from the gateway | Unexpected failure in the gateway, or a command that its database or Redis refused (missing rights). With a valid key the request is in the usage records (outcome `ProviderError`, error `internal_error`, charged only if a provider had already answered). Find the logged exception by `request_id` |
| Provider shows Degraded or Down but answers | The status covers only the last hour and only provider errors (5xx, timeouts, broken streams, a refused credential, account or model), also those a fallback saved, so it clears an hour after a burst. Read the reason next to the status ("7 of 40 requests failed…"), then **Health & operations › Provider stability** for when it started; find the failed requests in Usage (outcome `ProviderError`, status 5xx, error code e.g. `stream_interrupted`) |
| Slow answers | Provider p50/p95 on **Provider stability** is the provider's time to first token (streamed answers, without fallbacks or gateway time). If it is low but clients wait long, the answers are long (see *Throughput* on the Usage dashboard) or requests fall back (fallback rate; *Time to first token* on the dashboard includes the failed attempts). If it is high, the provider itself is slow to respond |
| Log "provider … asked to retry … after … ms; it goes last until then" | The deployment answered 429/503 with `Retry-After` and is on cooldown (other deployments take its traffic); raise its quota or add a deployment at the same priority. `CircuitBreaker__MaxRetryAfter` caps the cooldown (default `00:05:00`, `00:00:00` turns it off) |
| 429 "already has N requests in progress" | The key's *Requests at once* limit (`maxConcurrentRequests`); raise it, or have the client queue. A slot that is never released (a crashed instance) expires after 15 minutes |
| 400 `context_length_exceeded` | The prompt is larger than the context window of every model it could go to (the model's *Context window*); route long prompts to a larger model, or correct a wrong context window |
| Requests take a little longer when a provider blips | The last candidate is retried once after a connection error or 502/503/504 (log "retrying provider … in … ms"); `Gateway__Retry__MaxRetries=0` turns it off |
| Log "Failed to write … usage records" and then "Wrote … journaled usage records" | Postgres refused writes for a while; the batches waited in the usage journal (Redis) and were written when it was back. `GET /api/ops/health` shows them as `usageWriter.journaledBatches` meanwhile. Nothing to do unless it stays above 0 |
| Log "Usage journal is full" | A long database outage filled the journal (`Gateway__UsageJournal__MaxRecords`, default 1 000 000). The writer now holds batches in memory; requests start to wait and, after 10 s, records are dropped. Restore Postgres; raise the cap only if Redis has the memory (about 1 KB per record) |
| Admin sign-in answers 500, log "Request failed (RedisServerException)" right after "Admin … signed in" | The Redis ACL lacks `setex psetex` (admin sessions are written with a time to live): redeploy with the updated `deploy/redis/users.acl.example` |
| Log "Usage journal unavailable (… NOPERM …)" | The Redis ACL lacks `zrangebyscore` (needed to take over a stopped instance's batches): redeploy with the updated `deploy/redis/users.acl.example` |
| 402 "token quota … is used up" | A token quota (Budgets, unit Tokens) is exhausted for the period; raise it, or let the request use models of another residency |
| 400/502 `content_blocked` | The key's content guard (policy Block) flagged the request or answer; the request in *Usage* shows what (*Content guard*). Set the key to Record to observe instead |
| Log "Content guard model … is not an enabled on-prem model" | `Gateway__ContentGuard__Model` names a model that is missing, disabled or not on an on-prem provider; the guard uses its rules only (see docs/content-guard.md) |
| Log "Content guard model unavailable …" / usage flag `guard_unavailable` | The guard model failed or took longer than `TimeoutMs`; check the on-prem server. With `FailOpen=false`, Block keys get 503 meanwhile |
| Log "provider … is paused (CredentialRejected)" or *Needs attention* shows *Credential rejected* | The provider answered 401 to the stored credential (Amazon 403 and the Gemini API 400, in their own words), or Google did not accept the service account's key: `google_token:invalid_grant`. Requests use the other targets; the provider is tried again every 5 minutes. Save a new credential on the provider: the next request uses it. A short-term Amazon Bedrock API key is valid for at most 12 hours |
| Amazon Bedrock: `http_403` as the last error, but the credential is not rejected | The IAM user lacks a permission, or the account has no access to the model: `bedrock:InvokeModel` ([the list](providers-and-models.md#amazon-bedrock)), model access in the Bedrock console, or for Claude Opus 5.6 the data retention it requires |
| Amazon Bedrock refuses a model with "on-demand throughput isn't supported" | The model is only called through an inference profile: use the name that *Discover models* lists, such as `eu.anthropic.claude-…` |
| Vertex AI: `http_404` for a model that exists | The model is not in the provider's location, or not enabled in the project's Model Garden ([locations](providers-and-models.md#google-vertex-ai-or-the-gemini-api)) |
| `connection_error:google_token:…` or `http_5xx:google_token` as the last error | The gateway cannot reach `oauth2.googleapis.com`, or it answers with an error. Check the [outgoing addresses](network-and-ports.md#outbound-egress) |
| `count_tokens:…` as the last error | Only token counting fails: `bedrock-mantle.<region>.api.aws` cannot be reached, the permission `bedrock-mantle:CountTokens` is missing, or AWS does not count for that model |
| Log "provider … is paused (OutOfCredit)", *Needs attention* shows *Out of credit*, or `out_of_credit` as the last error | The account has no credit or has reached its spending limit. Add credit or raise the limit at the provider, then choose *Close circuit* under **Health & operations** (or wait up to 5 minutes). `CircuitBreaker__AccountPauseDuration` sets the time (`00:00:00` turns the pause off) |
| Provider keeps failing but its circuit stays closed | Upstream 403/404, `https_required`, `provider_address_not_allowed` ([which addresses a provider may have](network-and-ports.md#which-addresses-a-provider-may-have)), `credential_unavailable`, `credential_invalid` (a stored key that is not in the form its authentication needs: enter it again) and `aws_region_unknown` (an address without an AWS region) are configuration errors: requests fall back but the circuit breaker ignores them. Fix the credential, URL or model name |
| A service exits at startup with an options validation error | A required or out-of-range setting, e.g. an `Oidc:Authority` that is set but not an absolute https URL, `Admin:RequestsPerMinute` outside 1–10000, `Gateway:BaseUrl`/`OperationsUrl` not an absolute http(s) URL (admin API), or invalid `Seed:*` settings (migration service). A missing `Oidc:Authority` no longer stops the admin API: see the next row |
| Sign-in not set up yet: `/bff/user` shows `signIn.configured: false`, `/bff/login` answers `409 sign_in_not_configured`, log "Sign-in refused: sign-in is not configured (no_authority)" | No authority in the deployment and none saved in the setup wizard. Use the setup code from the admin API's output (*First start without an authority*), or set `FORS_OIDC_AUTHORITY`. `invalid_authority`: the saved authority is not an absolute https URL; `unreadable_client_secret`: see the restore notes in *Backup and restore* |
| No setup code on the admin API's output | Declared deployments never print one (log "The deployment declares the sign-in (Oidc:Authority): setup mode counts as completed" at the first start). Otherwise: setup was completed (re-open with a new `FORS_SETUP_REOPEN`); the hour passed and the admin API has not started since (restart it; a never-completed setup opens a new hour); log "Setup mode would open, but the setup secret (Setup__Secret, at least 32 characters) is missing…": the deployment lacks `secrets/adminapi/Setup__Secret` (re-run `init-deployment.sh`, redeploy the Portainer stack, or `create-secrets.sh`); log "The SignInSettings row is missing…": run the migration service |
| `429 setup_attempts_exhausted` on the setup code | More than 20 wrong codes in a minute on that instance; wait for `Retry-After`. The right code is never refused, so check for a typo or an older code (each opening has its own). Repeated `admin.setup.code_refused` events you did not cause mean someone is guessing: finish setup or declare the authority |
| The wizard's test sign-in fails with a `reason` | Each reason names the step ([admin-api.md](admin-api.md#setup-mode-bffsetup)): `authority_unreachable` or `token_endpoint_unreachable` (the admin API's egress or DNS), `tls` (the provider's certificate is not trusted: add its CA to `ca.pem`, `init-deployment.sh --ca-file`), `issuer_mismatch` (enter the authority exactly as the `issuer` in the provider's `/.well-known/openid-configuration`), `provider_error` or `token_refused` (client id, secret or redirect URI at the provider), `browser_mismatch` (finish the test in the browser that started it), `deployment_secret_without_authority` (remove the deployment's `Oidc__ClientSecret` or set the authority), `not_gateway_admin` on saving (the person has no `gateway-admin` role or group) |
| Alert webhook not received | Look for the warnings "Alert webhook failed", "Alert webhook answered …" or "Alert webhook queue full" in the gateway's log. Each alert is posted once (5 s timeout, no retries). Budget alerts are still stored (`GET /api/alerts`). An alert about a provider account is tried again by a later failed request, after 15 minutes at the earliest, and is otherwise sent once in 24 hours |
| Live audio: 400 "requires a WebSocket connection" | The proxy drops the `Upgrade` header; see *Reverse proxy and PKI* |
| A successful request is missing from the gateway log | Only refused, failed and cancelled requests are logged at Information ("Request … key … status … in … ms"); successful ones are in the usage records (find them by `request_id`). To log every request, turn on **Settings > Request logging** (24 hours or no time limit; applies within seconds). Without the admin UI, set `Logging__LogLevel__Fors.Gateway.Requests.GatewayRequestHandler=Debug` on the gateway and restart it. Either costs 6–14 % of peak throughput while on |
| Live audio: warning "session registry unavailable" | The Redis ACL lacks `zadd zrem zcard zremrangebyscore` (upgrade guide); sessions work but the per-key limit is off |
| Live audio: sessions end with `gateway_shutting_down` | Expected on deploy/restart: open sessions are closed with an error event and clients reconnect. Metrics: `fors.gateway.realtime.sessions` (open now), `fors.gateway.realtime.session.duration`, `fors.gateway.audio` (seconds) |

## Data retention

Old data is removed every night at 03:00 Europe/Stockholm by the admin API (several instances may run; they take turns).
How long data is kept is set by a gateway admin under *Settings > Data retention*:

| Data | Setting (default) | Removed | Kept |
|---|---|---|---|
| Usage records, refused-key records, failed attempts at providers, budget alerts of periods that started over 13 months ago | Usage data, 365 days (90–3 650) | Whole Europe/Stockholm months older than the setting | Monthly totals per key, team, department, model, provider and endpoint (`UsageMonthlyTotals`) |
| Admin audit log | Audit log, 365 days (90–3 650), or for ever | Entries older than the setting | Nothing |

- **Set both from your records-retention decision (gallringsbeslut) before going live.** Removal cannot be undone
  except by restoring a backup; backups keep removed rows until they expire, so align backup expiry too.
- **What still works for removed months:** budgets (a yearly budget reads the totals of its earlier months), the usage
  summary and CSV export (whole months; by day one row per month), Data API monthly aggregates. **What does not:** the
  request list, PII incidents, request lookup by id, the Data API daily aggregate and feeds.
- **The database does the removal.** The admin API calls `fors_retention_step(batch)` until it returns 0. The function runs
  with the schema owner's rights and treats anything below 90 days as 90; `fors_admin` may execute it but has no `DELETE`
  on these tables, so the audit log stays append-only for recent entries even if the admin API's credentials leak.
- **Check it ran:** *Settings > Data retention* shows the last run, rows removed, an error if it failed, the oldest kept
  usage and the next run; *Run now* starts one (audited as `run Settings`). The admin API logs
  `Data retention run removed N rows` or `Data retention run failed ...`. A failed run continues the next night. If the
  database was down, *Settings* still shows the run before, and only the log tells (`RetentionService failed`).
- **Configuration** (admin API, `Retention__*`): `Enabled` (true; false stops the nightly run, *Run now* still works),
  `RunAt` (`03:00`, local time), `BatchSize` (5 000 rows per transaction, 100–50 000).
- **Large first run:** an existing database with years of usage removes it at the first run, in batches of `BatchSize`;
  run it outside office hours or start it with *Run now* at a quiet time. Postgres reuses the freed space; run
  `VACUUM (FULL) "UsageRecords"` in a maintenance window only if the disk must shrink.

## Backup and restore

Back up Postgres with `deploy\Backup-Database.ps1` using the exact running Compose
project and a protected destination. It executes `pg_dump` inside the DB container,
copies the binary archive (avoiding PowerShell 5.1 binary-pipeline corruption) and
cleans its exact temporary archive in the protected database data directory. Docker's
archive API cannot reliably copy tmpfs files; no shell binary pipeline is used.
No password appears on command arguments or output.
Backups contain metadata, HMACs, encrypted provider credentials and encrypted DP keys:
encrypt them, restrict access and apply the approved retention decision.

Use `deploy\Restore-Database.ps1` only with an explicit `-ConfirmRestore` after stopping
the APIs/migrator and selecting the correct project/backup. Restore replaces gatewaydb
objects, or fills a new, empty database (start only `postgres` first). Re-run migrations and role grants before starting APIs. Role/bootstrap
passwords are separately managed, not stored in the database archive.

With the optional Keycloak ([keycloak.md](keycloak.md)), back up its database too, as its own archive:
`-Database keycloak` on both scripts (restore it with Keycloak stopped; it never touches gatewaydb).

**A Portainer stack shared with Källa.** Back it up and restore it with Källa's scripts, not with these:
`deploy/backup-stack.sh` and `deploy/restore-stack.sh` in thekim1/kalla (its `docs/backup-and-restore.md`, *The
Portainer stack*). They dump gatewaydb as `Backup-Database.ps1` does, together with Källa's database and uploads; Källa's
`escrow-keys.sh` keeps the gateway's `.pepper` and `data-protection.pfx` with Källa's keys; and the restore has the
gateway write Källa's integration secrets again from the restored database. Do not restore gatewaydb alone in such a
stack: Källa's keys then no longer match the gateway's, and its calls are refused with 401.

**Setup mode and a restore.** Empty `FORS_SETUP_REOPEN` (Kubernetes: `Setup__Reopen`) before restoring: a backup older
than its last re-open, restored while the variable holds that value, opens setup once more. On a deployment whose
sign-in was set in the wizard, a backup from before setup was completed opens setup again at the next start (finish it
again). A client secret saved in the wizard needs the same Data Protection certificate as the database; with another
one it is unreadable, sign-in reports not configured (`unreadable_client_secret`), and setup must be re-opened to type
it again. The setup secret (`Setup__Secret`) needs no backup.

Back up the Data Protection private certificate/password and HMAC pepper separately
through the secret manager. Test restoration in an isolated environment: schema,
key authentication, decrypted provider credential, new BFF session and billing query.
A dump without the encryption certificate/pepper is not a complete recoverable system.
Define and measure RPO/RTO; the project does not promise an availability level.

## Incidents and safe shutdown

For suspected key compromise revoke it, verify invalidation, examine request_id metadata
and rotate related credentials if needed. For unsafe provider routing drain/disable it
and restrict keys to approved on-prem targets. Preserve access/audit evidence under the
records policy; do not capture conversations to investigate. Coordinate municipal
cybersecurity reporting and GDPR breach assessment with the incident owner/DPO.

A routing rule that misroutes traffic: disable it (Models & routing > Routing rules > Disable, or `PUT /api/routing-rules/{id}` with `isEnabled: false`).
The change is audited and published to all gateway instances at once (the 30 s catalogue cache is only the fallback), and requests then go to the model they asked for.
Find the affected requests by `RoutingRuleName` in the usage records or the `x-fors-rule` response header; do not capture conversations. Rules that are disabled or have no owner are never applied.

Stop accepting traffic, allow usage to drain and stop the **exact** deployment without
`--volumes` for normal shutdown. Never use production `down --volumes`, `aspire destroy`
or `aspire stop --force` as a routine restart. The test script's volume deletion applies
only to its uniquely named disposable test project.
