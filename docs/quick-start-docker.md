# Quick start with Docker

Fors on one Docker host, from the prebuilt images on GitHub and one setting. This is the
`compose.portainer.yaml` attached to every [GitHub release](https://github.com/thekim1/fors/releases): its images
are pinned by digest, and a one-shot `bootstrap` container creates the certificates, passwords and key pepper in Docker
volumes at the first start. For certificates from your own PKI, or an install script that writes everything to disk,
see [Production setup](production-setup.md) instead.

## What you need

- A Linux host with Docker 28+ and Docker Compose v2.24+.
- Two DNS names pointing at the host: `llm.<your domain>` (the gateway API) and `llm-admin.<your domain>` (the admin
  console). For a test on your own machine, add both to `/etc/hosts` with `127.0.0.1`.
- Ports 8443 (gateway) and 9443 (admin console) open to your users. With the Data API, also 10443.
- **An OIDC provider** for signing in to the admin console (Keycloak, Entra ID or AD FS), where you can register a client.
  There are no local accounts, so without one you get no further than step 5. If you only want to look around, see
  [Try it on your computer](try-it.md) (*From 0.16.0*). If you have none, use
  [Production setup](production-setup.md) with the optional [Keycloak project](keycloak.md) instead.

## Step by step

1. **Make a folder and download the Compose file** of the latest release:

   ```bash
   mkdir fors && cd fors
   curl -fsSLO https://github.com/thekim1/fors/releases/latest/download/compose.portainer.yaml
   ```

2. **Create `.env`** next to it. Only `FORS_DOMAIN` is required
   ([`deploy/quick-start.env.example`](../deploy/quick-start.env.example)):

   ```bash
   # Required: the gateway API is then llm.<domain>:8443 and the admin console llm-admin.<domain>:9443.
   FORS_DOMAIN=example.se

   # Optional: the read-only Data API (docs/data-access.md) on port 10443.
   # Without FORS_DATA_AUTHORITY it accepts only Data API keys, created in the admin console.
   #COMPOSE_PROFILES=data
   #FORS_DATA_PUBLIC_URL=https://llm.example.se:10443
   #FORS_DATA_AUTHORITY=https://login.example.se/realms/fors
   ```

3. **Start it:**

   ```bash
   docker compose -f compose.portainer.yaml up -d --wait
   ```

   The first start pulls the images, creates the certificates and secrets, and migrates the database. When the command
   returns, `gateway` and `adminapi` are healthy; `bootstrap`, `roles` and `migrations` have exited, as they should.

4. **Read the setup code** from the admin API's log. It is valid for one hour:

   ```bash
   docker compose -f compose.portainer.yaml logs adminapi | grep 'Setup code'
   ```

5. **Open the setup wizard** at `https://llm-admin.<your domain>:9443/setup` and enter the code. The browser warns
   about the certificate, because it is signed by the stack's own internal CA (see *Trust the certificate* below). The
   wizard shows the redirect URIs to register with your OIDC provider, takes the provider, client ID and secret, and
   saves them after a test sign-in by someone who comes out as `gateway-admin`
   ([Identity provider and roles](identity-and-roles.md)).

6. **Sign in** at `https://llm-admin.<your domain>:9443/`. The installation is empty:
   [Your first model, key and request](first-request.md) goes from here to an answer, step by step.

## Trust the certificate

Clients reach the gateway over HTTPS with a certificate from the stack's internal CA. Copy the CA out of its volume and
add it to the clients' trust store, or put a reverse proxy with a public certificate in front
([Reverse proxy and PKI](runbook.md#reverse-proxy-and-pki)):

```bash
docker run --rm -v fors-gateway_fors-certs:/c alpine cat /c/ca.pem > fors-ca.pem
```

## Back up two files

The database is useless without the key pepper and the Data Protection certificate. Copy them somewhere safe, apart from
the database dumps:

```bash
docker run --rm -v fors-gateway_fors-secrets:/s alpine cat /s/.pepper > fors-pepper
docker run --rm -v fors-gateway_fors-certs:/c alpine cat /c/data-protection.pfx > fors-data-protection.pfx
```

Never run `docker compose down -v` on a stack you want to keep: `-v` deletes these volumes and the database.

## Update

Download the newer release's `compose.portainer.yaml` over the old one, read the [upgrade guide](upgrade-guide.md) for
anything in between, and run step 3 again.

More: every variable is listed at the top of the Compose file; the runbook covers
[hosts without shell access](runbook.md#portainer-and-other-hosts-without-shell-access) (the same file in Portainer),
and [Network and ports](network-and-ports.md) the firewall rules.
