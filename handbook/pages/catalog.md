---
title: Catalogue
kind: page
route: catalog
policy: signed-in
topics: [catalog]
also: [catalog, model list, base url, available models, alias, katalog, modellkatalog, vilka modeller finns, tillgängliga modeller, modellista, gatewayens adress, bas-url, adress till gatewayen, komma igång, vad kostar modellen, pris per modell, modellnamn, vad heter modellen, modellen syns inte, saknas i katalogen]
since: 0.18.0
generated: false
---

# Catalogue

The *Catalogue* shows the address of the gateway and the models that applications can call through it, with their names and
prices.

## What it is for

The *Catalogue* is for those who build or set up an application that uses the gateway. It answers three questions: which
address to call, which name to give as the model, and what it costs.

It lists two kinds of names. A model alias is a name that leads to one or several models, and is made under
[Routes](routes.md). A model is one model with one provider. Choose an alias when there is one that fits, because it keeps
working when the model behind it is replaced.

The *Catalogue* says what exists, not what a certain key may use. A key can be limited to some models, and is then refused
the others.

## Who sees it

The *Catalogue* opens for everyone who can sign in, also those who have no role. All see the same content. It is not limited
to the user's departments, teams or keys, and nobody can change anything on it.

A *Gateway admin* decides what is in it, by adding and enabling models under [Providers & models](providers-models.md) and
routes under [Routes](routes.md). [Roles and what they can open](../reference/roles.md) describes the roles.

## What is on it

The *Catalogue* has the address of the gateway at the top, then a search box with the filter *Kind*, and two tables:
*Model aliases* and *Models*. The search looks in names and descriptions, and works on both tables at once.

### Gateway base URL

*Gateway base URL*, at the top of the *Catalogue*, is the address that applications call. It ends with `/v1`. *Copy* copies
it. An application also needs a key, which a team gets from someone who manages [Keys](keys.md).

*Getting started guide* opens a guide for developers in a new tab.

### Model aliases

*Model aliases* is the table of routes in the *Catalogue*. An alias is listed when it is enabled and at least one of its
models can be used.

| Column | Shows |
|---|---|
| *Alias* | The name to give as the model, with its description and kind. |
| *Residency* | Where its models process data. It can be more than one place. |
| *Capabilities* | Which endpoints can be used with it, such as chat or embeddings. Point at one to see its full name. |
| *Input, USD per 1M* | The price of what the application sends. |
| *Output, USD per 1M* | The price of what the model answers. |

An alias shows the highest price among its models. The cost of a request depends on which of them answers.

### Models

*Models* is the table of single models in the *Catalogue*. A model is listed when it is enabled and its provider is enabled
and not drained. The table has the columns *Model*, *Residency*, *Kind* and the two prices. Under the name is a description,
and tags for what the model can do, such as tools or pictures.

The name under *Model* is exactly what the application must send. When several providers have a model with the same name,
the provider is part of it, as in `azure-sweden/gpt-4.1`.

### Prices

The prices in the *Catalogue* are in US dollars per million tokens, unless another unit is shown, such as per minute,
picture or page. They are the prices the gateway counts with, and what the provider invoices can differ. A dash means that
no price is set, or that the model has no price for output.

### Residency

*Residency* in the *Catalogue* says where a model processes data: *On-prem* in the municipality's own data centre, *EU*
within the EU/EEA, and *External* outside it. A key can be limited to some of them.

## What you can do here

In the *Catalogue* you find what an application needs to be set up. Nothing on the page can be changed.

### Connect an application

To connect an application to the gateway, you need an address, a key and the name of a model.

1. Copy *Gateway base URL* with *Copy*.
2. Get a key from someone who manages keys for your team.
3. Find an alias or a model of the right *Kind*, and note its name.
4. Enter all three in the application, wherever it asks for OpenAI's or Anthropic's address, key and model.
5. Send a request.

[Calling the gateway](../../docs/calling-the-gateway.md) has examples.

### See which models a key may use

The *Catalogue* does not know which key you have. Ask the gateway instead, with the key: `GET /v1/models` lists only the
models and aliases that the key may use. [Which models can I use?](../../docs/calling-the-gateway.md#which-models-can-i-use)
shows how.

## When something looks wrong

If a model is missing or refused, first find out whether it is missing for everyone or only for one key.

### A model is missing in the Catalogue

A model that is missing in the *Catalogue* has not been added, or cannot be used right now. Reload the page first, because
it does not update by itself. Then a *Gateway admin* can look under [Providers & models](providers-models.md):

- Is the model there, and is it *Enabled*?
- Is its provider enabled, and not *Drained*?

An alias is missing when its route is disabled, or when none of its models can be used.

### The application is refused a model that is in the Catalogue

An application can be refused a model that is in the *Catalogue*, because the *Catalogue* shows more than each key may use.
The error code says why.

- `model_not_allowed`: the key may not use the model. Ask the person who manages the key to add it.
- `model_not_found`: the name is misspelt. Copy it from the *Catalogue*.
- `model_ambiguous`: write the name with the provider first, as the *Catalogue* does.

[Errors](../../docs/errors.md) lists all the codes.

### The price is missing or looks wrong

A dash instead of an input price means that the model has no price. Its requests are then not counted in money. A
*Gateway admin* can [set a price](providers-models.md#set-a-price).

A price on an alias that seems too high is the highest among its models. Look at each model in the table *Models* for its
own.

### The address is wrong

*Gateway base URL* comes from the installation, not from the console. If it shows an internal address or `localhost`, ask
those who run the installation to set `Gateway:BaseUrl` for the admin API.

## Related

- [Providers & models, Models tab](providers-models.md): where models are added and priced.
- [Routes](routes.md): where the aliases are made.
- [Keys](keys.md): which models a key may use.
- [Calling the gateway](../../docs/calling-the-gateway.md): examples for developers.
- [Errors](../../docs/errors.md): what each error code means.
