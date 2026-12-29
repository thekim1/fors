# Providers and models

## What a provider serves

The provider type decides which gateway endpoints a provider serves; there is nothing to tick. Which **model** gets a
request then follows from the model's kind (an embedding model gets `/v1/embeddings`, a speech-to-text model
`/v1/audio/transcriptions`, and so on).

| Provider type | Serves |
|---|---|
| OpenAI, Azure OpenAI, Azure AI Foundry | chat completions, Responses, embeddings, speech to text, live audio (realtime), image generation and editing, streaming (Claude on Foundry: chat completions and Anthropic Messages; a reranker on Foundry: rerank) |
| Anthropic | chat completions (translated), Anthropic Messages, streaming |
| Amazon Bedrock (*from 0.17.0*) | chat completions, embeddings, streaming; Anthropic Messages for Claude; Responses for some models ([more](#amazon-bedrock)) |
| Google Vertex AI (*from 0.17.0*) | chat completions, embeddings, streaming; Anthropic Messages for Claude ([more](#google-vertex-ai-or-the-gemini-api)) |
| Gemini API (*from 0.17.0*) | chat completions, embeddings, image generation, streaming ([more](#google-vertex-ai-or-the-gemini-api)) |
| Ollama | chat completions, embeddings, streaming |
| Ollama Cloud | chat completions, streaming |
| OpenAI-compatible | the endpoints you choose under *Endpoints this server offers* (default chat completions, streaming and embeddings), since they depend on the server (vLLM, LiteLLM, Speaches, an on-prem speech server); *Rerank* can be ticked here |
| GDM AI | chat completions, embeddings, image generation and editing, speech to text, text to speech, rerank, SystemOne decisions, forecasts, document conversion and live transcription (GDM's vLLM protocol) |

### Amazon Bedrock

*From 0.17.0*

A provider is one AWS region. Choose the type **Amazon Bedrock** and enter the **AWS region**, for example `eu-north-1`. The address follows from
it: `https://bedrock-runtime.<region>.amazonaws.com`, or `….amazonaws.eu` for the AWS European Sovereign Cloud (`eusc-de-east-1`), which is a cloud of
its own with other accounts.

**Credential.** An IAM user with nothing but the permissions below, in one of two forms:

| Authentication | Enter | |
|---|---|---|
| *AWS access key* | `ACCESS_KEY_ID:SECRET_ACCESS_KEY`, and `:SESSION_TOKEN` after it for temporary credentials | For production: every request is signed (Signature Version 4), and the secret never leaves the gateway |
| *Bearer token* | An Amazon Bedrock API key | Quick to try. AWS recommends long-term keys for exploration only, and a short-term key stops working within 12 hours |

```json
{
  "Version": "2012-10-17",
  "Statement": [{
    "Effect": "Allow",
    "Action": [
      "bedrock:InvokeModel",
      "bedrock:InvokeModelWithResponseStream",
      "bedrock:ListFoundationModels",
      "bedrock:ListInferenceProfiles",
      "bedrock:CountTokens",
      "bedrock-mantle:CountTokens"
    ],
    "Resource": "*"
  }]
}
```

An API key also needs `bedrock:CallWithBearerToken`. The gateway cannot use a role of the machine it runs on (an instance profile or IRSA).
To change the key, save the new one in Fors before you delete the old one in AWS. Access to some publishers' models, Anthropic's among them, is requested once
in the Bedrock console.

**Where a request is processed** is in the beginning of the model's name. *Discover models* lists the names that work in the region, and many newer models
can only be called through an inference profile, which has such a beginning:

| Name | Processed in |
|---|---|
| `amazon.titan-embed-text-v2:0` | the provider's region |
| `eu.anthropic.claude-opus-5-5` | AWS regions in the EU |
| `global.anthropic.claude-opus-5-5` | any commercial AWS region: residency *External* |
| `us.`, `apac.`, `jp.` and others | that part of the world: *External* |

A provider in an EU region can have the residency *EU*. A profile that may leave the EU cannot: discovery adds it as *External*, saving it as *EU* is refused,
and so is an EU residency for a region outside the EU, such as London or Zurich. The newest models do not always have an `eu.` profile.

**You choose the model, and the gateway chooses the API.** Bedrock has several:

| Models | Called through | Clients can use |
|---|---|---|
| Claude | InvokeModel, in Anthropic's format | chat completions, Anthropic Messages |
| GPT, Grok, GLM 5.3 and later, Kimi K3, Amazon Ergo | Bedrock's OpenAI-compatible API | chat completions, Responses (not `gpt-oss`) |
| Other chat models: Nova, Llama, Mistral, DeepSeek, Qwen … | Converse | chat completions ([what is translated](calling-the-gateway.md#google-and-amazon-bedrock-models-through-chat-completions)) |
| Titan Text Embeddings, Cohere Embed | InvokeModel | embeddings |

Images, video, speech and reranking on Bedrock are not supported, nor are Bedrock's Guardrails, Agents and Knowledge Bases. Fors has its own
[content guard](content-guard.md).

- **Your own inference profiles**, which AWS uses to divide costs, are listed under the name you gave them. For a model called by an ARN that you add by hand,
  set its **Base model** (`anthropic.claude-opus-5-5`): the ARN does not say what it is.
- **A few models are only at Bedrock's other endpoint**, `bedrock-mantle`. Add it as a provider of its own, with the type *OpenAI-compatible*, the base URL
  `https://bedrock-mantle.<region>.api.aws/v1` and a Bedrock API key.
- **Token counting** (`/v1/messages/count_tokens`) of Claude 4.7 and later happens at that endpoint too, so the gateway must reach
  `bedrock-mantle.<region>.api.aws` for it. AWS does not count for every model.
- **Prices** come from models.dev, one for each part of the world. It has no price for the embedding models: enter it by hand.

**Claude Opus 5.6, Fable and Mythos require that prompts and answers are kept for 30 days**, on Bedrock and Vertex AI as at Anthropic itself, unless your
organisation has been approved without it. Until that is turned on, the cloud refuses the request. On Bedrock it is a data retention mode, which applies to the
whole account in a region ([how](https://platform.claude.com/docs/en/build-with-claude/claude-on-amazon-bedrock-legacy#data-retention)). On Vertex AI it is *data
sharing* for Opus 5.6, which lets Anthropic read the prompts and answers
([how](https://platform.claude.com/docs/en/build-with-claude/claude-models-on-google-cloud/google-managed#data-retention)). Claude Opus 5.5 and the other models
have no such condition.

### Google: Vertex AI or the Gemini API

*From 0.17.0*

Google sells the same Gemini models in two services:

| | Vertex AI | Gemini API |
|---|---|---|
| Made for | organisations, with a Google Cloud agreement | developers |
| Processed in | the location you choose, also only in the EU | any country Google chooses: always *External* |
| Credential | the key of a service account | an API key from Google AI Studio |
| Models | Gemini, Claude, open models, text embeddings | Gemini, Gemini's image models, embeddings |
| Clients can use | chat completions, embeddings; Anthropic Messages for Claude | chat completions, embeddings, image generation |

Google's documentation now also calls Vertex AI *Gemini platform* and *Agent Platform*.

**Vertex AI**

1. In Google Cloud, enable the API `aiplatform.googleapis.com` in a project, and create a service account with the role *Agent Platform User*
   (`roles/aiplatform.user`) and a JSON key for it. Claude and other partners' models are also
   [enabled one by one](https://docs.cloud.google.com/gemini/platform/models/partner-models/enable-partner-models) in the project's Model Garden.
2. In Fors, choose the type **Google Vertex AI**, enter the project's ID and a location, and paste the whole key file as the credential.

The gateway exchanges the key for access tokens at `oauth2.googleapis.com`, which it must reach, and renews them itself. Workload identity is not supported.

The **location** decides both where requests are processed and which models there are:

| Location | Processed in | Has, in December 2026 |
|---|---|---|
| `eu` | EU member states | the newer models: Gemini 3.5 and later, `gemini-embedding-2`, Claude 4.7 and later |
| A region in the EU, such as `europe-west1` | the EU, for some models in that very region | the older ones: Gemini 2.5, `gemini-embedding-001`, Claude up to 4.6 (in `europe-west1`) |
| `global` | any country: residency *External* | all Gemini and Claude models, previews too |

If you need both newer and older models within the EU, add two providers. Before you set the residency to *EU*, read what Google promises for each model
([Data residency](https://docs.cloud.google.com/gemini/platform/resources/data-residency)) and check your agreement.

- *Discover models* lists Gemini, Claude and text embeddings. Google does not say which of them your project and location have: the first request does. Add **open models**
  by hand with their publisher (`openai/gpt-oss-120b-maas`).
- **Prices** come from models.dev, which has those of `global`. Google charges 10 % more elsewhere for Claude 4.5 and later and for Gemini 3 and later
  that are not previews, so Fors adds it, and the price's source says so.
- **For a new search index,** choose `gemini-embedding-001` or `gemini-embedding-2`: Google retires the `text-embedding-*` models on 1 April 2027.
- Mistral's models, image models and private endpoints on Vertex AI are not supported.

**Gemini API**

Choose the type **Gemini API** and enter the key; the address is filled in. Two things in [Google's terms](https://aistudio.google.com/docs/terms) matter to an
organisation: only a **paid** project may serve people in the EEA (the EU included), Switzerland and the UK, and data may be stored or cached in any country where
Google or its agents have facilities. That is why the residency is always *External*. Use Vertex AI for anything that must stay in the EU.

A provider of the type *OpenAI-compatible* that already points at `generativelanguage.googleapis.com` can be changed to *Gemini API* and keeps its key, provided the
residency is *External*. It then gets prices, tool calls that work with Gemini 3 and later, and errors that name what Google does not support.

Embeddings are charged by the tokens that Google reports. `gemini-embedding-001` reports none, so its tokens are estimated from the length of the texts.

Enter the price of the image models (`gemini-…-image`) by hand, per picture: models.dev has only what their text costs, a fraction of it.

**Tool calls.** Gemini 3 and later put a signature in each tool call (`extra_content.google.thought_signature`) and want it back with the result. Clients that send
the assistant's message back unchanged do that. When one has dropped it, the gateway adds the value that Google documents for this, and the model goes on
without its earlier thoughts. When another provider refuses the field, the gateway asks again without it, so a conversation can move between models.

### GDM AI

GDM AI is a provider type of its own: base URL `https://ai.gdm.se/api/v1`, authentication *Bearer* (GDM also accepts
`x-api-key` on its Anthropic endpoint, which this provider type does not use yet). Its authenticated `/models` returns
only model ids, so discovery also reads GDM's **public model catalogue** at `Admin:GdmCatalogUrl`
(default `https://ai.gdm.se/api/model-status`, JSON) for the type, context window and list price of each model. It is
read without a provider credential or cookie (the older setting `https://ai.gdm.se/`, the public page, is read with
`RSC: 1`); a failure keeps the last catalogue and falls back to the built-in map of GDM's current model ids. The
authenticated provider call is still what proves the key and connection.

The public prices are in SEK excluding VAT. Set `Admin:GdmSekPerUsd` (for example `10.5`) to convert them to the USD
prices and budgets Fors stores; without it, model types and context windows are still imported but prices are entered by
hand. An exchange rate is an accounting decision, so the gateway does not choose one. Token, per-hour, per-megapixel
and per-page prices are converted automatically.

**Riksbanken's daily rate (per provider, off by default).** Turn on *Convert SEK prices at Riksbanken's daily rate*
on a GDM provider (`riksbankExchangeRate: true`) to convert its prices at Riksbanken's latest SEK/USD rate instead:
the SWEA API's series `SEKUSDPMI` (`Admin:RiksbankRateUrl`, default
`https://api.riksbank.se/swea/v1/Observations/Latest/SEKUSDPMI`, no key; empty turns it off), read at most every 12
hours with the daily price update and for discovery, and only while a GDM provider has it on (no request otherwise). Riksbanken publishes one rate per banking day; on other days the
latest is used.

- A rate outside 1 to 100 SEK, older than 14 days, or more than 20% from the last accepted one is refused; the last
  good rate is kept and the read retried after 30 minutes. Without any rate, the provider's prices stay as they are.
  The rate, its date and any error are shown in *Settings > Model prices*.
- So that the rate's daily drift does not add a price every day, a model's price changes only when the conversion
  moves one of its prices by 2% or more. Each price's source names the rate it used, for example
  `GDM public list: gdm/gemma4-31b-it at 10.49981 SEK/USD (Riksbank 2026-12-14)`.
- The setting only exists for GDM providers. `Admin:GdmSekPerUsd` still applies to GDM providers without it. The catalogue is merged into the same daily price update as
models.dev, and its source is recorded as `GDM public list: gdm/<model>`; turning off *Prices from the provider's list*
on the provider or model keeps a negotiated price.

GDM's OpenAI-compatible endpoints serve chat, embeddings, image generation/editing, reranking and recorded speech to
text. GDM's own `/api/v1/audio/speech`, `/api/v1/documents/convert`, `/api/v1/systemone` and `/api/v1/forecast` are
exposed by Fors as `/v1/audio/speech`, `/v1/documents/convert`, `/v1/systemone` and `/v1/forecast` with the same
request and response shapes:

- speech is billed from its `X-Audio-Duration-Seconds`;
- document conversion is billed from `usage.pages` (formats without pages count as one page-equivalent), with a
  configurable `Gateway:DocumentPageEstimate` reservation until the answer arrives (an answer without a page count is
  charged that estimate);
- decisions and forecasts are billed from the usage they report.

GDM's live transcription uses vLLM's WebSocket protocol rather than OpenAI Realtime, so it is served at
`/v1/realtime/gdm` with GDM's event shapes (top-level `session.update.model`, 16 kHz PCM, `transcription.done` with
`audio_seconds`). GDM's `quality=advanced` document conversion is billed as the model `docling-advanced`, which is not
in GDM's `/models`, so discovery offers it alongside `docling` with upstream model `docling` and a manual price unless
the public catalogue lists one. Give it its per-page price; clients ask for `docling-advanced` (or a routing rule
`params["quality"] == "advanced"` targets it). The provider receives a `docling` request that always has
`quality=advanced`, whatever the client sent. A `quality=advanced` request routed to plain GDM `docling` is refused
(400), so advanced pages are never charged at the standard price. When only a [request policy](admin-api.md#organisation)
asks for it, it is left out and the conversion is a standard one (*from 0.17.2*): let the key use `docling-advanced`
instead. A policy that forces `"quality": "standard"` holds every conversion on plain `docling` to that.

### Reranking (optional)

`POST /v1/rerank` scores documents against a query, for search and retrieval-augmented generation. It is optional:
nothing uses it until you add a provider that serves it. The gateway speaks the Cohere-compatible format (`query`,
`documents` as strings or `{ "text": … }` objects, `top_n`, `return_documents` in; `results[]` with `index` and
`relevance_score` out) and passes requests and answers through unchanged, so any server or service with that API
works, for example:

- **Berget AI** (Sweden, EU): base URL `https://api.berget.ai/v1`, model `BAAI/bge-reranker-v2-m3`;
- **vLLM**, **Infinity** or another on-prem server running a reranker such as `bge-reranker-v2-m3`;
- **Cohere** (its v1 rerank API) or **Jina**.

Add it as an *OpenAI-compatible* provider with the residency it has, tick **Rerank** under *Endpoints this server
offers*, and add the model with the kind **Rerank** (discovery recognises names containing `rerank`). Price it per
input token: the gateway reads `usage` (`prompt_tokens` or `total_tokens`) or Cohere's `meta.billed_units.input_tokens`,
and charges the request-size estimate (one token per four bytes of request body) when the provider reports neither. A provider
that bills per search instead has to be converted to a token price by hand. The context window is not checked before
sending (rerankers score each document separately and split long ones themselves). The residency ceiling, budgets, PII
guard and usage records apply as to every endpoint; request policies may set parameters but never `query` or
`documents`.

**A reranker on Azure AI Foundry** (Cohere Rerank, for example `Cohere-rerank-v5-fast`) is added under the existing
*Azure AI Foundry* provider, like Claude on Foundry: no second provider, no second credential. *Discover models* lists
it with the kind **Rerank** (its name, or a `rerank` capability), its **publisher** (`Cohere`, from the deployment's
`modelPublisher`) and a suggested residency (see below). The gateway calls it at
`https://<resource>.services.ai.azure.com/providers/<publisher>/v2` (the publisher in lower case) and appends
`/rerank`, with the provider's key in the `api-key` header; nothing about a publisher is in code. When a publisher's
route is different, or Foundry changes it, set the model's **Request address** in the model drawer (an address on the
provider's own resource only, since the provider's key is sent to it; another host is refused and never called) and,
if the API wants the key as a Bearer token, its **Request authentication**. The model drawer shows where requests go.
A Foundry reranker with neither a publisher nor a request address is not routed (the drawer says so). Health, circuit
breaker, usage and a key's provider allow-list count it as the Foundry provider; its chat and embedding models are
unchanged. Cohere reports `meta.billed_units.search_units`, not tokens, so a Foundry reranker is charged by the
request-size estimate at the model's input token price: convert Azure's price per search to a token price by hand
(the price of one search divided by the size of a typical request in tokens, times a million). Reranking is cheap, so
the estimate is enough for budgets; it is not an invoice. Before routing traffic, check the address once with the provider's key:

```bash
curl -s https://<resource>.services.ai.azure.com/providers/cohere/v2/rerank \
  -H "api-key: $FOUNDRY_KEY" -H 'Content-Type: application/json' \
  -d '{"model":"Cohere-rerank-v5-fast","query":"library opening hours","documents":["The city library is open 10-19.","Waste is collected every other week."]}'
```

## Where a model processes data

A provider's **residency** (on-prem, EU, external) is where its models process data, unless a model says otherwise.
One Azure AI Foundry resource can hold global, data zone and regional deployments, which do not all process data in the
same place, so every model has a **Residency** of its own in the model drawer: *Provider's* (the default) or on-prem,
EU or external. Everything that decides where a request may go uses the model's residency when it has one: a key's
allowed residencies, the PII on-prem restriction, the residency ceiling (`x-fors-max-residency`), `GET /v1/models`, the
`x-fors-residency` answer header, token quotas for one residency, the catalogue key holders see and the Data API's usage
aggregate. One provider per location is no longer needed.

*Discover models* suggests it for a Foundry deployment from its deployment type (`sku.name`), and you confirm or change
it before routing traffic:

| Deployment type | Suggested residency |
|---|---|
| Global (`GlobalStandard`, `GlobalProvisionedManaged`, `GlobalBatch`) | External: Azure may process the data in any region |
| Data zone (`DataZoneStandard`, `DataZoneProvisionedManaged`, ...) | EU when the provider's residency is EU (a resource in an EU region uses the EU data zone), otherwise External |
| Regional (`Standard`, `ProvisionedManaged`) or unknown | none: the provider's |

For Amazon Bedrock it follows from the inference profile, and for Vertex AI from the provider's location ([Amazon Bedrock](#amazon-bedrock),
[Google](#google-vertex-ai-or-the-gemini-api)).

The residency is a classification the admin is responsible for; check the deployment in the Foundry portal (its type
and the resource's region) and your agreement, as for a provider. For Amazon and Google, a residency that the address or the model's name contradicts is not
saved, such as *EU* for a `global.` profile.

## Removing a provider

Open the provider and choose **Delete provider…** in its menu (⋯). A provider with models is deleted together with them (*Delete provider and
N models*), with their price history, in one step; usage already recorded keeps its records and cost. This is meant for
a provider brought over with a configuration import that does not belong in this environment. It is refused while a
route or routing rule uses one of the models: the message names the route or rule, so take the models out of it first.
Each deleted model gets its own entry in the audit log. API: `DELETE /api/providers/{id}?deleteModels=true`.

## Changing a provider's address

The credential is write-only and tied to the address it was entered for: when you change the base URL to another scheme,
host or port, enter the credential again (or remove it). Another path on the same host keeps it.

Some addresses are refused, such as a cloud's metadata service or the gateway's own machine:
[which addresses a provider may have](network-and-ports.md#which-addresses-a-provider-may-have).

## Discovering models

Instead of typing models in by hand, choose **Discover models** on the *Models* tab of **Providers & models** and pick the
provider, or open the provider and choose it there. The Admin API calls the provider with its stored credential, so a
successful list also proves the connection and credential work. Pick the models to add and
the gateway creates them with what the provider reports:

| Provider | Listing endpoint | Reported details |
|---|---|---|
| OpenAI, OpenAI-compatible | `GET {baseUrl}/models` | context size and USD prices where present (OpenRouter-style) |
| Azure AI Foundry | `GET https://<resource>.services.ai.azure.com/api/projects/<project>/deployments?api-version=v1` (only the deployed models, by deployment name) | model, version, capabilities and a suggested USD price from Azure's list prices |
| Anthropic | `GET {baseUrl}/models`; an Anthropic provider at a Foundry project endpoint lists the project's Claude deployments | context size and capabilities |
| Ollama, Ollama Cloud | `GET /api/tags` then `POST /api/show` (a trailing `/v1` is stripped from the base URL) | context size and capabilities (tools, vision, thinking, embedding, ...) |
| Amazon Bedrock | `GET /foundation-models` and `GET /inference-profiles` at `https://bedrock.<region>.amazonaws.com` (only what the gateway can call) | base model of your own profiles, suggested residency and retirement date |
| Google Vertex AI | `GET /v1beta1/publishers/google/models` and `…/anthropic/models` at the location's address (Google's whole offer, not what the project may call) | names only |
| Gemini API | `GET /v1beta/models` | context size, and what each model can be called for |
| Azure OpenAI | not supported (deployments are not listable via the data plane) | add models manually |

**On or off.** *From 0.16.0*. A model with a price, reported, suggested or entered with *Edit*, is added switched on. A model without one is
added switched off, because the cost of its requests is not counted in usage and budgets. The list says which before you
add, and you can change it for each model. Afterwards the dialog shows the added models with what is left to do: set a
price, add the model as the last fallback of a route, and switch it on. Every step can be skipped.

**Models a provider no longer offers.** *From 0.16.0*. Discovery also compares the list with the models already added: a model the
provider no longer lists is shown under *No longer offered*, with the routes, routing rules and keys that use it and
whether they still have a working target, and you can disable it, replace it in its routes and rules with another model,
or keep it as it is. The admin API checks every provider once a day as well and warns on the Overview. A failed or
empty list flags nothing. The details, including what counts as listed and the optional automatic disabling, are in
[model availability](model-availability.md).

**Retirement dates.** *From 0.16.0*. Anthropic, OpenAI, GDM and Amazon Bedrock publish the day they retire a model. Discovery and the daily check read
it, and *Providers & models* shows it, with a *Retiring* status filter. For other providers, or to use another date, set
**Retirement date** in the model; it wins until you empty it. Nothing is disabled on the date
([details](model-availability.md#retirement-dates)).

For Azure AI Foundry, paste the **project endpoint** from the Foundry portal (`https://<resource>.services.ai.azure.com/api/projects/<project>`)
as the base URL. It is saved as entered, because discovery needs the project: `/openai/v1/models` would list every model the
resource *could* deploy, so discovery asks the project API for the deployments instead, and a model is added under its deployment
name, the name requests use. Requests go to the resource's `…/openai/v1`, which the gateway derives from the project endpoint.
A base URL without a project (`…/openai/v1` or the bare resource address) also works for requests, but discovery then has to use
Foundry's default project (`_project`), which not every resource has (404: enter the project endpoint). A Foundry provider set up
as *OpenAI-compatible* lists the whole catalogue.

**The same model from several providers.** A model's name is unique per provider (case-insensitively), so Foundry and
Ollama Cloud can both offer `DeepSeek-V4.1-Flash`. Clients call a model by its *public name*: the plain name while only one
provider has it, `<provider>/<model>` once several do (`<provider>/<model>` always works; the model list shows the public
name). A plain name several providers share is refused with `400 model_ambiguous`, listing the choices: the gateway never
picks a provider, and nothing falls back to another provider by itself, because providers can have different contracts and
failing can be better than an unexpected provider. To spread or fall back between providers, create a route under
*Routes* (it may carry the plain name; the route is then used) and order its targets. A key given the plain name while
several providers have it may use each provider's model of that name; restrict providers with the key's provider list.

**Adding a name another provider already has** (*From 0.16.0*) changes what clients must call, so the console asks first. Routing rules and
keys that used the plain name then get `<provider>/<model>` of the model they had: a rule keeps its model, and a key does
not come to allow the new one. To keep the plain name working for clients, create a route with that name first. Nothing is
asked or changed then, but a key that allows the name may use the new provider's model too.

**Before a change** (*From 0.16.0*), the console shows what it affects. A model's drawer lists under *Used by* the routes, routing rules and
keys that use the model, and its requests in the last 7 days. Disabling, renaming or deleting a model or provider, or
draining a provider, shows that list first and says which routes and rules are left without a working target, also a rule
that reaches the model through a route. A key marked *allows nothing else* cannot call any model afterwards. A model or
provider that a route or rule still uses cannot be deleted, nor a model that a rule names be renamed: the list says what to
change first. A *working* target is an enabled model that its provider offers, at a provider that is enabled and not drained.

**Renaming a provider** (*From 0.16.0*) moves the routing rules and keys that name it (`<provider>/<model>`, and a key's allowed providers)
in the same change. Clients that call `<provider>/<model>` must change themselves, and so must rule conditions that compare
`model` with such a name. A configuration document exported before the rename creates the provider again under its old name.

**One Foundry resource, one provider.** On Foundry, OpenAI, DeepSeek, Grok, Llama, Mistral and other models are served
by the OpenAI v1 API, but Claude only by the Anthropic API. An *Azure AI Foundry* provider handles both: add the resource
once, with the project endpoint (`https://<resource>.services.ai.azure.com/api/projects/<project>`) and the API key
(`api-key` header). Discovery lists every deployment of the project, Claude included, and records the model behind each
one as its **base model** (`gpt-4.1` behind a deployment called `prod-chat`). The gateway sends a deployment whose base
model (or, without one, deployment name) starts with `claude` to the resource's `…/anthropic/v1` with the same key (in
the `x-api-key` header the Anthropic API reads), and
every other deployment to `…/openai/v1`. Health, circuit breaker, usage and a key's provider allow-list treat it as the
one provider. Clients can call `/v1/chat/completions` or `/v1/messages` for Claude either way: the gateway
[translates](calling-the-gateway.md#claude-models-through-chat-completions).
For a Claude deployment added by hand under a name of its own, set its *Base model* (`claude-sonnet-4-5`) in the model
drawer. The gateway also needs it to know which settings the model takes.

An *Anthropic* provider with the same project endpoint still works and lists only the Claude deployments, so providers
set up that way before need no change; new setups need only the Foundry provider.

A Foundry provider serves `/v1/responses` for GPT-5/GPT-6 and other models used through it. Reasoning models
(o-series, GPT-5 and later) are added with the reasoning parameter profile, which sends `max_completion_tokens` and leaves out
the sampling parameters they reject. The answer's header `x-fors-ignored` names them (*from 0.17.1*).

**Tool calls on gpt-5.6 and GPT-6 through Chat Completions.** These models cannot combine reasoning with function tools on
`/v1/chat/completions` (*"Function tools with reasoning_effort are not supported … use /v1/responses"*), and leaving
`reasoning_effort` out does not help: they reason by default. Some (gpt-6-astra, gpt-6.1-sol) also reject
`reasoning_effort: "none"`. The gateway therefore sends a Chat Completions request that has `tools` and does not set
`reasoning_effort: "none"` to the provider's `/v1/responses` instead, and turns the answer, or the stream, back into Chat
Completions form: clients and agents keep using Chat Completions and keep their reasoning. Nothing needs configuring. It
applies to models with the reasoning profile whose upstream name is gpt-5.6 or later or GPT-6 or later. A deployment with
a name of its own (`prod-chat`) is bridged the first time the provider answers with that error; the gateway resends the
request through the Responses API and remembers the deployment until it restarts. Requests without tools, and requests
with `reasoning_effort: "none"`, stay on Chat Completions. The bridged request is sent with `store: false` (Chat
Completions' default) and non-strict function schemas unless the client asked otherwise. `stop`, `logit_bias`, `logprobs`
and `seed` have no Responses equivalent and are left out; `n` above 1, audio output and audio input are refused with a
400 that says why.

**Suggested Foundry prices.** Azure's deployment list has no prices, so discovery looks the model up in Azure's public
retail price list (`https://prices.azure.com`, no key; the admin API needs outbound HTTPS to it) for the region in
`Admin:AzurePriceRegion` (default `swedencentral`, i.e. `Admin__AzurePriceRegion`). The list names meters in free text
(`gpt 4.1 cached Inp glbl Tokens`, `GPT 5 Mini Inpt DZone 1M Tokens`), so a price is suggested only when the meters for
the deployment's model, version and type (Global, Data Zone or Regional standard) agree on one input, output and, where
listed, cached-input and audio-token price. Provisioned and batch deployments, Claude (billed through Azure Marketplace)
and models the list names differently get no suggestion. A suggested price shows *Azure list price* and the meters it
came from; it is a list price, so check it against your agreement before you add the model. The list is cached for 12 hours.

### Replacing a model

*From 0.16.0*

*Replace model…* on a model's ⋯ menu puts another model of the same kind in its place, for example before it is retired.
Choosing the new model first shows what changes, with links; nothing is saved until you confirm. Then, in one change:

- every route target, and every routing rule target and fallback, that uses the old model uses the new one. A route that
  already has the new model just loses the old one; rule targets that become the same model are joined, with their weights
  added; a rule that names a *route* with the old model's name is left alone;
- the old model is disabled. Clients that call it by name get an error and must change.

**Keys** are not changed unless you say so. The list shows the keys that can use the old model but not the new one:

- keys whose *allowed models* name the old one and not the new one. *Also let these keys use …* adds the new model to them (off by
  default; the old name stays in the list);
- keys whose allowed *providers* or *data residency* leave the new model out. Those limits are the key owner's policy and
  are never changed here: open the key to change it.

Each changed route, rule, key and the model get their own entry in the audit log.

### List prices

Model prices and details from models.dev. Prices for Amazon Bedrock, Anthropic (including Claude on
Foundry), the Gemini API, Ollama Cloud, OpenAI, OpenRouter and Vertex AI, and details and missing prices for Azure deployments, come from
[models.dev](https://models.dev), an open list maintained by its community (`Admin:PriceListUrl`, default `https://models.dev/api.json`, no key; the admin API needs outbound HTTPS to
`models.dev`). A provider's list is chosen by its type and address: `Anthropic` uses `anthropic` (at a Foundry address
`azure`), `AzureAIFoundry` and `AzureOpenAI` `azure`, `AmazonBedrock` `amazon-bedrock` (by the whole name, since `eu.` and `global.` have prices of their
own), `Gemini` `google`, `VertexAI` `google-vertex`, `OllamaCloud` (or `Ollama` at `ollama.com`) `ollama-cloud`, an
OpenAI or OpenAI-compatible provider at `api.openai.com` `openai` and at `openrouter.ai` `openrouter`; the model is looked
up by its base model, else its upstream model name (Ollama's `:latest` and `-cloud` suffixes are tried without). Local
Ollama and other servers are not in the list.

**Azure deployments** are priced by region and deployment type (global, data zone, regional, provisioned), which the
list does not know, so their price is set by hand (*Set by hand* mode): discovery suggests Azure's own list price, else
the models.dev price, and the daily update gives the models.dev price only to a deployment that has **no price at all**,
and never changes it after that. Claude on Azure is billed at Anthropic's price, so a Claude deployment follows the list
like any other model.

Every model has a **price mode**, shown under its price in *Providers › Models* (and a *Price* filter):

| Mode | When | Who sets the price |
|---|---|---|
| *Price list* | *Price from the provider's list* is on for the model and its provider, and the list prices the model | the daily update; **Add price** is off (the API answers 409) |
| *Set by hand (not in price list)* | both are on, but the list does not have the model (or has no price for it) | an admin, until the list has it: then its list price takes over |
| *Set by hand* | *Price from the provider's list* is off for the model or for its provider, or `Admin:AutoUpdatePrices` is off | an admin |

Both settings are on for new and existing models and providers. Turn one off for an agreed (discounted) price: on the
model (*Price from the provider's list* in the model drawer) or for the whole provider (*Prices from the provider's list* in the provider
drawer). Turning it on again lets the list price take over at the next update.

- **Daily update.** Once a day (two minutes after the admin API starts, then every 24 hours, or *Settings › Model prices ›
  Check now*) the admin API downloads the list and, for every model in mode *Price list*, adds the list price to the
  price history when it differs from the current price. It applies from the time of the check; earlier usage keeps its
  price, and the gateways pick it up within seconds. Input, output, cached input, cache write and audio-token prices come
  from the list; what the list leaves out (audio duration, per-image price, a missing cache price) is kept. Context tiers
  (a higher price above 200k tokens) are not used: the base price applies. A list price of 0 for both input and output is
  treated as unknown and never applied. A price set for a future date is left until it applies.
- **Model details.** The same update fills in a listed model's empty **description**, **capabilities** (tools, thinking,
  vision, audio, image generation), **context window** and **output limit**; it never replaces what is there. Discovery uses them too, for
  what the provider does not report. The description is shown in the catalogue key holders see.
- **Audit.** Each change is in the audit log as `system:price-list`, and the price history shows each price's source
  (`models.dev anthropic/claude-opus-4-5`, or *Admin*).
- **Turning it off.** `Admin:AutoUpdatePrices=false` (`Admin__AutoUpdatePrices`) stops the daily update (every model is
  then *Set by hand*) and keeps discovery's suggestions; an empty `Admin:PriceListUrl` stops both. Without internet
  access, serve a copy of `api.json` inside your network and set `Admin:PriceListUrl` to it. If the download fails, prices
  stay as they are and the next attempt is the next daily update, unless you choose *Check now*; *Settings › Model prices* shows the error.

List prices are public prices: discounts in your agreement are not in them.

### Requests from before a model had a price

*From 0.16.0*

A request to a model without a price is recorded with no cost, and adding the price does not change earlier requests.
*Settings › Missing costs* (gateway-admin) fills them in: choose a period (at most a year), look at the requests and the
missing cost per model, leave out the models that were meant to be free, and confirm. It cannot be undone.

- **Only a missing cost is filled in.** A cost that is not 0 never changes, so a price corrected afterwards does not change
  what was charged. A price of 0 is a price: requests made while it applied stay free.
- **Which price:** the one that applied at the time of the request or, before the model's first price, that first price.
  Planned prices do not count.
- **Reports, exports, the Data API's totals and the budget pages** show the added cost at once. The Data API's
  `/v1/usage/records` does not send again a record a consumer has already read.
- **Budget limits are left alone in the current period**, so no key is stopped for earlier use, and the budget pages can show
  more than the limit counts. The gateways keep their own running total; only if Redis loses it is it read again from the
  usage records, with the added cost.
- **Not included:** live audio sessions (one may have used two models), token counting (free), requests to a model that has
  been removed, and months that are only kept as [monthly totals](data-retention.md).
- **Can be too low** for requests from before 0.16.0: they have no cache-write or audio tokens or image counts recorded.
- **Security:** the admin API's database role still cannot change usage records. It calls the database function
  `fors_fill_missing_costs`, which only replaces a cost of 0. Each time, the audit log gets the period, the models, the
  number of requests and the sum.

### Capabilities, context window and prompt caching

Capabilities are stored on each model (`features`), shown in the Models table, and can be
edited in the model drawer. *Not set* means that nobody, and no price list, has said what a chat model can do; it is
used all the same. Providers without a list price (local Ollama, vLLM and other servers) get their prices
under the model's price history. A model's *context window* is used for routing: a prompt clearly larger is
not sent to it (see [routing rules](routing-rules.md)). Its *output limit* (the longest answer it can give, at most the
context window) is not enforced by the gateway; with the context window, capabilities and price it is handed to clients
on `GET /v1/models`, so a platform such as a RAG system fills its own settings from it
([integrations](integrations.md)).

**Prompt caching with Claude.** Clients of `/v1/messages` set their own `cache_control` markers. Requests the gateway
translates (OpenAI SDK clients calling a Claude model through `/v1/chat/completions`) get markers added, set by
`Gateway:PromptCaching`: `Static` (default) marks the tool definitions and the system prompt, which an application repeats
on every request; `Conversation` also marks the conversation so far, so the next turn of a chat reads it from the cache;
`Off` adds none. A cache hit costs a tenth of the input price, a write 1.25 times (enter the *Cache write* price below);
prompts below Anthropic's minimum (1 024 tokens, 2 048 for Haiku) are not cached and cost nothing extra.
`POST /v1/messages/count_tokens` is passed to the provider and is free: no budget, no tokens counted. On Amazon Bedrock, AWS counts for most Claude models only
([more](#amazon-bedrock)).

*Cache write* is for providers that charge for writing the prompt cache:
Anthropic bills `cache_creation_input_tokens` at 1.25 times the input price (2 times for the 1-hour cache), so enter
that for Claude models; left empty, cache writes are billed at the input price (as before this field existed, which
undercharged them). Prices, costs and budgets are all in USD. Audio, image-generation-only and moderation models
are left out of the list. Models added before this feature have no capabilities until you set
them or re-add them through discovery. Database migration `ModelFeatures` adds the column and
runs with the normal migration service.
