---
title: Settings, Model availability
kind: page
route: settings/model-availability
policy: admin
topics: [settings]
also: [retired model, deprecated model, model check, modelltillgänglighet, modellen finns inte längre, modell borttagen, avvecklad modell, utgången modell, leverantören erbjuder inte modellen, nattlig kontroll, kontrollera modeller, modellen stängdes av]
since: 0.18.0
generated: false
---

# Settings, Model availability

*Model availability* under *Settings* shows the daily check for models that a provider no longer offers, and lets you run it
now.

## What it is for

*Model availability* under *Settings* is about noticing in time that a provider has retired a model. Once a day the admin API
reads each provider's model list and compares it with the models you have added. A model that is no longer in the list is
flagged.

A flagged model is shown under *Needs attention* on *Overview* when it is in use, and under
[Providers & models](/providers?tab=models), with the routes and routing rules it affects. Nothing is deleted, and the
gateway goes on sending requests to the model until it is turned off. The check also reads the day a model will be retired,
from the providers that publish it.

## Who sees it

Only a *Gateway admin* can open *Settings* and start a check. Other roles do not have it in the menu.

## What is on it

*Model availability* under *Settings* has a text about the check, the result of the last one, the button *Check now* and a
list of the providers.

### The last check

The result of the last check, on *Model availability* under *Settings*, says how many providers' lists were read, how many
could not be read, how many models are newly not offered and how many were turned off. *Next check* is when it runs again.
The first check is five minutes after the admin API has started, and then there is one every 24 hours.

### Last check per provider

The list of providers, on *Model availability* under *Settings*, shows for each provider when its list was last read, or why
it could not be. *Not checked* means that the list has never been read. That is always so for Azure OpenAI and Vertex AI,
which have no list of what you can call. A provider that is turned off or has no models is skipped, and keeps the time it
had.

A list that is empty, incomplete or cannot be read flags nothing.

### Turning models off automatically

The check turns off a model only for a provider that has *Disable models the provider no longer offers* on. The setting is on
the provider, under [Providers & models](/providers), and is off from the start. Even then a model is left on when a route or
routing rule that is on would have no working target without it, or when someone has chosen *Keep as it is*.

## What you can do here

On *Model availability* under *Settings* you can start a check. What to do about a model that is gone is chosen on the model.

### Check the models now

To see at once whether the providers still offer your models:

1. Open *Model availability* under *Settings*.
2. Choose *Check now*. The check runs in the background, and the button is greyed out until it is done.
3. If any model is newly not offered, open *Overview* and choose *Review* under *Needs attention*. A model that nothing uses
   is shown only under [Providers & models](/providers?tab=models).
4. Turn the model off, replace it with another, or choose *Keep as it is* if the provider still serves it without listing it.

What the check itself changes is in the [audit log](/audit) as `system:model-check`. What you change is there under your
name.

## When something looks wrong

The list of providers on *Model availability* under *Settings* shows which lists could be read, and that is the first thing
to look at.

### A provider's list cannot be read

When a provider has an error instead of a time, its models are not checked, and nothing is flagged or turned off. The error
says why:

- "Could not connect to the provider. Check the address." See the provider's address, and that the admin API can reach it.
- "The provider answered …." with a status code. With 401 or 403, the credential is probably wrong.
- "The provider returned an empty model list." The provider has a fault, or the account has no models.

Correct the provider under [Providers & models](/providers) and choose *Check now*.

### A model is flagged although it works

A model can be flagged although it still answers, if the provider serves it without listing it. Choose *Keep as it is* on the
model, in *Review* or *Discover models*. The warning goes away and the check never turns the model off. This lasts until the
provider lists the model again.

### A model was turned off by itself

If a model was turned off without anyone doing it, look in the [audit log](/audit) for `system:model-check`. The provider no
longer listed the model, and *Disable models the provider no longer offers* is on for the provider. The model stays off until
you turn it on, also if the provider lists it again.

### The check is switched off

"Switched off" means that the daily check is off for the whole installation, and there is no *Check now*. Models are then
checked only when you use *Discover models* on a provider. Those who run Fors turn the check on with
`Admin__CheckModelAvailability`.

### Another instance has the figures

"by another instance of the admin API, which has the figures" means that the check was done, but not by the part of Fors that
answered you. Look at the time for each provider instead, which all instances share.

## Related

- [Routes](routes.md)
- [Providers & models, Providers](providers-providers.md)
- [Needs attention items](../reference/attention.md#model-no-longer-offered)
- [Models a provider no longer offers](../../docs/model-availability.md)
