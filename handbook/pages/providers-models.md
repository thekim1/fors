---
title: Providers & models, Models tab
kind: page
route: providers?tab=models
policy: admin
topics: [providers]
also: [model, price, deployment, upstream model, capabilities, context window, retirement, modell, modeller, språkmodell, lägga till modell, ta bort modell, byta modell, ersätta modell, byta ut modell, modellpris, prislista, pris saknas, kostnad saknas, kostar noll, förmågor, kontextfönster, modellen finns inte, modellen fungerar inte, modellen har försvunnit, modellen erbjuds inte längre, avvecklas, pensioneras, slutdatum för modell, hitta modeller, bildmodell, tal till text, samma namn hos två leverantörer]
since: 0.18.0
generated: false
---

# Providers & models, Models tab

The *Models* tab of *Providers & models* lists the models that the gateway can send requests to. Here you add models, set
their prices, and replace those that a provider stops offering.

## What it is for

The *Models* tab is where you decide which models your organisation uses. A provider may offer hundreds. The gateway only
uses those you have added here, each with a name, a kind and a price.

A model belongs to one provider. The same model from two providers is two models here, and a route can use both, so that one
takes over when the other fails. Applications can call a model by its name, but a route is better: its name stays the same
when you replace the model behind it. Routes have a [page of their own](routes.md).

The price of a model decides what its requests cost in usage reports and budgets. A model without a price works, but its
requests are not counted in money.

The providers themselves, with address and credential, are on the other tab:
[Providers & models, Providers tab](providers-providers.md).

## Who sees it

The *Models* tab opens only for a *Gateway admin*, who can do everything on it. For the other roles *Providers & models* is
not in the menu, and its address shows *No access*. They see enabled models and their prices in the [Catalogue](catalog.md).
[Roles and what they can open](../reference/roles.md) describes the roles.

## What is on it

The *Models* tab has a search box with filters, a table of models and the buttons *Discover models* and *New model*. A click
on a row opens the form *Edit model*, which also shows what uses the model and its price history. On a phone
*Discover models* is in the menu *More actions*.

*New model* cannot be used until there is a provider. *Discover models* is shown when there is a provider that can list its
models, which is every type but Azure OpenAI.

### Columns

The table on the *Models* tab has one row per model and 25 rows per page. All columns but *Capabilities* can be sorted.

| Column | Shows |
|---|---|
| *Model* | The name, and under it the name the provider uses. If other providers have the same name, the line under says what applications must call it. |
| *Provider* | The provider, and where the model processes data. |
| *Kind* | What the model is for. |
| *Capabilities* | What a chat model can do besides text. *Not set* means that nobody has filled it in. |
| *Context* | How many tokens it can take in one request. |
| *USD per 1M tokens (in / out)* | The price now, or a price per minute, picture or page. Under it is where the price comes from. |
| *Status* | See [Status](#status). |

### Search and filters

The search box on the *Models* tab finds models by name, provider or capability. The filters are *Provider*, *Kind*,
*Status*, *Capability* and *Price*. Two of them answer common questions:

- *Status* with *Retiring* shows the models that have a retirement date.
- *Price* with *No price* shows the models whose requests cost nothing in the reports.

The filters are kept in the address, so you can bookmark a view or send it to a colleague.

### Status

The *Status* of a model on the *Models* tab can hold several notes at once.

| Status | Meaning |
|---|---|
| *Enabled* | The model can get requests. |
| *Disabled* | *Enabled* is off for the model. It gets no requests. |
| *Provider disabled* | *Enabled* is off for its provider. It gets no requests. |
| *Provider drained* | Its provider is drained. It gets no new requests until someone chooses *Resume traffic*. |
| "Not offered since" and a date | The provider no longer lists the model. It may still get requests. |
| *Not listed, kept* | The same, but someone has chosen to keep it. |
| "Retires" and a date | The provider or an administrator has set a retirement date. |
| "Retirement date passed" and a date | The date has passed. The gateway has not turned anything off. |

### Provider

*Provider*, in the form for a new model, is the provider that runs it. It cannot be changed later. To move to another
provider, add the model there and [replace](#replace-a-model) the old one.

### Name

*Name*, in the form for a model, is what applications call it, and what routes, rules and reports show. It is required, can
have at most 200 characters, and must be unique within the provider.

If you rename a model, applications that call the old name get an error until they are changed. Routes keep the model. Keys
that list the old name must be changed by hand. A model that a routing rule names cannot be renamed until the rule is
changed.

If a model of another provider already has the name, see
[Two providers have a model with the same name](#two-providers-have-a-model-with-the-same-name).

### Upstream model

*Upstream model*, in the form for a model, is the name the gateway sends to the provider. It must be exactly what the
provider calls it: a deployment name in Azure, a model ID or an inference profile in Amazon Bedrock, a model name elsewhere.
It is required and can have at most 200 characters. If it is wrong, the provider answers that the model does not exist.

### Base model

*Base model* is shown for a model in Azure, and for an Amazon Bedrock model whose name is an ARN. There the upstream name
says nothing about which model it is, so you name the model behind it, such as `gpt-4.1`. The gateway uses it to find
details and price. For Claude in Foundry, and for Bedrock, it also decides which of the provider's APIs is called.
*Discover models* fills it in.

### Kind

*Kind*, in the form for a model, decides which endpoints it can be used with and which routes can hold it. The default is
*Chat*.

| Kind | Used for |
|---|---|
| *Chat* | Conversations and text, also with pictures or tools. |
| *Embedding* | Turning text into vectors, for search. |
| *Speech to text* | Transcribing sound. |
| *Realtime (live)* | Talking with a model live. |
| *Live interpreting* | Interpreting speech while it is spoken. |
| *Image generation* | Making and editing pictures. |
| *Rerank* | Sorting search results by relevance. |
| *Text to speech* | Reading text aloud. |
| *Document conversion* | Turning documents into text. |
| *Decision (SystemOne)*, *Forecast* | Special models from GDM AI, or from a server that you say offers them. |

A request to the wrong kind is refused with `invalid_request`. The kind of a model that is in a route cannot be changed.

### Residency

*Residency*, in the form for a model, says where it processes data. By default it is the provider's. Choose another when one
model differs, such as a global deployment in an EU resource, which is *External*. Keys and rules for personal data use this
value to decide whether a request may be sent to the model, so a wrong one can send data to the wrong place.

*Discover models* suggests a value for Azure AI Foundry and Amazon Bedrock. Check it against the agreement.

### Publisher

*Publisher* is shown for a model in Azure AI Foundry. It is the company behind the model, such as Cohere. It matters only
for a reranker, whose address is made from it. *Discover models* fills it in.

### Request address

*Request address* is shown for a reranker in Azure AI Foundry. It is needed only if the address differs from the one the
gateway makes from *Publisher*. It must be on the same resource as the provider. *Request authentication* says how the
provider's key is sent there. A reranker with neither publisher nor address gets no requests.
[Reranking](../../docs/providers-and-models.md#reranking-optional) has more.

### Parameter profile

*Parameter profile*, in the form for a model, adjusts chat requests to what the model accepts. *Standard* is the default.
*OpenAI reasoning* is for OpenAI's reasoning models, which refuse some parameters: the gateway then sends
`max_completion_tokens` instead of `max_tokens`, and leaves out others, such as `temperature`. *Discover models* chooses it
for models whose name shows that they need it.

### Description

*Description*, in the form for a model, is optional and can have at most 1,000 characters. It is shown in the
[Catalogue](catalog.md), so write what the model is good for.

### Context window

*Context window (tokens)*, in the form for a model, is how much the model can take in one request. The gateway estimates the
size of each request. It does not send one that is clearly too long to this model, but to the next in the route that has
room. If none has, the application gets `context_length_exceeded`. Empty means that the gateway does not check, and the
provider answers for itself.

### Output limit

*Output limit (tokens)*, in the form for a model, is the longest answer it can give. The gateway only passes it on to
applications that ask for the list of models. It does not shorten answers. It cannot be larger than the context window.

### Capabilities

*Capabilities*, in the form for a model, are tags such as Tools, Vision and Thinking. They tell people and applications what
the model can do. They do not decide what is allowed: a picture sent to a model without the tag Vision still goes to the
provider.

### Retirement date

*Retirement date*, in the form for a model, is the day the provider retires it. Leave it empty to use the provider's own
date, where the gateway can read one. A date that you enter wins. *Overview* and the table warn from 60 days before.

Nothing is turned off on the date. Replace the model before then, or requests to it start to fail when the provider stops.

### Enabled

*Enabled*, in the form for a model, is on for a new one. Turn it off, and the model gets no requests and disappears from the
catalogue. Routes use their other models. An application that calls it by name gets `no_eligible_provider`. If something
uses the model, the console first shows what.

### Price from the provider's list

*Price from the provider's list*, in the form for a model, is on for a new one. The price is then updated every day from a
public price list, and you cannot add one yourself. Turn it off, and save, to use a price of your own, such as one from an
agreement.

It cannot be changed when the provider has no price list, or when *Prices from the provider's list* is off for the provider.
The table shows where the price of each model comes from:

| Text | Meaning |
|---|---|
| *Price list* | The price follows the list. |
| *Set by hand (not in price list)* | The list does not have the model, so you set the price. If it is added to the list, the list takes over. |
| *Set by hand* | The list is turned off for the model or its provider, or the provider has none. |

[List prices](../../docs/providers-and-models.md#list-prices) describes where the prices come from.

### Price

*Price*, in the form for a new model, is optional. You can also add it later. All prices are in US dollars, and text is
priced per million tokens. If you enter any price, you must enter *Input*, *Cached input* and *Output*. A 0 is allowed.

The other prices are for models that need them: *Cache write* for models that charge extra to save a prompt, audio per
second, minute or hour, audio per token, pictures each or per megapixel, and documents per page. An empty *Cache write*
counts as the input price, and an empty price for audio tokens as the price of text.

## What you can do here

On the *Models* tab you add models, price them, replace them and remove them. All changes are written to the
[audit log](audit.md).

### Discover models

*Discover models* asks a provider which models it offers, and adds those you choose with details and prices filled in where
they are known. This is the usual way to add models.

1. Choose *Discover models*, and choose the provider under *Provider*. The dialog says "Connection works." and how many
   models it found.
2. Search, or filter on *Kind* and *Capability*. *Show* can hide the models you already have.
3. Tick the models you need. *Edit* on a row changes its capabilities and price before it is added.
4. Look at *Switched on when added*. It is on for models with a price and off for those without.
5. Choose the button at the bottom that says how many are selected.
6. Under *What’s next*, set a price for the models that have none, and put a model last in a route with
   *Add as last fallback*.
7. Choose *Done*.

A key with *Allow all models* can use a new model as soon as it is enabled. Other keys must be given it, or a route it is
in.

If the dialog shows an error, [Discover models gives an error](providers-providers.md#discover-models-gives-an-error)
explains it.

### Add a model by hand

Add a model by hand when the provider cannot list it: deployments in Azure OpenAI, and open models in Google Vertex AI.

1. Choose *New model*.
2. Choose *Provider* and fill in *Name*, which is what applications will call.
3. Fill in *Upstream model* exactly as the provider writes it.
4. Choose *Kind*. For Azure, fill in *Base model* as well.
5. Check *Residency*.
6. Fill in *Price*, if the model is not in the provider's price list.
7. Choose *Create model*. The console says *Model saved*.

Send a test request to the model before you put it in a route. [Your first request](../../docs/first-request.md) shows how.

### Set a price

Add a price when a model has none, or when your price changes. *Add price* is greyed out while the model follows the price
list.

1. Open the model in the table.
2. If it follows the list, turn off *Price from the provider's list*, choose *Save changes* and open the model again.
3. Under *Price history*, choose *Add price*.
4. Fill in the prices.
5. Choose *Effective from*. If you leave it empty, the price applies from now. A later date is allowed.
6. Choose *Add price*.

Requests that already have a cost keep it. Requests that were made while the model had no price can be given one afterwards
under [Settings, Missing costs](settings-missing-costs.md).

### Replace a model

*Replace model…* moves all routes and routing rules from one model to another of the same kind, and disables the old one.
Use it when a provider retires a model.

1. Add the new model and send it a test request.
2. Open the old model in the table, and choose *Replace model…* in the ⋯ menu at the bottom of the form.
3. Choose the new model. *Will change* lists the routes and routing rules that change. A model that is disabled or no longer
   offered cannot be chosen, nor one whose provider is disabled or drained.
4. If some keys may use the old model but not the new one, decide whether to tick the box that lets them. If you do not,
   their requests to the new model are refused.
5. Choose *Replace model*.

Keys whose allowed providers or data residency exclude the new model are listed, but not changed. Applications that call the
old model by name get an error and must change.

### Models no longer offered

A yellow line on *Providers & models* says when providers have stopped listing models you have added. A daily check finds
them. [Settings, Model availability](settings-model-availability.md) shows when it last ran.

1. Choose *Review* in the yellow line.
2. Start with those marked *Requests fail*: a route or a rule has no working model left. *Needs a decision* means that the
   model is used, but something else can answer. *No impact* means that nothing needs it.
3. For each model, choose *Replace…*, *Disable*, or *Keep as it is* if you know that the provider still serves it.

Nothing is deleted. If the provider lists the model again, the note disappears. A model that has been disabled stays
disabled.

### Delete a model

Deleting a model also removes its price history. Usage that is already recorded is kept.

1. Take the model out of the routes and routing rules that use it, or [replace it](#replace-a-model).
2. Open the model in the table.
3. Choose *Delete model…* in the ⋯ menu at the bottom of the form.
4. Read what still uses it, and confirm.

If you may need the model again, turn off *Enabled* instead.

## When something looks wrong

Most problems with a model show as an error in an application. Find the request under [Usage, Requests](usage-requests.md)
and read its error code. All codes are in [Errors](../../docs/errors.md).

### The model costs nothing in the reports

A model that costs nothing usually has no price. Its form then says
*No price: the cost of its requests is not counted in usage and budgets.*

1. Choose *No price* in the filter *Price* to see all such models.
2. [Set a price](#set-a-price).
3. Fill in the cost of the earlier requests under [Settings, Missing costs](settings-missing-costs.md).

Until the model has a price, its requests do not count against budgets in money.

### An application cannot use the model

An application that cannot use a model gets one of these codes:

| Code | Reason | What to do |
|---|---|---|
| `model_not_found` | No model or route has the name, or the route is disabled. | Compare the name with *Name* here, letter by letter. |
| `model_ambiguous` | Several providers have a model with the name. | Call it as the table says, with the provider first. |
| `model_not_allowed` | The key may not use the model. | Change the [key](keys.md). |
| `no_eligible_provider` | The model or its provider is disabled or drained, or its residency does not fit. | Look at *Status*, and at the provider. |
| `invalid_request` | The model is of another *Kind* than the endpoint needs. | Use the right endpoint, or correct *Kind*. |
| `all_providers_failed` | The provider did not give an answer. | See [Provider stability](provider-stability.md). |

### The provider says that the model does not exist

If the provider answers 404 for a model, the name sent to it is wrong or the model is gone.

1. Open the model and compare *Upstream model* with the provider's own console. In Azure it is the name of the deployment,
   not of the model.
2. Look for "Not offered since" under *Status*. If it is there, [replace the model](#replace-a-model).
3. For Amazon Bedrock and Google Vertex AI, check that your account may use the model in that region.

### Two providers have a model with the same name

When two providers have a model with the same name, the gateway cannot tell which one an application means. Applications
must then call `<provider>/<model>`. The plain name is refused with `model_ambiguous`, unless a route has it. A disabled
model counts too, so deleting one that is no longer needed can free the name.

"Another provider already has" and the name is shown when you are about to cause this. *Use the name anyway* goes on, and
routing rules and keys follow to the old model. Applications do not. To avoid it, give the new model another *Name*.
*Upstream model* can still be the same. If applications should use both models, make a [route](routes.md) of them.

### The list price is wrong

A list price can differ from your invoice, for example when you have an agreement with a discount. Turn off
*Price from the provider's list* and [set the price](#set-a-price). *Add price* is greyed out until you have done so. If a
price has not been updated, [Settings, Model prices](settings-model-prices.md) shows when the list was last read and can
read it again.

### The model cannot be changed or deleted

"The model cannot be deleted: it is used by" is followed by the routes and routing rules that use the model.
*Replace model…* moves them all at once. The same applies when the console refuses to change the *Kind* of a model, or to
rename one that a routing rule names. Change those routes or rules first.

## Related

- [Providers & models, Providers tab](providers-providers.md): address, credential and residency of the providers.
- [Routes](routes.md): names that lead to one or several models.
- [Catalogue](catalog.md): what everyone sees of the models.
- [Settings, Model prices](settings-model-prices.md): when the price lists were read.
- [Settings, Missing costs](settings-missing-costs.md): requests that were made without a price.
- [Settings, Model availability](settings-model-availability.md): the daily check of what providers offer.
- [Providers and models](../../docs/providers-and-models.md): how each provider's models are set up.
- [Image generation](../../docs/image-generation.md), [Speech to text](../../docs/speech-to-text.md) and
  [Live audio](../../docs/live-audio.md): what such models need.
