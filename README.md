# Fors

An LLM gateway for Swedish municipalities and other organisations. Until 0.11 it was called
`ume-llm-gateway`; upgrading from it: [upgrade guide](docs/upgrade-guide.md#0120-the-rename-to-fors), straight to 0.15.1.

**Website and documentation: <https://thekim1.github.io/fors/>**

One gateway between an organisation's applications and every language model: virtual keys that teams can manage themselves, department/team/key budgets (in USD, or token quotas for on-prem capacity),
routing rules that keep personal data on-prem, residency restrictions, provider fallback and retries, request policies
(output caps, system prompts) per team and key, prompt caching and a per-key policy for attached files. Applications keep the OpenAI or Anthropic SDK they already use: the gateway translates where a model needs another API
(Claude and most models on Amazon Bedrock through Chat Completions, tool calls on gpt-5.6/GPT-6 through the Responses API). It connects to OpenAI, Azure, Anthropic, Ollama, GDM AI and any
OpenAI-compatible server, and from 0.17.0 to Amazon Bedrock, Google Vertex AI and the Gemini API ([Providers and models](docs/providers-and-models.md)). The gateway stores usage metadata, **never prompt
or response content**. Chat, Responses, Messages, embeddings, speech to text, images and live audio all go through the
same pipeline.

.NET 10 data plane and OIDC/BFF control plane, Vue 3/Pinia admin UI, PostgreSQL, authenticated Redis and Aspire 13.6.
It is **not a production approval, legal compliance attestation or WCAG certification**.

## Quick start

Windows with .NET SDK 10.0.403, Aspire 13.6, Docker 28+ and Node 24.15+ (PowerShell):

```powershell
Set-Location src\admin-ui
npm ci
Set-Location ..\..
.\scripts\Start-Dev.ps1          # with demo data (default)
.\scripts\Start-Dev.ps1 -Empty   # empty database, only the Keycloak login users
```

Open `https://localhost:5173` and sign in as `gateway-admin`. Details, Visual Studio, the fake LLM and the tests:
[Local development](docs/local-development.md).

Production, on a Linux Docker host; the admin UI signs in through your OIDC provider, set in the deployment or, at the
first start, in the admin UI's setup wizard ([Production setup](docs/production-setup.md)). To try it with the prebuilt
images and a one-line `.env`, see [Quick start with Docker](docs/quick-start-docker.md).
Up to about 50 messages/s, one host with 2 vCPU, 4 GB RAM and 20 GB disk plus usage data runs everything
([Sizing](docs/production-setup.md#sizing)):

```bash
version=$(curl -fsSLI -o /dev/null -w '%{url_effective}' https://github.com/thekim1/fors/releases/latest | sed 's#.*/v##')
curl -fsSLO "https://github.com/thekim1/fors/releases/download/v$version/fors-$version.tar.gz"
tar -xzf "fors-$version.tar.gz" && cd "fors-$version"
./deploy/init-deployment.sh        # asks for the public hostnames and, optionally, the OIDC authority
docker compose -f deploy/compose.prod.yaml --env-file deploy/.env up -d --wait
```

Then [your first model, key and request](docs/first-request.md), and [call the gateway](docs/calling-the-gateway.md) from an
application ([error codes](docs/errors.md)).

In the admin UI, search (Ctrl K) finds any page or setting by name or topic, and on a phone **Menu** in the bottom bar opens
every page ([Admin UI](docs/admin-ui.md#finding-your-way)). Forms save through one save bar and ask before unsaved changes
are lost, rare actions sit on a ⋯ menu, and filters are found by typing in one box and kept in the address, so a filtered view
can be linked ([layout rules](docs/admin-ui.md#layout-rules), shared with Källa's admin UI). *Usage > Requests and costs* with *Outcome: All errors* lists the
failed requests, and every error count links there ([Finding failed requests](docs/admin-ui.md#finding-failed-requests)). *Settings > Version* shows the running version and says when a newer release is out (the admin API checks
GitHub; set `Admin__CheckForReleases=false` without internet access). Model prices for Anthropic, Ollama Cloud, OpenAI,
OpenRouter, Amazon Bedrock and Google follow the [models.dev](https://models.dev) list, updated daily, which also fills in empty descriptions,
capabilities and context windows; turn it off per model or provider to set your own prices
([List prices](docs/providers-and-models.md#list-prices); `Admin__PriceListUrl=` turns it off).
*Settings > Branding* sets the logo and organisation name shown in the menu and on the sign-in page (by default no name
and the built-in icon; [Branding](docs/admin-ui.md#branding)).
Upgrades: [Upgrade guide](docs/upgrade-guide.md).

## Build and test

Stop the running AppHost before backend or AppHost builds:

```powershell
aspire stop --apphost src\Fors.AppHost\Fors.AppHost.csproj --non-interactive
dotnet build Fors.slnx -v q -nologo
dotnet test --solution Fors.slnx
Set-Location src\admin-ui
npm run lint
npm run typecheck
npm test
```

The npm projects (`src/admin-ui`, `site`, `tests/e2e`) do not run package install scripts and skip package versions
younger than 7 days ([npm packages](docs/security-and-compliance.md#npm-packages)).

After changing a request or response record of the admin API, `.\scripts\Update-ApiTypes.ps1` writes the admin UI's types again
([Admin UI API types](docs/local-development.md#admin-ui-api-types)).

Before pushing, `.\scripts\Test-BeforePush.ps1` runs the same checks as CI, so a pull request passes on its first run:
Actions minutes are limited, see [CI and Actions minutes](docs/local-development.md#ci-and-actions-minutes).

Browser tests, benchmarks and the pre-commit hook: [Local development](docs/local-development.md#build-and-test) and
[Performance](docs/performance.md#measuring).

## Documentation

Every page below is also on the [website](https://thekim1.github.io/fors/docs/), built from these files by
`site/` (see [Website](docs/local-development.md#website)).

| Get started | Guides | Operate and reference |
|---|---|---|
| [Introduction](docs/introduction.md) | [Routing rules](docs/routing-rules.md) | [Runbook](docs/runbook.md) |
| [Try it on your computer](docs/try-it.md) (from 0.16.0), [Quick start with Docker](docs/quick-start-docker.md) | [Personal data (PII)](docs/personal-data.md), [Content guard](docs/content-guard.md) | [Upgrade guide](docs/upgrade-guide.md) |
| [Production setup](docs/production-setup.md) | [Attached files](docs/attached-files.md) | [Data retention and logging](docs/data-retention.md) |
| [Kubernetes](docs/kubernetes.md) | [Model availability](docs/model-availability.md) | [Updates without downtime](docs/zero-downtime-updates.md) |
| [Your first model, key and request](docs/first-request.md) | [Call the gateway](docs/calling-the-gateway.md) | [Network and ports](docs/network-and-ports.md) |
| [Keycloak (optional)](docs/keycloak.md) | [Speech to text](docs/speech-to-text.md) | [Security events](docs/security-events.md) |
| [Local development](docs/local-development.md) | [Image generation](docs/image-generation.md) | [Data API](docs/data-access.md) |
| | [Live audio](docs/live-audio.md) | [Admin API](docs/admin-api.md) |
| | [Providers and models](docs/providers-and-models.md) | [Architecture](docs/architecture.md) |
| | [Admin UI](docs/admin-ui.md) | [ADRs](docs/adr.md) |
| | [Client addresses](docs/client-addresses.md) | [Security and compliance](docs/security-and-compliance.md) |
| | [Integrations (RAG and other platforms)](docs/integrations.md) | [Alerts in Teams and Slack](docs/alerts.md) (from 0.16.0), [Email notifications](docs/email-notifications.md) (next release) |
| | [Error codes](docs/errors.md) | [Accessibility statement](docs/accessibility-statement.md) |

Benchmarks: [Performance](docs/performance.md) (with the streaming findings) and the
[platform comparison](docs/reports/platform-comparison.pdf).

Found a vulnerability? Report it privately, see [Security](SECURITY.md).

Changes per release: [Changelog](CHANGELOG.md). Making a release: [Build and release](docs/releasing.md). For maintainers (not on the website): [Handover](HANDOVER.md),
the [Demo script](docs/demo-script.md), the [presentation for organisations](presentation/gateway/README.md) with the logo, the
[integrations design history](docs/integrations-design.md), the [comparison with agentgateway](docs/agentgateway-comparison.md) and the
[plan for Claude Code and Claude Desktop](docs/claude-apps-gateway.md).

## Licence

Copyright © 2026 Kim Vallén and Nichlas Löfdahl. Licensed under the Apache License, Version 2.0 (Apache-2.0), see
[`LICENSE`](LICENSE) and [`NOTICE`](NOTICE). Fors is built by two private developers for Swedish municipalities.
Releases up to and including 0.11.0 were published under the European
Union Public Licence v. 1.2 (EUPL-1.2) and stay available under it. Third-party components keep their own licences.
