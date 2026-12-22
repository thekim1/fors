# Try Fors on your own computer

*From 0.16.0*

The whole of Fors with one file and Docker: the gateway, the admin console, a login with test users, demo data and a fake
LLM that answers without costing anything. You need no domain, no login provider and no API key from an LLM vendor.

**For trying it out only.** The passwords and the key on this page are public, so everything listens on your own computer
alone (`127.0.0.1`). Put no real data in it. For an installation others can use, see
[Quick start with Docker](quick-start-docker.md).

## What you need

- Docker 28+ with Docker Compose v2.24+, or Docker Desktop.
- About 2 GB of free memory, and the ports 7080, 7081 and 7443.

The images are built for x64. On an ARM computer, such as a Mac with Apple silicon, Docker Desktop has to emulate them. That
has not been tested.

## Step by step

1. **Download the file and start it.** The first start pulls the images:

   ```bash
   curl -fsSLO https://github.com/thekim1/fors/releases/latest/download/compose.trial.yaml
   docker compose -f compose.trial.yaml up -d --wait
   ```

2. **Send a request.** The demo key is in the file, and the fake LLM answers by repeating what you wrote:

   ```bash
   curl http://localhost:7080/v1/chat/completions \
     -H "Authorization: Bearer fors-sk-ForsTrialKeyOnlyForYourOwnComputer000000001" \
     -H "Content-Type: application/json" \
     -d '{"model":"fors/chat-standard","messages":[{"role":"user","content":"Hello"}]}'
   ```

3. **Open the admin console** at `https://localhost:7443`. The browser warns once, because the certificate was made on your
   computer. Sign in as `gateway-admin` with the password `fors-trial`.

4. **Find your request** under **Usage** › *Requests and costs*, with its model, provider, tokens and cost.

## Things to try

| Try | How |
|---|---|
| A key of your own | **Keys** › **New key**. Give it a small budget and see `budget_exceeded` |
| Personal data stays on-prem | Send a Swedish personal identity number, such as `19121212-1212`, with the demo key and look at the `x-fors-provider` header (`curl -i`) |
| A route with a fallback | **Routes** shows which models stand behind `fors/chat-standard` |
| What others see | Sign in as `department-admin`, `team-admin` or `viewer`, with the same password |
| Your own application | [Call the gateway](calling-the-gateway.md), with the base URL `http://localhost:7080/v1` |

To use a real model, add a provider under **Providers & models**. Its answers are real and so are its costs. A provider key
you enter is stored in a trial database without the protection of a production installation, so use one you can revoke.

## If it does not work

| What you see | Do this |
|---|---|
| `port is already allocated` | Choose others before the first start: `FORS_TRIAL_GATEWAY_PORT`, `FORS_TRIAL_ADMIN_PORT`, `FORS_TRIAL_LOGIN_PORT` |
| Sign-in fails after you changed a port | The ports are part of the sign-in. Run `docker compose -f compose.trial.yaml down -v` and start again |
| Something does not start | `docker compose -f compose.trial.yaml ps -a`, then `docker compose -f compose.trial.yaml logs <service>` |

## Stop or remove it

```bash
docker compose -f compose.trial.yaml stop      # keeps the data
docker compose -f compose.trial.yaml down -v   # removes everything
```

A trial cannot be turned into an installation: start over with [Quick start with Docker](quick-start-docker.md) or
[Production setup](production-setup.md).
