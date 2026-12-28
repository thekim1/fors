---
title: Routes
kind: page
route: routes
policy: admin
topics: [routes]
also: [route, alias, model alias, fallback, failover, load balancing, priority, weight, rutt, rutter, modellalias, reservmodell, reservväg, lastbalansering, prioritet, vikt, fördela trafik, byta modell, byta namn på modell, modellen hittas inte, anrop misslyckas, modellen svarar inte]
since: 0.18.0
generated: false
---

# Routes

The *Routes* page lists the model names that applications can call, and the models that answer behind each name. Here you
decide which model is tried first, which take over, and how traffic is shared.

## What it is for

The *Routes* page gives applications a model name that keeps working. A route is such a name, for example `chat-standard`.
Behind it are one or more targets, each a model of a provider. The application asks for the route, and the gateway chooses
the target.

You can then replace the model behind the name, add a second provider or move traffic, and no application has to change. When
a provider fails, the gateway tries the route's next target in the same request.

A route always works the same way for everyone who calls it. To send only some requests elsewhere, for example those from one
team, use [routing rules](routing-rules.md).

## Who sees it

Only a *Gateway admin* can open the *Routes* page and change routes. Other roles do not have it in the menu. They see the
routes that are on, as model aliases, in the [Catalogue](/catalog). [Roles and what they can open](../reference/roles.md)
describes the roles.

## What is on it

The *Routes* page has the list of routes to the left and the chosen route to the right. On a small screen it shows the list
first, and a route opens as a page of its own. *New route* and *Edit route* open the form. *Delete route…* is in the menu
beside *Edit route*. Every change reaches the gateways within seconds.

### The list of routes

The list on the *Routes* page shows each route's name, its kind, how many targets it has, and *Disabled* when it is off. A
warning sign means that at least one target is unavailable: its model or provider is off, the provider is drained or has an
open circuit, or the provider no longer offers the model. The route may still work through its other targets. The address
names the chosen route, so it can be sent to a colleague.

### Fallback chain

*Fallback chain*, on a route, shows its targets in the order they are tried. The boxes are numbered from 1 by their place,
whatever numbers are set in *Priority*. The first is *Tried first* and the others are *Fallback*. The percentage is the
target's share of the traffic among targets with the same priority. A target that gets no requests now has 0%.

Each target has a badge with its state. There is none when the provider's state cannot be read.

| Badge | Meaning | Does it get requests? |
|---|---|---|
| *Healthy* | The provider works. | Yes |
| *Circuit open* | The provider has failed lately or its account does not work. | Only after the other targets |
| *Model disabled* | The model is turned off. | No |
| *Provider disabled* | The provider is turned off. | No |
| *Provider drained* | The provider is drained. | No |
| *No longer offered* | The provider no longer lists the model. | Yes, but they probably fail and the next target is tried |

### Where requests land, by key data residency

*Where requests land, by key data residency*, on a route, shows which targets a key can reach, depending on the key's
*Data residency*. *Key allows* is what the key allows: *Any residency*, *EU only* or *On-prem only*. *Requests land on* lists
the targets that remain, in order and with their shares. Targets that are disabled or drained are left out.

`no_eligible_provider` in the table means that a key with that limit cannot use the route now. The row *On-prem only* also
shows where requests with personal data go, for a key whose *PII policy* is *On-prem*.

### Name

*Name*, in the form for a route, is the model name that applications put in their requests. It is required, can have at most
200 characters and must be unique among the routes. Capital and small letters count as the same.

A route may have the same name as a model. Requests for the name then go to the route. That is useful when several providers
have a model with the same name, since the gateway refuses such a name with `model_ambiguous` until a route has it.

### Kind

*Kind*, in the form for a route, says what the route's models do, such as *Chat*, *Embedding* or *Speech to text*. A new
route is *Chat*. All targets must be models of this kind, and the list under *Model* shows only those. If you change the
kind, targets of another kind are emptied and must be chosen again.

### Enabled

*Enabled*, in the form for a route, is on for a new route. Turn it off to stop serving the route without deleting it.
Applications that call it then get `model_not_found`, also when a model has the same name. Routing rules that send requests
to the route skip it.

### Targets

*Targets*, in the form for a route, are the models that can answer. A route needs at least one and can have at most 100.
*Add target* adds one and *Remove* takes one away.

The gateway moves on to the next target when a provider cannot be reached, answers too slowly, is overloaded or fails, or
when it rejects its credential, has no credit or does not have the model. It does not move on when the provider says that the
request itself is wrong, or after a streamed answer has started. A target whose context window is clearly too small for the
prompt is skipped.

### Model

*Model*, for a target in the form for a route, is the model that answers. Each choice shows the model and its provider, and
"(disabled)" when the model is turned off. You can choose a disabled model, but it gets no requests until it is turned on
under [Providers & models](/providers?tab=models).

### Priority

*Priority*, for a target in the form for a route, decides the order. The lowest number is tried first, and the next number
only when all targets before it have failed or cannot be used. Enter a whole number from 0 to 1,000. The first target of a
new route has 0, and each target you add gets a higher number, so it becomes a fallback. Give two targets the same number to
share traffic between them.

### Weight

*Weight*, for a target in the form for a route, divides traffic between targets with the same priority. It is a whole number
from 1 to 1,000,000, and 1 for a new target. With weights 3 and 1, about three requests of four go to the first target. If
that target fails, the other takes over the request. The weight does nothing for a target that is alone at its priority. If
those who run Fors have set `Gateway:LoadBalancing` to `LeastLoaded`, faster and healthier targets get more than their weight
says.

An application that sends a conversation's id in the header `x-fors-session` gets the same target for the whole conversation,
as long as that target is available.

## What you can do here

On the *Routes* page you create the names applications call and decide what answers them. Every change is recorded in the
audit log.

### Create a route with a fallback

To give applications a model name that survives a provider's failure, create a route with two targets:

1. Choose *New route*.
2. Enter the *Name* that applications will use, and choose the *Kind*.
3. Under *Targets*, choose the *Model* that should normally answer. Leave its *Priority* at 0.
4. Choose *Add target* and choose the model that takes over, preferably from another provider. It gets priority 1.
5. Choose *Create route*. The route opens, with the targets under *Fallback chain*.
6. Look at *Where requests land, by key data residency*. Check that keys limited to the EU or on-prem reach a target, if they
   should be able to use the route.

Keys with *Allow all models* on can use the route at once. For other keys, add it to the models the key may use, on the
[Keys](/keys) page.

### Replace the model behind a name

To replace the model that answers, without any change in the applications, edit the route:

1. Open the route and choose *Edit route*.
2. Choose the new model under *Model* for the target.
3. Choose *Save changes*.

New requests go to the new model within seconds. To be careful, add the new model as a second target with the same *Priority*
and a low *Weight*, look at the result in [Usage](/usage), and then remove the old one. To replace a model in all routes and
rules at once, use *Replace model…* on the model under [Providers & models](/providers?tab=models).

### Share traffic between two providers

To share traffic between two providers, give their targets the same priority:

1. Open the route and choose *Edit route*.
2. Set the same *Priority* on both targets.
3. Set the *Weight* of each. The same weight gives half each.
4. Choose *Save changes*, and check the percentages under *Fallback chain*.

### Rename or delete a route

To rename a route, change its *Name*. To delete it, choose *Delete route…* in the menu beside *Edit route* and then
*Delete route*. In both cases applications that call the old name get `model_not_found`, unless a model has that name. The
applications are not told, so create a route with the new name beside the old one and let them move before you remove the
old.

Keys that list the old name under the models they may use are not changed. Add the new name to them. A route that a routing
rule uses cannot be renamed or deleted before the rule is changed.

## When something looks wrong

A request to a route that fails has an error code, and the *Routes* page shows the state of the targets now.
[Provider stability](/operations/stability) shows how the providers have failed.

### Requests to a route fail

When requests to a route fail, ask for the error code and open the route:

| Code | Look at |
|---|---|
| `model_not_found` | The name is spelled in another way, or *Enabled* is off for the route |
| `model_not_allowed` | The key: the route is not among the models it may use, or none of its providers is allowed |
| `no_eligible_provider` | *Where requests land, by key data residency*, and whether the targets are on |
| `all_providers_failed` | All targets were tried and failed. See the badges under *Fallback chain* |
| `context_length_exceeded` | The prompt is too long for every target. Add a model with a larger context window |

The notice "Requests to this route fail" on the page means that none of the targets works now. Turn one on again, or add a
model that works. The same is shown as *Route fails* under *Needs attention* on *Overview*.

### Another model than expected answers

When a route gives answers from another model than the first, a fallback has probably taken over. Look at the badges under
*Fallback chain*: a target with *Circuit open* is tried last until its provider works again. A target can also be passed over
because the key does not allow its data residency or provider, or because the prompt is too long for it.

If the targets are healthy, a routing rule may have sent the request elsewhere. The request's details under
[Usage](/usage?tab=requests) show *Routing rule* when one did.

### A route cannot be renamed or deleted

A route that a routing rule uses as target or fallback cannot be renamed or deleted. The message is "The route cannot be
deleted: it is used by the routing rule …. Change it first." with links to the rules. Open each rule, choose another model or
route there, and try again.

### The form for a route is not saved

When the form for a route is not saved, the message says why:

- "There is already a route called …." Choose another name, or change the route that has it.
- "Choose a model for target 1." The target has no model. It may have been emptied when *Kind* was changed.
- "… changed this …, after you opened it. Nothing was saved." Choose *Load the new values* and make your change again.

## Related

- [Routing rules](routing-rules.md)
- [Providers & models, Models](providers-models.md)
- [Settings, Model availability](settings-model-availability.md)
- [Needs attention items](../reference/attention.md#route-fails)
- [Providers and models](../../docs/providers-and-models.md)
- [Error codes](../../docs/errors.md)
