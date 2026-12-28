---
title: Providers & models, Providers tab
kind: page
route: providers?tab=providers
policy: admin
topics: [providers]
also: [provider, credential, base url, api key for a provider, drain, timeout, leverantör, leverantörer, modelleverantör, lägga till leverantör, ta bort leverantör, inloggningsuppgift, leverantörens api-nyckel, byta nyckel hos leverantören, adress, anslutning, testa anslutningen, dataplacering, var behandlas data, driftställe, inom EU, egen server, lokal modell, pausa leverantör, tömma trafik, stänga av leverantör, tidsgräns, leverantören svarar inte, fel nyckel, slut på kredit, hittar inga modeller]
since: 0.18.0
generated: false
---

# Providers & models, Providers tab

The *Providers* tab of *Providers & models* lists the services that run the models. Here you connect a provider, change its
address or credential, and stop sending requests to it.

## What it is for

The *Providers* tab is where the gateway gets its connections to the outside. A provider is one account or server that runs
models: an account with OpenAI, a resource in Azure, or a server in your own data centre. It has an address, a credential,
and a data residency that says where it processes data.

A provider answers nothing until it has models. They are on the other tab of the page, described in
[Providers & models, Models tab](providers-models.md). Applications normally call a route, which sends each request to one
of several models. If a provider then fails, the route can use a model of another one.

You can add the same service twice, for example one account per region or per agreement. Each is a provider of its own, with
its own name.

## Who sees it

The *Providers* tab opens only for a *Gateway admin*, who can do everything on it. For the other roles *Providers & models*
is not in the menu, and its address shows *No access*. They see the models they can use in the [Catalogue](catalog.md),
without addresses and credentials. [Roles and what they can open](../reference/roles.md) describes the roles.

A stored credential is never shown again, not even to a *Gateway admin*.

## What is on it

The *Providers* tab has a search box with filters, a table of providers and the button *New provider*. The number on the tab
is how many providers there are. A click on a row opens the form *Edit provider*, which also has *Discover models* and
*Drain provider*.

A yellow line says when providers have stopped offering models that you have added. *Review* opens the list, described in
[Models no longer offered](providers-models.md#models-no-longer-offered).

### Columns

The table on the *Providers* tab has one row per provider and 25 rows per page. All columns can be sorted. The search finds
a provider by name, display name, address or type, and the filters narrow the list by *Type*, *Residency* and *Status*.

| Column | Shows |
|---|---|
| *Provider* | The name, and the display name under it. |
| *Type* | Which kind of service it is. |
| *Residency* | Where it processes data, unless one of its models says otherwise. |
| *Status* | *Enabled* or *Disabled*. *Drained* is added while it gets no new requests, and a number when it no longer offers some of the models. |
| *Models* | How many models you have added from it. |

*Status* says what an administrator has chosen, not whether the provider answers. That is on
[Provider stability](provider-stability.md).

### Name

*Name*, in the form for a provider, identifies it in routes, reports and calls. It is required, can have at most 100
characters, and may hold lower case letters, digits and hyphens. It starts with a letter or a digit.

Applications can call a model as `<provider>/<model>`. If you rename the provider, those calls fail until the applications
use the new name, and the form warns with *Clients may need a change*. Routes keep working. Keys that name the provider
follow the new name, and so do the models that routing rules send requests to. A rule's condition on the model does not.

### Display name

*Display name*, in the form for a provider, is an optional name for people, of at most 200 characters. It is shown under the
name in the table. Applications never use it.

### Type

*Type*, in the form for a provider, decides how the gateway talks to the service and which endpoints it can serve.

| Type | Use it for |
|---|---|
| *OpenAI* | OpenAI's own API. |
| *Azure OpenAI* | Deployments in an Azure OpenAI resource. |
| *Azure AI Foundry* | A Foundry resource, with models from several publishers. |
| *Anthropic* | Anthropic's own API. |
| *Ollama*, *Ollama Cloud* | Your own Ollama server, or Ollama's cloud service. |
| *OpenAI-compatible* | Any other server with OpenAI's API, such as vLLM or LiteLLM. This is the default. |
| *GDM AI* | GDM's AI service, `https://ai.gdm.se/api/v1`. |
| *Gemini API* | Google's API with an API key. Its residency is always *External*. |
| *Google Vertex AI* | Google's models with a chosen location, such as the EU. |
| *Amazon Bedrock* | Models in an AWS region. |

The form says under *Residency* which endpoints the type supports. For *OpenAI-compatible* you choose them yourself.

### AWS region

*AWS region*, in the form for an *Amazon Bedrock* provider, is the region whose endpoint the gateway calls, such as
`eu-north-1` for Stockholm. It fills in *Base URL*. A region outside the EU/EEA, such as London or Zürich, requires the
residency *External*. [Amazon Bedrock](../../docs/providers-and-models.md#amazon-bedrock) describes the setup in AWS.

### Google Cloud project

*Google Cloud project*, in the form for a *Google Vertex AI* provider, is the project whose Vertex AI the gateway calls.
Enter the project's ID, not its name. Together with *Location* it fills in *Base URL*.

### Location

*Location*, in the form for a *Google Vertex AI* provider, decides where Google processes the requests. Enter `eu` for the
newest models within the EU, or a region such as `europe-west1` for older ones. With `global` Google chooses the country,
and the residency must then be *External*.

### Base URL

*Base URL*, in the form for a provider, is the address the gateway sends requests to. It is required and can have at most
500 characters. The form fills it in for Amazon Bedrock, Google Vertex AI and the Gemini API. The hint under the field says
what to enter for Azure AI Foundry and GDM AI. OpenAI's address is `https://api.openai.com/v1`, and Anthropic's is
`https://api.anthropic.com/v1`.

- The address must start with `https://`. `http://` can only be saved with the residency *On-prem*, and a gateway in
  production sends nothing to such an address.
- It must not contain a key or a password. Those go in *Credential*.
- If you change the server in the address, you must enter the credential again. The stored one is never sent to a new
  address.

### Authentication

*Authentication*, in the form for a provider, says how the credential is sent. The default for a new provider is
*No authentication*. The field is not shown for a type with only one way.

| Choice | How the credential is sent |
|---|---|
| *No authentication* | Not at all. For a server on your own network that asks for none. |
| *Bearer token* | In the header `Authorization`. |
| *API key header* | In the header `api-key`. |
| *X-API-Key header* | In the header `x-api-key`. |
| *Amazon Bedrock API key* | In the header `Authorization`. |
| *AWS access key* | Not at all: each request is signed with it. |

If you choose the wrong one, the provider usually answers 401.

### Credential

*Credential*, in the form for a provider, is the key or token that the provider has given you. It is stored encrypted and
never shown again. When you edit a provider, leave the field empty to keep the stored one.

- An AWS access key is written `ACCESS_KEY_ID:SECRET_ACCESS_KEY`.
- For Google Vertex AI, paste the whole JSON key file of a service account.

A new credential is used as soon as you save. If the gateway had paused the provider because the old one was rejected, or
because the account was out of credit, the pause ends at once.

### Remove stored credential

*Remove stored credential* is shown when the provider has a credential. Tick it and save, and the gateway forgets the
credential. A provider that asks for one then refuses every request.

### Residency

*Residency*, in the form for a provider, says where it processes data. It applies to all its models, unless a model has a
residency of its own.

| Residency | Meaning |
|---|---|
| *On-prem* | In the municipality's own data centre. This is the default. |
| *EU* | With a provider inside the EU/EEA. |
| *External* | Outside the EU/EEA. |

The gateway acts on it. A key with a limited data residency, or a request with personal data that must stay on-prem, is only
sent to models that fit. If you change the residency, some applications may lose models they use today, or be allowed models
they could not use before.

For Bedrock, Vertex AI and the Gemini API the console refuses a residency that the address contradicts. For all others it
trusts you, so read the agreement with the provider first.

### Endpoints this server offers

*Endpoints this server offers* is shown for an *OpenAI-compatible* provider. Choose what the software behind the address
supports. *Chat completions*, *Embeddings* and *Streaming* are chosen for a new provider, and at least one endpoint is
needed.

The gateway never sends a request for an endpoint that is not chosen. Without *Streaming*, streamed requests go to other
models. If you choose an endpoint that the server does not have, those requests fail there.

### Timeout

*Timeout (seconds)*, in the form for a provider, is how long the gateway waits for an answer before it tries the next model
of the route. It can be 1 to 900 seconds, and is 120 for a new provider. For a streamed answer it is the wait until the
stream starts, so a long answer is not cut off.

A short timeout moves on quickly from a provider that hangs, but cuts off slow models that answer in one piece. A long one
suits those, and makes applications wait longer when something is wrong.

### Enabled

*Enabled*, in the form for a provider, is on for a new one. Turn it off, and the provider's models get no requests and
disappear from the catalogue. Routes use their other models. If something uses the provider, the console first shows what.

To stop requests for a short time, use [Drain provider](#drain-provider-or-resume-traffic) instead.

### Prices from the provider's list

*Prices from the provider's list*, in the form for a provider, is on for a new one. The prices of its models are then
updated every day from a public price list, except for models that opt out. Turn it off if you have an agreement with prices
of your own, and set the price of each model yourself.

Not every provider has a price list. A local server, such as Ollama or vLLM, has none.
[Price from the provider's list](providers-models.md#price-from-the-providers-list) describes how it works for one model.

### Convert SEK prices at Riksbanken's daily rate

*Convert SEK prices at Riksbanken's daily rate* is shown for a *GDM AI* provider and is off by default. GDM's list is in
Swedish kronor, and the gateway counts in US dollars. On, the prices are converted at Riksbanken's latest rate, and a
model's price changes when the rate has moved 2% or more. Off, the fixed rate `Admin:GdmSekPerUsd` of the installation is
used. If there is none, you set the prices yourself.

### Disable models the provider no longer offers

*Disable models the provider no longer offers*, in the form for a provider, is off by default. A daily check compares your
models with the provider's own list. Off, a missing model is only flagged, and you decide. On, the check also disables it,
unless a route or a routing rule would be left without a working model.

The field is not shown for Azure OpenAI and Google Vertex AI, whose lists do not tell what is gone.
[Model availability](../../docs/model-availability.md) describes the check.

## What you can do here

On the *Providers* tab you add providers, test them, replace their credentials and stop sending requests to them. All
changes are written to the [audit log](audit.md).

### Add a provider

To add a provider, you need its address and, for most of them, a key from the provider. If the gateway cannot reach the
internet freely, the address must also be open in the firewall, for the gateway and the admin API
([Network and ports](../../docs/network-and-ports.md)).

1. Choose *New provider*.
2. Fill in *Name* and choose *Type*.
3. Fill in *Base URL*, or the fields that the type has instead, such as *AWS region*.
4. Choose *Authentication* and paste the key in *Credential*.
5. Choose *Residency*. It decides which requests may be sent there.
6. Choose *Create provider*. The console says *Provider saved*.
7. Open the provider in the table and choose *Discover models*. "Connection works." means that the address and the credential
   are right.
8. Choose the models you need and add them.

Azure OpenAI cannot list its deployments. [Add its models by hand](providers-models.md#add-a-model-by-hand).

### Test the connection

The connection to a provider is tested when you fetch its models. No model is added until you choose it. The console only
notes which of your models the provider still lists.

1. Open the provider in the table.
2. Choose *Discover models*. With unsaved changes the button is called *Save and discover models*.
3. Read the answer. "Connection works." is followed by the number of models. Otherwise the dialog says what the provider
   answered.
4. Choose *Close*.

The test is made from the admin API, and not from the gateway. If the two run on different networks, a working test does not
prove that the gateway reaches the provider. To see that too, add one model, call it with a key of your own, and look at the
request under [Usage](/usage?tab=requests). Until the model is in a route, only those who know its name call it, but keys with
*Allow all models* may.

### Replace a provider's API key or other credential

To replace the credential of a provider, which is usually an API key, make a new one with the provider first and let the old one
work until you are done.

1. Open the provider in the table.
2. Paste the new key in *Credential*.
3. Choose *Save changes*. The gateway uses the new key from the next request.
4. Choose *Discover models* to see that the provider accepts it, and then *Close*.
5. Revoke the old key with the provider.

### Drain provider or Resume traffic

*Drain provider* stops new requests to a provider for a while, for example during maintenance. Requests that have already
been sent are allowed to finish.

1. Open the provider in the table.
2. Choose *Drain provider*. A dialog shows which routes, rules and keys use it, and what stops working.
3. Confirm. The provider gets the status *Drained*, and routes use their other models.
4. When the maintenance is over, open the provider again and choose *Resume traffic*. It gets requests again at once.

A drained provider stays drained until someone resumes it. A model that is called by its own name, or is alone in its route,
fails with `no_eligible_provider` meanwhile.

### Delete a provider

Deleting a provider also removes its models and their prices. Usage that is already recorded is kept. The provider cannot be
deleted while a route or a routing rule uses one of its models.

1. Remove the provider's models from the [routes](routes.md) and [routing rules](routing-rules.md) that use them, or
   [replace them](providers-models.md#replace-a-model).
2. Open the provider in the table.
3. Open the ⋯ menu at the bottom of the form and choose *Delete provider…*.
4. Read what still uses it, such as keys and recent requests, and confirm.

If you may need the provider again, turn off *Enabled* instead.

## When something looks wrong

Problems with a provider show in three places: under *Needs attention* on *Overview*, on
[Provider stability](provider-stability.md), and in the requests under [Usage, Requests](usage-requests.md).

### The provider rejects the credential

A provider that rejects the credential usually answers 401, and *Overview* shows *Credential rejected*. The gateway then
prefers other providers for a few minutes at a time. A route with another model goes on working, and one without it fails.

1. See with the provider whether the key has expired, been revoked or belongs to another project.
2. Check that *Authentication* is the way the provider wants the key.
3. [Replace the credential](#replace-a-providers-api-key-or-other-credential).

A short-term key for Amazon Bedrock stops working within 12 hours. Use a long-term key or an AWS access key.

### The provider is out of credit

*Out of credit* on *Overview* means that the provider says the account has no money left, or has reached its spending limit.
Add credit or raise the limit with the provider. The gateway tries the provider again within a few minutes by itself. To use
it at once, [Out of credit](../reference/attention.md#out-of-credit) says how.

### Discover models gives an error

An error in *Discover models* tells you what the provider or the network answered.

| Message | What to do |
|---|---|
| "The provider answered 401." | The credential is wrong or has expired, or *Authentication* is wrong. |
| "The provider answered 404." | *Base URL* is wrong. A missing or doubled `/v1` is common. |
| "The provider did not answer in time." | The server is down, or a firewall drops the traffic. |
| "Could not connect to the provider. Check the address." | The name is misspelt, the port is closed, or the certificate is not trusted. |
| "The provider's address must use https." | Change *Base URL* to an address with `https://`. |
| "The provider returned no model list." | Check *Base URL*. If it is right, add the models by hand. |
| "The stored credential cannot be used. Enter it again." | Paste the credential again and save. |

### I must enter the credential again

"Enter the credential again when you change the provider's address. The stored credential is never sent to a new address."
appears when you change the server or the port in *Base URL*. This protects the key from being sent to someone else. Paste
the credential and save. If you do not have it, make a new one with the provider.

"Enter the credential again: the stored one is of another kind." appears when you change to an authentication that needs
another kind of credential.

### The name is refused

"Use only lower case letters, digits and hyphens, and start with a letter or a digit." means that the name of the provider has
a character that is not allowed. Write `azure-sweden`, not `Azure Sweden`.

"The change conflicts with existing data." means that another provider already has the name.

### An endpoint must be chosen

"Choose at least one endpoint the server offers." appears under *Endpoints this server offers* when you save an
*OpenAI-compatible* provider without any. Choose what the server supports and save again.

### The provider is enabled but gets no requests

An enabled provider that gets no requests is usually skipped for one of these reasons:

- It is *Drained*. Open it and choose *Resume traffic*.
- It has no enabled models, or no route uses them. See [Routes](routes.md).
- Its models come after others in the routes, and are used only when those fail.
- Its *Residency* does not fit the keys that are used.
- Its circuit is open after repeated errors, so other providers are preferred. See
  [Health & operations](ops.md).
- For an *OpenAI-compatible* provider, the endpoint or *Streaming* is not chosen.

### The provider cannot be deleted

"The provider cannot be deleted: it is used by" is followed by the routes and routing rules that use its models. Take the
models out of them or [replace them](providers-models.md#replace-a-model), and delete the provider again.

## Related

- [Providers & models, Models tab](providers-models.md): the models of the providers, and their prices.
- [Routes](routes.md): which models a request can be sent to, and in which order.
- [Provider stability](provider-stability.md): how well the providers answer.
- [Needs attention](../reference/attention.md): what each notice means.
- [Settings, Model availability](settings-model-availability.md): the daily check of what providers offer.
- [Providers and models](../../docs/providers-and-models.md): how each provider is set up, step by step.
- [Your first request](../../docs/first-request.md): from an empty console to an answer.
