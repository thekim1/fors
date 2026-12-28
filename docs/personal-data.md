# Personal data (PII)

Each key has a **PII policy**. A new key made in the console starts with **On-prem**; one made through the API without a policy has **Off**.
With Off nothing is recorded, redacted or blocked, but the text is still scanned while an enabled routing rule asks about personal data
(`pii_detected`). To test detection, set the key's policy (*Keys*, edit the key) to one of:

| Policy | What happens when the gateway finds personal data in the text |
|---|---|
| Off | Nothing; no scanning. |
| Allow | Detected and recorded (category and count), sent on unchanged. Response header `x-fors-pii: detected`. |
| Redact | Values are replaced with `[PERSONNUMMER]`, `[SAMORDNINGSNUMMER]`, `[E-POST]`, `[TELEFON]` or `[IBAN]` before the request leaves the gateway. |
| Block | The request is refused with `pii_blocked`. |
| On-prem (`RerouteToOnPrem`) | The request may only go to on-prem models. |

What is searched is all text a client sends: chat messages as a string or as content parts, a message's `name`, the
request's `user` field, Responses input, Anthropic messages including plain-text and custom-content documents, the
transcription `prompt` and realtime text events. In a tool call's input and in `metadata`, field names and numbers are
searched too, whatever the field is called. File contents (images, PDFs, base64), URLs and the model's answers are not. Text
is compared in a canonical form: full-width and other non-ASCII digits count as digits, no-break spaces as spaces, Unicode
dashes and minus signs as `-`, and invisible characters (zero-width space, soft hyphen, word joiner) are ignored. A redacted
value is sent on in that form.

### Personnummer and samordningsnummer

With a PII policy on, a personnummer is never given up to avoid a false positive. The date must exist (for a
samordningsnummer: day + 60), and then:

| Written as | Found |
|---|---|
| `YYMMDD-NNNN`, `YYMMDD+NNNN`, `YYMMDD NNNN`, `YYMMDD - NNNN`, the same with `YYYYMMDD`, and `YYYYMMDDNNNN` | Always, also with a wrong check digit: people paste made-up and mistyped numbers |
| `YYMMDDNNNN`, `YYYY-MM-DD-NNNN` (also with blanks, `.` or `/`), `YYYYMMDD_NNNN`, a tab or several blanks before the last four | When the check digit is right, or a label stands before it |
| Any of these with a date that does not exist | When a label stands right before it |

A label is a word such as *personnummer*, *personnr*, *pnr*, *samordningsnummer* or *personal identity number* in the 40
characters before the number, or the name of the field that holds it. The price is that a timestamp such as
`20240315-1430` counts as a personnummer. Not found: digits spread out one by one, a number split over two messages or
content parts, and numbers with letters in them (reservnummer).

### Other personal data

- **Phone numbers**: Swedish ones with `+46`, `0046` or a leading 0. Dates, decimals, coordinates and digits inside a longer id
  do not count. Without any separator a mobile number is always found, a landline number (`090161000`) only after a word
  such as *telefon* or *ring*, because article numbers look the same.
- **Email addresses**, but not image names (`icon@2x.png`) and `git@` addresses.
- **IBANs** (mod-97 checked).

### Your own filters and exceptions

Gateway admins add their own under **Settings › Personal data** (`PUT /api/settings/personal-data`). They are gateway-wide: they
apply to every key whose PII policy is not Off, within seconds of saving, and changes are in the audit log.

**Your own filters** find something your organisation treats as personal data, such as a case number:

| Field | Example | Meaning |
|---|---|---|
| Name | `Diarienummer` | Shown in PII incidents, and to the client when a request is blocked. Do not put anything secret in it. |
| Pattern | `\bKS-\d{4}/\d{5}\b` | A regular expression, matched without regard to case. Lookarounds and back references are not supported. |
| Replaced with | `DIARIENUMMER` | What *Redact* sends on, in brackets. |
| When it matches | *Record only* | *Record only*: matches show in PII incidents and the request goes on as if nothing was found. *Follow the key's PII policy*: like the built-in kinds. |

Start a new filter with *Record only*, look at *PII incidents* for a few days, and then let it follow the policy. **Try it** on the same
page shows what is found in a text with the filters as they are on the page, saved or not; the text is neither stored nor logged.

**Never flag** lists email addresses (`info@example.se`), whole domains (`*@example.se`) and phone numbers (your switchboard, however
it is written) that do not count. Nothing else can be excepted: **a personnummer always counts**, whatever the filters and exceptions say.

Filters are searched for in all text of those keys' requests, so they must be fast. The patterns run in an engine whose time grows
only with the length of the text, and saving measures them: a pattern that is too slow is refused. Slow ones start with something
common and have a wide gap, such as `[a-z].{0,100}\d{6}`. Start with fixed text (`KS-`) or `\b`. At most 50 filters and 200 exceptions.
Should a filter ever take longer than 250 ms on a text, the whole text counts as a match rather than being let through.

Detection is a safety net, not a guarantee that no personal data reaches a provider. The values themselves are never
stored or logged, only the categories and counts (`Personnummer:2,Email:1`) and the facts below.

**PII incidents** (admin UI, *Cost & compliance > PII incidents*; `GET /api/usage/pii-incidents`) lists every request in which
personal data was found, newest first: when, which key, team and department, endpoint and model, what was found and what
the gateway did (detected and sent on, redacted, blocked, sent on-prem). Filter by period, department, team, key, category
and action; four tiles and a table show the number of requests per action and per category for the period. Each row links to the request on
the *Usage* page. Department admins and viewers see their own departments. A key with policy Off never has incidents.

### Real or a false positive?

An incident does not show the value, because showing it would mean keeping it. Each one has facts that help instead:

| Shown | What it tells |
|---|---|
| Check digit right / wrong | A real personnummer has a right one, and by chance so does one in ten other numbers. A wrong one means mistyped, made up or something else. |
| Called a personal identity number in the text | A word such as *personnummer* stood before the number, or named its field |
| Could be a date and time | No such word before it, and it reads as a time from 2015 on, such as `20240315-1430`. A child's number can look the same. |
| No such birth date | Found only because of the word before it |
| Mobile number, landline number, written as digits only | A reference or article number is often digits only |
| Shared mailbox | `info@`, `registrator@`, `noreply@` and other addresses of a function rather than a person |
| Test or internal email address | `example.com`, `.test`, `.local` |
| In tool call input or metadata | Where ids and references are common |
| A text took too long to check | All of it counted, whatever it held |

The facts are a fixed list, stored as one number in the usage record, so nothing of the text can be in them: no digits, no domain and no
area code. A request with several values has the facts of all of them. Requests from before the facts were stored show none. The sender has
the text: with the request id from the incident they can see what it was. An address or a phone number that should not count goes under
[*Never flag*](#your-own-filters-and-exceptions).

## Provider tools and storage

A provider and its region (the residency a key allows) are not the only places a request can send data. Tools the
provider runs itself (web search, file search, code interpreter, MCP servers, web fetch) pass the conversation to other
services or the open internet, and `store`, background responses and conversations keep it at the provider. Each key has
two settings for this, both off by default (Keys > edit key > Access > *Provider features*):

| Setting | Off (default) | On |
|---|---|---|
| **Allow provider tools** | Only tools the client runs (functions) are accepted; others get 400 `tool_not_allowed`. | Provider tools are sent on. |
| **Allow provider storage** | `store: true`, background responses and conversations get 400 `storage_not_allowed`; Responses API requests are sent with `store: false`. | Requests are sent as they are. |

Turn them on only for keys whose users may send their data to those services. Details:
[admin-api.md](admin-api.md#gateway-data-plane--for-the-developer-portal-snippets).
