---
title: Routing rules
kind: page
route: routing-rules
policy: admin
topics: [routing-rules]
also: [rule, condition, redirect, chain, owner, template, dry run, regel, regler, dirigeringsregel, dirigeringsregler, routingregel, villkor, omdirigera, styra anrop, mall, ägare, regel utan ägare, testa regel, testa anrop, regeln fungerar inte, regeln slår inte till, fel modell svarar, billigare modell, personuppgifter till lokal modell]
since: 0.18.0
generated: false
---

# Routing rules

The *Routing rules* page lists the rules that send some requests to another model than the one they ask for. Here you write a
rule, test it, turn it on and decide the order rules are checked in.

## What it is for

The *Routing rules* page is for sending requests to different models depending on what they look like. A rule says when it
applies, its condition, and where the request then goes. For example:

- Chats with personal data go to a model in your own data centre.
- Requests go to a cheaper model when a budget is nearly used up.
- Long prompts go to a model with a large context window.
- An old model name is translated to a new one.

The application asks for the same model as before and does not need to change. The first rule that matches decides, and no
other is then checked. If no rule matches, the request goes to the model it asked for.

A rule never gives a key more than the key allows. The key's data residency, providers and *PII policy* still apply to the
models the rule chooses. The key's list of allowed models is different: it is compared with the model the application asks
for, so a rule can send the request to a model that is not on the list.

## Who sees it

Only a *Gateway admin* can open the *Routing rules* page and change rules, since rules move traffic and costs. Other roles do
not have it in the menu. A *Department admin* who deletes a team may still be asked what should happen to the team's rules.
See [Rules without an owner](#rules-without-an-owner).

## What is on it

The *Routing rules* page has the list of rules to the left and the chosen rule to the right. On a small screen it shows the
list first, and a rule opens as a page of its own. *New rule* and *Edit* open the form, and *Test a request* tries the rules
without sending anything. Every change reaches the gateways within seconds.

### The list of rules

The list on the *Routing rules* page shows the rules in the order the gateway checks them: *Key rules*, *Team rules*,
*Department rules* and last *Global rules*. A request is only checked against the rules for its own key, team and department,
and the global ones.

Under each title is a line with where the rule sends requests and who it applies to, and one or more of these:

| Text | Meaning |
|---|---|
| *Template* | An example rule that came with Fors. |
| *Chain* | After this rule, the rules are checked again. |
| *Off* | The rule is not used. |
| *Needs an owner* | The key, team or department it was for is gone. |
| *Ignored: invalid* | The gateway does not use the rule until it is fixed. |
| *A model does not work* | One of its models is off or unavailable. The others are used. |
| *Requests fail* | None of its models works, so every request it matches fails. |

The switch turns a rule on or off at once. The buttons above the list show only the rules for one scope, or those that need
an owner.

### Order

*Order*, on a rule, shows its place among the rules of the same scope. The arrows *Check earlier* and *Check later* move it
one step. The first matching rule wins, so a rule with a narrow condition should come before a wide one. A new rule is placed
last in its scope. Rules of a more specific scope always come first: a key's rule is checked before a team's, whatever the
order says.

### Rules without an owner

A rule for a key, team or department needs an owner that exists. When a team or department is deleted under
[Organisation](/organisation), it is removed from the rules it shares with others. If it is the only owner of a rule, a
question opens: *Deactivate them (recommended)* keeps the rules, switched off, and *Delete them* removes them for good.

The *Routing rules* page then says how many rules need a new owner, and *Show* lists them. Such a rule never applies and
cannot be turned on until it has a new owner. Its condition, models and order are kept.

### Templates

A template is an example rule that comes with Fors, marked *Template* and switched off. There are four, all global: personal
data to a local model, a header that chooses the local model, long prompts to a model with a large context window, and a
cheaper model when a budget is nearly used.

They send to the names `local`, `long-context` and `cheap`, and cannot be turned on before a route or model with that name
exists. A template that is edited or turned on becomes an ordinary rule. *New rule from template* makes a new rule and leaves
the template as it is. A deleted template does not come back.

### Start from a template

*Start from a template*, in the form for a new rule, fills in the title, description, condition, models and *Chain* of a
template. What you had written in those fields is replaced. The field is there only when a template is left. Change the
title: two global rules cannot have the same.

### Title

*Title*, in the form for a rule, is the rule's name in lists, in the audit log and on the requests it has sent on. It is
required and can have at most 200 characters. It must be unique among global rules, and among the rules of one scope that
share a key, team or department. *Short description* is optional and is shown under the title in the list.

### Enabled

*Enabled*, in the form for a rule, says whether the rule is used. A new rule is off, so that you can test it first. A rule
can only be on when its owners exist, and its models too. When it is on, it applies to live requests as soon as it is saved.
If you give new owners to a rule that had lost its owner, *Enabled* turns on by itself.

The form warns when a rule is on, global and without a condition, because it then changes every request.

### Applies to

*Applies to*, in the form for a rule, says whose requests the rule is for:

| Choice | The rule applies to |
|---|---|
| *Global* | Every request. This is the choice for a new rule. |
| *Department* | Every key in the chosen departments. |
| *Team* | Every key in the chosen teams. |
| *Key* | The chosen keys, and the keys that replace them when they are rotated. |

For all but *Global*, tick one or more owners in the list, at most 1,000. The rule is shared, so a change applies to all of
them. If you switch scope, the ticked owners are cleared and the rule is placed last in the new scope.

### Condition

*Condition*, in the form for a rule, says which requests the rule matches. No condition means every request in its scope.
*Build* makes the condition from rows with a field, a comparison and a value, and *Add condition* adds a row. All rows must
be true.

| Field | What it holds |
|---|---|
| *Model asked for* | The model name in the request |
| *Prompt size (tokens)* | The estimated size of the prompt |
| *Personal data* | Whether the gateway found personal data, also when the key's *PII policy* is *Off* |
| *Header* | A header that the application sends |
| *Budget used (%)* | How much is used of the budget nearest its limit: the key's, the team's or the department's |
| *Token limit used (%)* | How much is used of the key's *Tokens per minute* |
| *Endpoint* | The kind of call, such as chat completions or embeddings |
| *Key name*, *Team name*, *Department name* | The names as they are in the console |

Text is compared exactly, capital and small letters too. The name of a header is not. A value that does not exist never
matches, not even with *is not*: a header that was not sent, or *Budget used (%)* when no budget applies. A rule can never
see the text of the prompt.

### Write as code

*Write as code*, under *Condition* in the form for a rule, shows the same condition as text. Use it for what rows cannot say:
`||` for "or", lists, and the request's parameters. For example:

```text
model in ["gpt-4", "gpt-4-turbo"] || params["max_tokens"] > 8000
```

The text is checked as you type, and a problem is shown with its place in the text. *Variables and examples* lists what can
be used. A condition can have at most 2,000 characters. A condition that rows cannot show always opens as code, and *Build*
is then greyed out. [Condition language](../../docs/routing-rules.md#condition-language) describes it all.

### Send to

*Send to*, in the form for a rule, is where matching requests go. Enter a route or a model under *Model or route*. The field
suggests those that exist. A rule needs at least one target and can have at most 20.

With several targets, *Weight* divides the traffic: a whole number from 1 to 1,000,000, with the share shown below it. The
others take over if the chosen one fails. A route brings its own fallback chain, which is tried before the next target.

A rule that is off may name a model that does not exist yet. A name that several providers share does not count as existing:
write `provider/model`, or use a route.

### Fallbacks

*Fallbacks*, in the form for a rule, are routes or models tried in order after all targets have failed. They are optional, at
most 20, and the arrows change the order. All must exist before the rule is turned on.

The gateway never goes back to the model the application asked for by itself. If that is what you want, add that model as the
last fallback.

### Chain

*Chain*, in the form for a rule, is off for a new rule. When it is on, the new model name goes through the rules once more,
and a later match decides. Use it to translate an old name, such as `gpt-4`, before other rules look at it. Each rule is
applied at most once to a request, and the chain stops after 8 rules. A chained rule may send to a name that is not a model
or route, if another rule handles that name.

## What you can do here

On the *Routing rules* page you write rules, test them and turn them on. Every change is recorded in the audit log.

### Create a rule

To send some requests to another model, create a rule, test it and then turn it on:

1. Choose *New rule*, and a template under *Start from a template* if one is close to what you want.
2. Enter a *Title* that says what the rule does.
3. Choose who it is for under *Applies to*, and tick the owners.
4. Build the *Condition*. Without one, the rule matches every request in its scope.
5. Under *Send to*, enter the model or route. Add *Fallbacks* if another model may answer when it fails.
6. Choose *Test*, fill in a request that should match, and choose *Run test*. Try one that should not match too.
7. Choose *Create rule*. The rule is saved, switched off, and is last in its scope.
8. Check its place under *Order*, and move it with *Check earlier* if a wider rule comes before it.
9. Choose *Enable*.

The rule applies within seconds. [Usage](/usage?tab=requests) then shows *Routing rule* in the details of each request it has
sent on.

### Send personal data to an on-prem model

To make sure that chats with personal data are answered on-prem, use a rule without fallbacks:

1. Check under [Routes](/routes) that there is a route with only on-prem models. The template expects the name `local`.
2. Open the template "Personal data to a local model" and choose *Edit*. Change the target if your route has another name.
3. The template matches chat completions only. If applications also use Responses or Anthropic messages, add those endpoints
   with *Write as code*: `pii_detected && endpoint in ["chat_completions", "responses", "anthropic_messages"]`. The provider
   of the on-prem model must offer them too.
4. Leave *Fallbacks* empty. If the on-prem model is down, the request then fails instead of going elsewhere.
5. Choose *Save changes*. Check that the rule is first under *Order*, since an earlier match would win. Rules for keys, teams
   and departments are checked before it.
6. Choose *Enable*, and try it with *Test a request* and *Personal data found* under *Usage values*.

For single keys, the key's *PII policy* *On-prem* does the same without a rule. Finding personal data is a safety net and not
a guarantee: see [Personal data](../../docs/personal-data.md).

### Test a request against the rules

To find out which rule a request meets, test it. Nothing is sent to a model and nothing is saved:

1. Choose *Test a request*.
2. Enter the model the application asks for. *Endpoint* is chat completions from the start.
3. Choose the application's *Key*, which fills in its team and department.
4. Under *Headers and request parameters* and *Usage values*, fill in what the rules ask about. The rules know only what you
   fill in.
5. Choose *Run test*.

The answer names the rule that applies and the models that would be tried, in order. *Rules checked* shows every comparison
as true, false or "could not be evaluated (a value is missing)". With several targets, the order is drawn by weight each time
and can differ between two tests.

The test uses only rules that are on. It does not check whether the key may use the models or whether the providers work.

### Give a rule a new owner

To move a rule to other keys, teams or departments, or to give a rule without an owner a new one:

1. Open the rule. Choose *Assign a new owner*, or *Change owners* in the menu beside *Edit*. For a global rule the choice is
   *Change scope*.
2. Choose the scope under *Applies to*, and tick the owners.
3. Turn off *Enable the rule* if the rule should stay off. It is on from the start, also for a rule that was off.
4. Choose *Assign*.

The condition and the models are kept. If you changed the scope, check the rule's place under *Order* afterwards.

### Turn off or delete a rule

To stop a rule for a time, use its switch in the list or choose *Disable*. Everything is kept. To remove it for good, choose
*Delete…* in the menu beside *Edit* and then *Delete rule*. Requests it matched then go to the next rule that matches, or to
the model they asked for. An application that used a name only the rule knew gets `model_not_found`.

## When something looks wrong

Most problems with routing rules are found with *Test a request*, which shows every rule that was checked and why it did not
match.

### A rule does not apply

When a rule does not apply although it should, go through these in order:

- The rule is off, or the list says *Needs an owner* or *Ignored: invalid*.
- Another rule matches first. *Rules checked* in the test stops at the rule that won. Move your rule with *Check earlier*, or
  make the other's condition narrower.
- The rule is for another key, team or department.
- A value is missing. The test says "could not be evaluated (a value is missing)", for example for a header that the
  application does not send.
- Text differs in capital and small letters.
- The request was refused before the rules, for example with `rate_limited`, `pii_blocked` or `model_not_allowed`.

### A rule cannot be turned on

When a rule cannot be turned on, the switch stays off and the reason is shown above the list, after "The rule cannot be
activated."

- "Unknown model or alias: …" The model or route does not exist, or several providers have a model with that name. Create a
  route with the name under [Routes](/routes), or edit the rule.
- "Unknown fallback model or alias: …" The same, for a fallback.
- *Enable* is greyed out and the text is "Can’t enable a rule without an owner. Change its owner first." Choose
  *Assign a new owner*.

In the dialog *Change owners*, the only message may be "Check the highlighted fields." although nothing is highlighted. Often
a model in the rule does not exist. Turn off *Enable the rule*, choose *Assign*, and then turn the rule on from the list,
where the reason is shown.

### Requests a rule matches fail

When requests that a rule matches fail with `no_eligible_provider`, none of the rule's models can take them. The request does
not go back to the model it asked for. Open the rule and look for the notice "Requests this rule matches fail" or "Some of
its models do not work now", which names the models and why.

If the models work, the key usually does not allow them. Compare the key's *Data residency*, providers and *PII policy* with
where the models are, on the [Keys](/keys) page. A model of the wrong kind, such as an embedding model for a chat, gives the
same code.

With `all_providers_failed`, the models were tried and failed. See [Provider stability](/operations/stability).

### An application gets another model than it asked for

When an application gets answers from another model than it asked for, look at the request's details under
[Usage](/usage?tab=requests). *Routing rule* names the rule that sent it on. The application sees the same in the answer's
header `x-fors-rule`, which holds the rule's id. If no rule is named, the route itself has usually used another of its
targets. See [Routes](routes.md#when-something-looks-wrong).

### The gateway ignores a rule

The notice "The gateway ignores this rule until it is fixed" means that a rule that is on is not valid. The requests are
handled as if it did not exist. The notice lists the problems. Choose *Edit*, fix them and save, or turn the rule off. The
rule is also shown as *Routing rule ignored* under *Needs attention* on *Overview*.

## Related

- [Routes](routes.md)
- [Keys](keys.md)
- [Organisation](organisation.md)
- [Needs attention items](../reference/attention.md#routing-rule-fails)
- [Routing rules in depth](../../docs/routing-rules.md)
- [Personal data](../../docs/personal-data.md)
- [Error codes](../../docs/errors.md)
