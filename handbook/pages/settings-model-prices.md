---
title: Settings, Model prices
kind: page
route: settings/model-prices
policy: admin
topics: [settings]
also: [models.dev, price list, list price, exchange rate, modellpriser, prislista, listpris, uppdatera priser, kostnad per token, växelkurs, Riksbanken, GDM-priser, avtalat pris, rabatt, fel pris, priset ändras inte, priser uppdateras inte]
since: 0.18.0
generated: false
---

# Settings, Model prices

*Model prices* under *Settings* shows how models' list prices are kept up to date, and lets you check the price list now.

## What it is for

*Model prices* under *Settings* is about the daily check of list prices. The gateway counts the cost of each request from the
price of its model. Once a day the admin API reads the open price list models.dev and gives each model that follows it its
new price.

Whether a model follows the list is set on the model and on its provider, under [Providers & models](/providers?tab=models).
List prices are public prices, so a discount in your agreement is not in them.

## Who sees it

Only a *Gateway admin* can open *Settings* and start a check. Other roles do not have it in the menu.

## What is on it

*Model prices* under *Settings* has a text about what follows the list, the result of the last check and the button
*Check now*. It also has information about GDM's prices when GDM's catalogue is configured.

### Which models follow the list

Models follow the price list when *Price from the provider's list* is on for the model, *Prices from the provider's list* is
on for its provider, and the list has a price for the model. Both settings are on from the start.

| Provider | What happens |
|---|---|
| Amazon Bedrock, Anthropic, the Gemini API, Ollama Cloud, OpenAI, OpenRouter, Vertex AI, and Claude on Azure AI Foundry | The price follows the list. |
| Other Azure deployments | They get the list price only while they have no price at all. After that it is never changed. |
| GDM AI | The price follows GDM's own list, converted from SEK, when an exchange rate is set. |
| Other servers, such as your own | They are not in the list. You set the price. |

A new price applies from the time of the check. Requests made earlier keep their cost. The check also fills in an empty
description, capabilities, context window and longest answer for a model, but never replaces what is there.

### The last check

The result of the last check, on *Model prices* under *Settings*, says when it was made, how many models follow the list, how
many prices were updated and how many models were given details. *Next check* is when it runs again. The first check is two
minutes after the admin API has started, and then there is one every 24 hours.

### GDM's prices

The text about GDM, on *Model prices* under *Settings*, says when GDM's public catalogue was last read. Its prices are in
SEK, and Fors counts in US dollars. They are converted in one of two ways:

- With the fixed rate in the admin API's setting `Admin:GdmSekPerUsd`.
- With Riksbanken's latest rate, for a GDM provider that has *Convert SEK prices at Riksbanken's daily rate* on. The rate and
  its date are shown here.

Without either, you set GDM's prices by hand.

## What you can do here

On *Model prices* under *Settings* you can start a check. Prices are changed on each model.

### Update the prices now

To get new list prices without waiting for the next check, choose *Check now* on *Model prices* under *Settings*. The check
runs in the background, so you can leave the page, and the button is greyed out until it is done. The result says how many
prices were updated.

Each changed price is in the [audit log](/audit) as `system:price-list`, and in the model's *Price history*.

### Use a price of your own

To use an agreed price instead of the list price, turn off the list for the model:

1. Open the model under [Providers & models](/providers?tab=models).
2. Turn off *Price from the provider's list* and choose *Save changes*.
3. Open the model again, choose *Add price* under *Price history*, and enter the price.

To set all of a provider's prices yourself, turn off *Prices from the provider's list* on the provider. If you turn the list
on again, the list price takes over at the next check.

## When something looks wrong

The result of the last check on *Model prices* under *Settings* says whether the list could be read. If it could, look at the
model itself.

### The price list could not be read

When the list could not be read, prices stay as they are, and Fors tries again at the next daily check. The message is one of
"The price list could not be reached.", "The price list did not answer in time.", "The price list could not be read." and
"The price list answered …." with a status code.

The admin API must be able to reach `models.dev` over HTTPS. If it may not, ask those who run Fors to put a copy of the list
inside your network and set `Admin:PriceListUrl` to it. Then choose *Check now*.

### A model's price does not change

When a model's price does not follow the list, open the model under [Providers & models](/providers?tab=models) and check, in
this order:

- *Price from the provider's list* is off, or *Prices from the provider's list* is off for its provider.
- The list does not have the model, or has no price for it. The model then says "Not in the provider's price list, so you set
  the price."
- It is an Azure deployment that already has a price.
- It has a price with a date in the future. The list waits until that price applies.

### The checks are switched off

"Switched off: prices change only when you add them" means that the daily check is off for the whole installation, and there
is no *Check now*. Those who run Fors turn it on with `Admin__AutoUpdatePrices`, and `Admin__PriceListUrl` must not be empty.

### Another instance has the figures

"by another instance of the admin API, which has the figures" means that the check was done, but not by the part of Fors that
answered you. The prices are updated. Look at a model's *Price history* to see what changed.

## Related

- [Providers & models, Models](providers-models.md)
- [Settings, Missing costs](settings-missing-costs.md)
- [List prices](../../docs/providers-and-models.md#list-prices)
- [GDM AI](../../docs/providers-and-models.md#gdm-ai)
