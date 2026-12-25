// Everything the website says that is not a Markdown page. The documentation pages themselves are the Markdown files
// listed in DOCS; the build renders them, so the repository and the website never disagree.

export const GH = 'https://github.com/thekim1/fors'

/**
 * Documentation sidebar, grouped by what the reader came to do: try or install it, call it from an application, set it
 * up, run it, check it, measure it, look something up, or change Fors itself. `source` is relative to the repository root; `slug` is the
 * page's URL under /docs/.
 */
export const DOCS = [
  { group: 'Get started', items: [
    { slug: '', title: 'Introduction', source: 'docs/introduction.md', lead: 'What the gateway does, what it stores and what it does not.' },
    { slug: 'try-it', title: 'Try it on your computer', source: 'docs/try-it.md', lead: 'The whole of Fors with one file and Docker: demo data, test users and a fake LLM.' },
    { slug: 'quick-start-docker', title: 'Quick start with Docker', source: 'docs/quick-start-docker.md', lead: 'Run the prebuilt images from a GitHub release with Docker Compose and one setting.' },
    { slug: 'production-setup', title: 'Production setup', source: 'docs/production-setup.md', lead: 'Deploy a release bundle with Docker Compose on a Linux host, behind your own login.' },
    { slug: 'kubernetes', title: 'Kubernetes', source: 'docs/kubernetes.md', lead: 'Kustomize manifests with rolling updates, optional in-cluster Postgres and Redis, optional NetworkPolicies and the restricted Pod Security Standard.' },
    { slug: 'first-request', title: 'Your first model, key and request', source: 'docs/first-request.md', lead: 'From an empty installation to a first answer: team, provider, model, route, key and one request.' },
    { slug: 'identity-and-roles', title: 'Identity provider and roles', source: 'docs/identity-and-roles.md', lead: 'Sign in with Keycloak, Entra ID or AD FS, and what gateway admins, department admins and viewers may do.' },
    { slug: 'keycloak', title: 'Keycloak (optional)', source: 'docs/keycloak.md', lead: 'Run a production Keycloak beside the gateway when you have no identity provider of your own to use.' },
  ] },
  { group: 'Build with the API', items: [
    { slug: 'calling-the-gateway', title: 'Call the gateway', source: 'docs/calling-the-gateway.md', lead: 'Chat, streaming, tools, embeddings and headers with the OpenAI and Anthropic SDKs.' },
    { slug: 'errors', title: 'Error codes', source: 'docs/errors.md', lead: 'What each error code means, its HTTP status and what to do about it.' },
    { slug: 'attached-files', title: 'Attached files', source: 'docs/attached-files.md', lead: 'Images, PDFs, audio and video inline in the request body, and the per-key policy that limits them.' },
    { slug: 'speech-to-text', title: 'Speech to text', source: 'docs/speech-to-text.md', lead: 'Transcription and translation with Whisper-style models.' },
    { slug: 'image-generation', title: 'Image generation', source: 'docs/image-generation.md', lead: 'Generate and edit pictures with gpt-image-1, DALL·E, FLUX and other OpenAI-compatible models.' },
    { slug: 'live-audio', title: 'Live audio', source: 'docs/live-audio.md', lead: 'Realtime sessions, live transcription and interpreting over WebSockets.' },
  ] },
  { group: 'Set up the gateway', items: [
    { slug: 'admin-ui', title: 'Admin UI', source: 'docs/admin-ui.md', lead: 'Find your way around the menu and search, then provider status, the usage dashboard and routing rules.' },
    { slug: 'providers-and-models', title: 'Providers and models', source: 'docs/providers-and-models.md', lead: 'What each provider serves, how to set up Amazon Bedrock and Google, where models process data, and their prices.' },
    { slug: 'model-availability', title: 'Model availability', source: 'docs/model-availability.md', lead: 'What happens when a provider retires a model or no longer offers it.' },
    { slug: 'routing-rules', title: 'Routing rules', source: 'docs/routing-rules.md', lead: 'Send requests to the right model based on headers, team, budget use or personal data, with weights and fallbacks.' },
    { slug: 'personal-data', title: 'Personal data (PII)', source: 'docs/personal-data.md', lead: 'Detect personnummer, email addresses, phone numbers and IBANs, then record, redact, block or keep the request on-prem.' },
    { slug: 'content-guard', title: 'Content guard', source: 'docs/content-guard.md', lead: 'Check requests and answers for prompt injection and harmful content with rules and an on-prem guard model.' },
    { slug: 'client-addresses', title: 'Client addresses', source: 'docs/client-addresses.md', lead: 'Limit a key to the addresses it may be used from, also behind a reverse proxy.' },
    { slug: 'integrations', title: 'Integrations', source: 'docs/integrations.md', lead: 'Connect a platform such as a RAG system: a gateway key per chatbot, owned and paid for by its department, and settings read from the gateway.' },
  ] },
  { group: 'Run it', items: [
    { slug: 'runbook', title: 'Runbook', source: 'docs/runbook.md', lead: 'Deployment, identity provider, certificates, backups and incidents.' },
    { slug: 'upgrade-guide', title: 'Upgrade guide', source: 'docs/upgrade-guide.md', lead: 'Migrations, rollback and certificates, per release.' },
    { slug: 'zero-downtime-updates', title: 'Updates without downtime', source: 'docs/zero-downtime-updates.md', lead: 'Two instances behind a load balancer, replaced one at a time: opt-in for Docker Compose, built in on Kubernetes.' },
    { slug: 'alerts', title: 'Alerts in Teams and Slack', source: 'docs/alerts.md', lead: 'Get a message when a budget passes a threshold or a provider account stops working.' },
    { slug: 'email-notifications', title: 'Email notifications', source: 'docs/email-notifications.md', lead: 'Email the right people when a provider, budget, route, model or key needs attention.' },
    { slug: 'network-and-ports', title: 'Network and ports', source: 'docs/network-and-ports.md', lead: 'Every listener, port and egress destination per setup, with a firewall request to copy.' },
    { slug: 'data-retention', title: 'Data retention and logging', source: 'docs/data-retention.md', lead: 'How long request data is kept, and when successful requests are logged.' },
    { slug: 'security-events', title: 'Security events', source: 'docs/security-events.md', lead: 'Send security events to your SIEM with OpenTelemetry, and what the Data API offers.' },
    { slug: 'data-access', title: 'Data API', source: 'docs/data-access.md', lead: 'Read-only access to the gateway\'s data for BI, management and security teams.' },
  ] },
  { group: 'Security and compliance', items: [
    { slug: 'security-and-compliance', title: 'Security and compliance', source: 'docs/security-and-compliance.md', lead: 'Controls, DPIA and processing-record inputs, release gates.' },
    { slug: 'accessibility-statement', title: 'Accessibility statement', source: 'docs/accessibility-statement.md', lead: 'Automated evidence and outstanding manual checks (in Swedish).' },
  ] },
  { group: 'Performance', items: [
    { slug: 'performance', title: 'Performance', source: 'docs/performance.md', lead: 'What a request costs, every benchmark result and how to measure it.' },
  ] },
  { group: 'Reference', items: [
    { slug: 'admin-api', title: 'Admin API', source: 'docs/admin-api.md', lead: 'The contract between the admin UI and the control plane, and the gateway\'s data plane.' },
    { slug: 'architecture', title: 'Architecture', source: 'docs/architecture.md', lead: 'Components, trust boundaries and tradeoffs.' },
    { slug: 'adr', title: 'Design decisions', source: 'docs/adr.md', lead: 'Architecture decision records.' },
    { slug: 'changelog', title: 'Changelog', source: 'CHANGELOG.md', lead: 'Changes per release.' },
  ] },
  { group: 'Develop Fors', items: [
    { slug: 'local-development', title: 'Local development', source: 'docs/local-development.md', lead: 'Run the full stack on Windows with Aspire, demo data and a fake LLM, and run the tests.' },
    { slug: 'releasing', title: 'Build and release', source: 'docs/releasing.md', lead: 'Make a release, or build the images yourself.' },
  ] },
]

/** Folders copied as they are, so Markdown can link to them (images, the platform comparison report). */
export const DOC_ASSETS = ['docs/images', 'docs/reports']

export const SDK = [
  { id: 'python', label: 'Python', code: `import os
from openai import OpenAI

client = OpenAI(
    base_url="https://gateway.example.se/v1",
    api_key=os.environ["FORS_API_KEY"],   # a virtual key
)

reply = client.chat.completions.create(
    model="fors/chat-standard",           # an alias, not a vendor model
    messages=[{"role": "user", "content": "Sammanfatta ärendet"}],
)` },
  { id: 'node', label: 'Node.js', code: `import OpenAI from "openai";

const client = new OpenAI({
  baseURL: "https://gateway.example.se/v1",
  apiKey: process.env.FORS_API_KEY,
});

const reply = await client.chat.completions.create({
  model: "fors/chat-standard",
  messages: [{ role: "user", content: "Sammanfatta ärendet" }],
});` },
  { id: 'dotnet', label: '.NET', code: `using OpenAI;
using System.ClientModel;

var client = new OpenAIClient(
    new ApiKeyCredential(Environment.GetEnvironmentVariable("FORS_API_KEY")!),
    new OpenAIClientOptions { Endpoint = new Uri("https://gateway.example.se/v1") });

var chat = client.GetChatClient("fors/chat-standard");
var reply = await chat.CompleteChatAsync("Sammanfatta ärendet");` },
  { id: 'anthropic', label: 'Anthropic', code: `import os
from anthropic import Anthropic

client = Anthropic(
    base_url="https://gateway.example.se",   # without /v1
    api_key=os.environ["FORS_API_KEY"],
)

message = client.messages.create(
    model="fors/chat-advanced",
    max_tokens=1024,
    messages=[{"role": "user", "content": "Sammanfatta ärendet"}],
)` },
  { id: 'curl', label: 'curl', code: `curl https://gateway.example.se/v1/chat/completions \\
  -H "Authorization: Bearer $FORS_API_KEY" \\
  -H "Content-Type: application/json" \\
  -d '{"model":"fors/chat-standard",
       "messages":[{"role":"user","content":"Hej"}]}'

# x-fors-rule, x-fors-residency, x-fors-fallbacks
# come back as response headers` },
]

export const ENDPOINTS = ['/v1/chat/completions', '/v1/responses', '/v1/messages', '/v1/embeddings', '/v1/audio/transcriptions', '/v1/images/generations', '/v1/audio/speech', '/v1/documents/convert', '/v1/realtime', '/v1/realtime/gdm', '/v1/rerank', '/v1/systemone', '/v1/forecast', '/v1/models']

export const PROOF = [
  { value: '0.6 ms', label: 'Added latency', sub: 'Median overhead per chat request, one client' },
  { value: '20 868', label: 'Messages per second', sub: 'Streaming chat on 4 vCPUs' },
  { value: '0', label: 'Database calls per request', sub: 'Keys and routing are cached in memory' },
  { value: '0', label: 'Prompts stored', sub: 'Usage metadata only, by design' },
]

export const PILLARS = [
  { icon: 'shield_lock', tone: 'ok', title: 'Personal data stays where it should', body: 'Detect Swedish personnummer, samordningsnummer, emails, phone numbers and IBANs, then block, redact or keep the request on-prem.', points: ['Per-key PII policy', 'Residency limits: on-prem, EU, external', 'Prompts and responses never stored'] },
  { icon: 'savings', tone: 'accent', title: 'Budgets, not surprises', body: 'Set limits per department, team and key. Alerts fire at your thresholds and requests stop when a budget runs out.', points: ['Monthly, weekly or quarterly periods', 'Limits in USD, like provider prices', 'Exports for finance and BI'] },
  { icon: 'electric_bolt', tone: 'warn', title: 'Keeps working when a provider doesn\'t', body: 'Ordered fallback within the allowed residencies. A circuit breaker moves a failing provider to the back of the line.', points: ['Retries only what is safe to retry', 'Never falls back mid-stream', 'Health visible in the admin UI'] },
]

export const UI_SHOTS = [
  { file: 'keys-drawer', alt: 'The Keys page with a key\'s details open in a drawer', title: 'Keys', body: 'Create, rotate with a grace period, or revoke. Secrets are shown once.' },
  { file: 'budgets', alt: 'The Budgets and alerts page with budgets per department and team', title: 'Budgets & alerts', body: 'See who is close to their limit before requests start failing.' },
  { file: 'usage', alt: 'The usage dashboard with cost, requests, latency and time to first token', title: 'Usage', body: 'Latency, time to first token and cost per model, department and rule.' },
]

export const DEPLOYS = [
  { icon: 'deployed_code', title: 'Docker Compose', body: 'Hardened production file: read-only, non-root, internal data network. One script creates certificates and secrets.', meta: 'deploy/compose.prod.yaml', href: 'docs/production-setup/' },
  { icon: 'lan', title: 'Kubernetes', body: 'Kustomize manifests with rolling updates and the restricted Pod Security Standard.', meta: 'deploy/kubernetes', href: 'docs/kubernetes/' },
  { icon: 'web', title: 'Portainer', body: 'No shell access? The same stack, configured only with environment variables. Certificates are generated on first start.', meta: 'compose.portainer.yaml', href: 'docs/runbook/#portainer-and-other-hosts-without-shell-access' },
  { icon: 'badge', title: 'Your identity provider', body: 'Keycloak, AD FS or Entra ID. Roles, department codes and AD groups are mapped from claims.', meta: 'FORS_OIDC_AUTHORITY', href: 'docs/identity-and-roles/' },
]

/**
 * Getting started: one tab per way in. Texts are Markdown; links are relative to the repository root, as in the README.
 * A path with `since` is left out until the CHANGELOG has that release, so nobody is told to download what is not there.
 */
export const PATHS = [
  { id: 'try', since: '0.16.0', title: 'Try it', body: 'One file on your own computer, with demo data and a fake LLM.', icon: 'laptop_mac',
    guide: ['Things to try', 'docs/try-it.md#things-to-try'],
    prereqs: ['Docker 28+ or Docker Desktop', 'Compose v2.24+', '2 GB free memory'],
    steps: [
      { title: 'Download the file and start it', body: 'It has everything: the gateway, the admin console, a login, demo data and a fake LLM. It listens on your own computer only.', shell: 'bash', code: `curl -fsSLO ${GH}/releases/latest/download/compose.trial.yaml
docker compose -f compose.trial.yaml up -d --wait` },
      { title: 'Send your first request', body: 'The demo key is in the file. The fake LLM repeats what you wrote.', shell: 'bash', code: `curl http://localhost:7080/v1/chat/completions \\
  -H "Authorization: Bearer fors-sk-ForsTrialKeyOnlyForYourOwnComputer000000001" \\
  -H "Content-Type: application/json" \\
  -d '{"model":"fors/chat-standard","messages":[{"role":"user","content":"Hello"}]}'` },
      { title: 'Open the admin console', body: 'Go to `https://localhost:7443` and accept the certificate, which was made on your computer. Sign in as `gateway-admin` with the password `fors-trial`. Your request is under **Usage**.', note: 'The password and the key are public. Put no real data in a trial; remove it with `docker compose -f compose.trial.yaml down -v`.' },
    ] },
  { id: 'docker', title: 'Quick start with Docker', body: 'Prebuilt images, one setting and a setup wizard.', icon: 'deployed_code',
    guide: ['The whole guide', 'docs/quick-start-docker.md'],
    prereqs: ['Linux + Docker 28+', 'Compose v2.24+', 'Two hostnames', 'An OIDC provider: Keycloak, Entra ID or AD FS'],
    steps: [
      { title: 'Download the Compose file', body: 'It is attached to every release, with that release\'s images pinned by digest.', shell: 'bash', code: `mkdir fors && cd fors
curl -fsSLO ${GH}/releases/latest/download/compose.portainer.yaml` },
      { title: 'Set your domain and start', body: 'The gateway is then `llm.<domain>` on port 8443 and the admin console `llm-admin.<domain>` on port 9443. For a test on your own machine, add both names to `/etc/hosts`.', shell: 'bash', code: `echo 'FORS_DOMAIN=example.se' > .env
docker compose -f compose.portainer.yaml up -d --wait` },
      { title: 'Connect your login', body: 'Read the setup code, open `https://llm-admin.<domain>:9443/setup` within the hour and follow the wizard. It shows what to register at your provider and tests the sign-in before it saves. There are no local accounts, so you need the provider for this step.', shell: 'bash', code: `docker compose -f compose.portainer.yaml logs adminapi | grep 'Setup code'` },
      { title: 'Add a provider and a model', body: 'Sign in. The installation is empty: add a department and a team, a provider, a model with **Discover models**, and a route named `fors/chat-standard` to it. [Your first model, key and request](docs/first-request.md) has every step.', shot: 'providers-discover', shotAlt: 'The Discover models dialog listing models from a provider' },
      { title: 'Create a key and call the gateway', body: 'Under **Keys**, choose **New key** and copy the secret, which is shown once. The certificate comes from the installation\'s own CA, so give curl that CA.', shell: 'bash', code: `docker run --rm -v fors-gateway_fors-certs:/c alpine cat /c/ca.pem > fors-ca.pem
export FORS_API_KEY='fors-sk-...'
curl --cacert fors-ca.pem https://llm.example.se:8443/v1/chat/completions \\
  -H "Authorization: Bearer $FORS_API_KEY" \\
  -H "Content-Type: application/json" \\
  -d '{"model":"fors/chat-standard","messages":[{"role":"user","content":"Hej"}]}'`, note: 'No answer? [If it does not work](docs/first-request.md#if-it-does-not-work) lists the usual causes.' },
    ] },
  { id: 'production', title: 'Production', body: 'Your own certificates, secrets on disk, a reverse proxy.', icon: 'dns',
    guide: ['Production setup', 'docs/production-setup.md'],
    prereqs: ['Linux + Docker 28+', 'Compose v2.24+', '2 vCPU, 4 GB RAM', 'An OIDC provider', 'Two hostnames'],
    steps: [
      { title: 'Download the newest release', body: 'The bundle has Compose files that point at the release\'s images by digest, the scripts and the guides.', shell: 'bash', code: `version=$(curl -fsSLI -o /dev/null -w '%{url_effective}' ${GH}/releases/latest | sed 's#.*/v##')
curl -fsSLO "${GH}/releases/download/v$version/fors-$version.tar.gz"
tar -xzf "fors-$version.tar.gz" && cd "fors-$version"` },
      { title: 'Generate secrets and certificates', body: 'The script asks for the public hostnames and, if you have it at hand, your OIDC authority. It creates an internal CA, certificates, passwords, the key pepper and `deploy/.env`. It is safe to run again.', shell: 'bash', code: `./deploy/init-deployment.sh
# behind nginx, NPM or F5:  --proxy
# with your own PKI:        --gateway-cert … --admin-cert …`, note: 'Back up `deploy/secrets/.pepper` and `deploy/certs/data-protection.pfx` separately from database dumps. Losing the pepper invalidates every key.' },
      { title: 'Start it', body: 'The production file is hardened: read-only, non-root, on an internal data network. It never seeds data and never runs Keycloak or the fake LLM.', shell: 'bash', code: 'docker compose -f deploy/compose.prod.yaml --env-file deploy/.env up -d --wait' },
      { title: 'Connect your login', body: 'If you gave the script an authority, sign in at `https://<admin host>:9443`. If you left it empty, read the setup code and open `/setup` on the same address: the wizard takes the provider and tests the sign-in. Roles, department codes and AD groups come from claims ([Identity provider and roles](docs/identity-and-roles.md)).', shell: 'bash', code: `docker compose -f deploy/compose.prod.yaml --env-file deploy/.env logs adminapi | grep 'Setup code'` },
      { title: 'Go to a first answer', body: 'Add a team, a provider, a model, a route and a key, and send a request: [Your first model, key and request](docs/first-request.md). Then read the [Runbook](docs/runbook.md) for backups, certificates and alerting.', shot: 'providers-discover', shotAlt: 'The Discover models dialog listing models from a provider' },
    ] },
  { id: 'local', title: 'Develop Fors', body: 'The source on Windows, with demo data and a fake LLM.', icon: 'terminal',
    guide: ['Local development', 'docs/local-development.md'],
    prereqs: ['Windows', '.NET SDK __SDK__', 'Aspire 13.6', 'Docker 28+', 'Node 24.15+'],
    steps: [
      { title: 'Install the admin UI packages', body: 'Clone the repository, then install the UI dependencies once.', shell: 'PowerShell', code: `git clone ${GH}.git
Set-Location fors\\src\\admin-ui
npm ci
Set-Location ..\\..` },
      { title: 'Start the stack', body: 'Aspire starts Postgres, Redis, Keycloak, the fake LLM, the gateway and the admin UI. Demo data is on by default.', shell: 'PowerShell', code: `.\\scripts\\Start-Dev.ps1          # with demo data
.\\scripts\\Start-Dev.ps1 -Empty   # empty database, only login users`, note: 'Prefer Visual Studio? Open `Fors.slnx`, set `Fors.AppHost` as the startup project and press F5.' },
      { title: 'Find the password and sign in', body: 'Aspire generated a password for the test users and keeps it in the AppHost\'s user secrets. This copies it to the clipboard. Open `https://localhost:5173` and sign in as `gateway-admin`.', shell: 'PowerShell', code: `$line = dotnet user-secrets list --project src\\Fors.AppHost | Select-String 'dev-user-password = '
($line.Line -split ' = ', 2)[1] | Set-Clipboard` },
      { title: 'Create a key', body: 'Under **Keys**, choose **New key**. The secret is shown once, so copy it now.', shot: 'secret-dialog', shotAlt: 'The “Copy your secret now” dialog after creating a key' },
      { title: 'Send your first request', body: 'Use the key with any OpenAI-compatible client. The fake LLM answers instantly.', shell: 'PowerShell', code: `$env:FORS_API_KEY = 'fors-sk-...'
$body = '{"model":"fors/chat-standard","messages":[{"role":"user","content":"Hej"}]}'
Invoke-RestMethod https://localhost:7212/v1/chat/completions -Method Post -ContentType application/json \`
  -Headers @{ Authorization = "Bearer $env:FORS_API_KEY" } -Body $body | ConvertTo-Json -Depth 5` },
    ] },
]

/** The codes a new application meets first. docs/errors.md has them all, and the build checks that these are among them. */
export const ERROR_CODES = [
  ['invalid_api_key', 401, 'The key is missing or unknown.'],
  ['model_not_found', 404, 'No alias or model has this name.'],
  ['model_not_allowed', 403, 'The key may not use this model or alias.'],
  ['rate_limited', 429, 'Too many requests or tokens per minute for this key.'],
  ['budget_exceeded', 402, 'A key, team or department budget has run out.'],
  ['pii_blocked', 400, 'Personal data was found and the key\'s PII policy is Block.'],
  ['no_eligible_provider', 503, 'No provider is available for this key, residency and model.'],
  ['all_providers_failed', 502, 'Every provider and fallback failed.'],
]

export const GLOSSARY = [
  ['Key', 'A secret that identifies an application and controls its access, limits and budget.'],
  ['Alias', 'A model name such as fors/chat-standard that the gateway maps to one or more provider models.'],
  ['Fallback', 'The next provider tried when a call fails before the response starts.'],
  ['Budget', 'The most an owner may spend during a calendar period.'],
  ['Residency', 'Where a provider runs: on-prem, EU or external. A key lists the residencies it may use.'],
  ['Routing rule', 'A condition on the request, such as a header or how much of the budget is left, that sends it to a different model. The x-fors-rule response header shows which rule applied.'],
]

/** docs/performance.md, Results (baseline 2026-11-02). All gateway figures on the site come from that one run. */
export const BENCH_DATE = '2 Nov 2026'

export const BENCH_STATS = [
  { label: 'Added latency', value: '0.61 ms', sub: 'Median, non-streaming, 1 client' },
  { label: 'Time to first byte', value: '0.92 ms', sub: 'Streaming, 1 client' },
  { label: 'Peak throughput', value: '20 868', sub: 'Streamed msg/s on 4 vCPUs' },
  { label: 'CPU per message', value: '0.18 ms', sub: 'Gateway process, 4 vCPUs' },
]

/** docs/performance.md, Results (baseline 2026-11-02), Scaling (streaming chat, msg/s). */
export const SCALE = [
  { id: 'clients', tab: 'By clients', label: 'Concurrent clients (4 vCPUs)', x: ['1', '4', '16', '64', '128', '256'], v: [754, 2689, 7558, 15039, 18072, 20868] },
  { id: 'vcpu', tab: 'By vCPUs', label: 'vCPUs (peak)', x: ['1', '2', '4', '6'], v: [5539, 11627, 21097, 24114] },
]

/** docs/production-setup.md, Sizing; measured in docs/performance.md, A small host (2026-11-02). */
export const SIZING = {
  measured: [
    { label: 'Gateway CPU at 50 msg/s', value: '0.36', sub: 'vCPU on average, limit 0.5' },
    { label: 'Gateway memory', value: '225 MB', sub: 'Highest, 100 msg/s, ~560 open streams' },
    { label: 'Added latency', value: 'None', sub: 'Measurable at 50 and 100 msg/s' },
    { label: 'Per usage record', value: '554 B', sub: 'Postgres, with indexes' },
  ],
  rows: [
    ['Gateway', '0.5 vCPU, up to 1', '256 MB, up to 512 MB', '–'],
    ['Admin API and UI', '0.25 vCPU', '256 MB, up to 512 MB', '–'],
    ['Postgres', '0.5 vCPU, up to 1', '512 MB, up to 1–2 GB', 'Usage data'],
    ['Redis', '0.1 vCPU', '64 MB, up to 256 MB', 'None'],
  ],
  totals: [
    ['One host for everything', '2 vCPU', '4 GB', '20 GB + usage data'],
    ['Gateway and admin API only', '1–1.5 vCPU', '1.5 GB', '5 GB'],
  ],
  disk: [['5 msg/s average', '≈ 90 GB'], ['10 msg/s average', '≈ 175 GB'], ['50 msg/s around the clock', '≈ 870 GB']],
}

export const COST_ROWS = [
  { step: 'Key and catalogue lookup', when: 'Before first byte', rt: '0', how: 'In memory; refreshed in the background' },
  { step: 'Rate limit, budgets + circuit state', when: 'Before first byte', rt: '1', how: 'One Lua script checks the rate limit and reserves key, team and department budgets; one MGET, pipelined' },
  { step: 'Budget reconciliation', when: 'After response', rt: '1', how: 'Pipelined, off the client\'s critical path' },
  { step: 'Usage record', when: 'Background', rt: '0', how: 'Batched, about ten records per Postgres COPY statement' },
]

/** docs/performance.md, Comparison with eneo, eneo v2.2.3 (2026-11-02, same run as the baseline; streaming, 4 vCPUs each). */
export const COMPARE = [
  { label: 'Time per streamed answer, 1 client (median)', max: 66.7, rows: [['Fors', 1.21, '1.2 ms'], ['eneo v2.2.3', 66.7, '66.7 ms']] },
  { label: 'CPU per message, 16 clients', max: 80.7, rows: [['Fors', 0.41, '0.41 ms'], ['eneo v2.2.3', 80.7, '80.7 ms']] },
  { label: 'Postgres statements per message', max: 78, rows: [['Fors', 0.6, '0.6, batched'], ['eneo v2.2.3', 78, '78']] },
]

export const BENCH_CODE = `# All BenchmarkDotNet benchmarks (~10 min)
dotnet run -c Release --project benchmarks\\Fors.Benchmarks -- --filter *

# Postgres/Redis calls per request + load test
dotnet run -c Release --project benchmarks\\Fors.Benchmarks -- audit

# Throughput and scaling against a fake LLM, pinned cores
cd benchmarks/compare && PLATFORMS="fake fors" ./run.sh && PLATFORMS="fake fors" ./scale.sh`

export const REPORTS = [
  { title: 'Performance', body: 'Every benchmark result, what a request costs and how to measure it.', href: 'docs/performance/' },
]
