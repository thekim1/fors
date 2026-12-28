---
title: Settings, Personal data
kind: page
route: settings/personal-data
policy: admin
topics: [settings, personal-data]
also: [pii, gdpr, filter, regex, regular expression, pattern, redact, exception, false positive, personuppgifter, personnummer, samordningsnummer, eget filter, mönster, reguljärt uttryck, diarienummer, ärendenummer, undantag, falsklarm, falsk träff, maskera, maskning, växelnummer, funktionsbrevlåda, fel flaggas, e-postadress flaggas]
since: 0.18.0
generated: false
---

# Settings, Personal data

*Personal data*, on the *Settings* page, adds your own kinds of personal data to what the gateway looks for in requests, and
says which addresses and phone numbers it should not flag.

## What it is for

*Personal data* adapts the gateway's check for personal data to your organisation. The gateway always looks for personal
identity numbers, coordination numbers, email addresses, phone numbers and IBANs. Here you add what only you know about,
such as a case number, and take away false alarms, such as the address of your own registry.

What you set here is for the whole gateway. It says what is found, not what happens then: that is the *PII policy* of each
[key](keys.md#pii-policy), which can record, mask, block or keep the request on-prem. With the policy *Off* nothing is
recorded or stopped. Only a routing rule with the condition *Personal data* still looks, with the filters set here.

## Who sees it

*Personal data* under *Settings* is seen and changed by gateway admins only. Other roles do not have the page in their menu.
What the filters find is also seen by department admins and viewers, for their own departments, under *PII incidents*.
Changes are recorded in the audit log, with the filters and exceptions in full.

## What is on it

*Personal data* has three parts: *Your own filters*, the field *Never flag*, and *Try it*, where you test on a text. Filters
and exceptions are saved together with *Save changes*, and the gateways use them within seconds.

### Your own filters

*Your own filters*, under *Personal data*, find something your organisation treats as personal data. Each filter has a name,
a pattern, a replacement and a choice of what happens. There can be at most 50. A filter searches the text of requests, not
the contents of attached files and not the models' answers.

*Add filter* adds an empty one, and *Remove* takes one away. Neither counts until you save. After a filter is removed,
requests already recorded keep its name in *PII incidents*.

### Name

*Name*, on a filter under *Personal data*, is what the find is called in *PII incidents*. The application also sees it in
the error when a request is blocked, so put nothing secret in it. It has 1 to 30 letters, digits, spaces, hyphens or
underscores and starts with a letter. Two filters cannot have the same name, and a filter cannot have the name of a built-in
kind.

### Replaced with

*Replaced with*, on a filter under *Personal data*, is the word a key with the policy *Redact* sends on instead of what was
found. It stands in brackets: `DIARIENUMMER` is sent as `[DIARIENUMMER]`. It has 1 to 30 characters of the same kinds as the
name, and is required also when no key redacts.

### Pattern

*Pattern*, on a filter under *Personal data*, describes what to look for, as a regular expression of at most 200 characters.
It ignores the difference between upper and lower case. For example, `\bKS-\d{4}/\d{5}\b` finds `KS-2026/00123`.

Every checked request runs all the filters, so they must be fast, and the speed is measured when you save. Start the pattern
with fixed text such as `KS-`, or with `\b`, and avoid wide gaps such as `.{0,200}`. Lookaheads, lookbehinds and back
references are not allowed.

### When it matches

*When it matches*, on a filter under *Personal data*, decides what a find leads to.

| Choice | What happens |
|---|---|
| *Record only* | The find is shown in *PII incidents*, and the request goes on as if nothing was found. This is the choice for a new filter. |
| *Follow the key’s PII policy* | The find counts like the built-in kinds: the key's policy records, masks, blocks or reroutes. |

If a request also holds something that does follow the policy, the policy applies to the request.

### Never flag

*Never flag*, under *Personal data*, lists email addresses and phone numbers that should not count as personal data. Write
one per line, at most 200:

- an email address, such as `info@example.se`
- a whole domain, such as `*@example.se`. Addresses in a subdomain need a line of their own.
- a Swedish phone number, such as your switchboard's. It counts however it is written, with `+46` or with a leading 0.

Nothing else can be excepted. A personal identity number, a coordination number or an IBAN always counts, and so does
anything one of your own filters finds.

### Text

*Text*, under *Try it* in *Personal data*, is where you paste an example to test, at most 20,000 characters. *Test* shows
what is found, which finds are only recorded, and what a key that redacts would send on. It uses the filters and exceptions
as they are on the page, saved or not. The text is neither stored nor logged, but use made-up data all the same.

## What you can do here

Under *Personal data* you can add filters, stop false alarms and test both before they reach any request.

### Add a filter for a case number

To make the gateway look for something of your own, such as a case number:

1. Open [Personal data](/settings/personal-data) and choose *Add filter*.
2. Enter a *Name*, what it is *Replaced with*, and the *Pattern*. Leave *When it matches* on *Record only*.
3. Paste an example under *Try it* and choose *Test*. Try also a text that should not match.
4. Choose *Save changes*.
5. Look at *PII incidents* for a few days. When the filter finds the right things, change *When it matches* to
   *Follow the key’s PII policy* and save again.

From step 5 requests can be masked, blocked or kept on-prem because of the filter. Tell those who run the applications
first.

### Stop flagging your own addresses and numbers

To stop the gateway from flagging a shared mailbox or your switchboard:

1. Write the address, the domain or the number on a line of its own under *Never flag*.
2. Paste a text with it under *Try it* and choose *Test*. "Nothing found." means that it no longer counts.
3. Choose *Save changes*.

Except single addresses rather than the whole domain if people's own addresses are in it: those are personal data.

## When something looks wrong

Test first when *Personal data* does not do what you expect: paste the text under *Try it*. That shows whether the filter or
the key is the reason.

### A filter finds nothing

If a filter finds nothing in real requests but works under *Try it*, check that it is saved and that the key's *PII policy*
is not *Off*. Text inside attached files is not read. If it does not work under *Try it* either, the pattern is wrong: test
a shorter piece of it at a time.

### A filter finds something but the request goes through

If a filter's finds are shown in *PII incidents* but the requests are not blocked or masked, look at *When it matches*. With
*Record only* nothing else happens. If it follows the policy, look at the key: with the policy *Allow* the request is also
sent on.

### Requests are suddenly blocked

If an application starts to get `pii_blocked`, the error message names what was found. If that is one of your own filters,
it is too wide or was recently changed to follow the policy. Set *When it matches* to *Record only* and save. The requests
go through again within seconds, and you can then correct the pattern.

A key with the policy *On-prem* does not block ordinary requests, but they fail with `no_eligible_provider`
if no on-prem model can take them. A filter that is too wide can cause that too.

### The filter cannot be saved

If a filter is refused, the message stands at its field, and nothing is saved until all fields are right:

- "Use 1 to 30 letters, digits, spaces, hyphens or underscores, starting with a letter.": change *Name* or *Replaced with*.
- "The pattern matches empty text, so it would match everywhere.": at least one part of the pattern must be required, so not
  every part can be followed by `*` or `?`.
- "Invalid pattern:" and an explanation: the regular expression is not written correctly.
- "The pattern uses something the gateway does not allow because it can be slow": take away lookaheads, lookbehinds, back
  references or very large repetitions.
- "Together the filters are too slow for every request to run, and this one takes the most time.": start the pattern with
  fixed text, or remove a filter you do not need.

### An exception is refused

If a line under *Never flag* is refused with "is not an email address, \*@domain or a Swedish phone number. Nothing else can
be excepted.", the line holds something else, such as a foreign phone number, a name or several values. Write one value per
line.

### Someone else changed the filters

"Someone changed this, after you opened it. Nothing was saved." means that another gateway admin saved *Personal data* while
you had it open. *Load the new values* replaces what you entered, so copy long patterns first. Then make your change again.

## Related

- [PII incidents](pii-incidents.md)
- [PII policy on a key](keys.md#pii-policy)
- [Personal data in the documentation](../../docs/personal-data.md)
- [Your own filters and exceptions](../../docs/personal-data.md#your-own-filters-and-exceptions)
- [Error codes](../../docs/errors.md)
