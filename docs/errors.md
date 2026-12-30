# Error codes

Every refused or failed request has a stable `code`. Use the code in your application, not the message, which can change.

```json
{
  "error": {
    "message": "The API key may not use the model 'gpt-5-mini'.",
    "type": "permission_error",
    "code": "model_not_allowed",
    "param": null,
    "request_id": "0HN…"
  }
}
```

`/v1/messages` answers in Anthropic's shape instead: `{"type": "error", "error": {"type", "message", "code"}, "request_id"}`.

To investigate one, an administrator finds the request by its id under **Usage** › *Requests and costs*.

## Key

| Code | Status | Meaning | Do this |
|---|---|---|---|
| `invalid_api_key` | 401 | The key is missing or unknown | Check that the application really sends the key |
| `key_expired` | 401 | The key has passed its expiry date | Ask the administrator to rotate it |
| `key_revoked` | 401 | The key was revoked, or its grace period after a rotation ended | Use the replacement, or ask for a new key |
| `key_disabled` | 403 | The key, its team, department or integration is turned off | Ask the administrator |
| `address_not_allowed` | 403 | The key may not be used from this [address](client-addresses.md) | Ask for the address to be added. Behind a proxy, the proxy must be trusted |
| `integration_only` | 403 | The key belongs to an [integration](integrations.md) and works only through it | Use a key of your own |
| `delegation_not_allowed` | 403 | `x-fors-on-behalf-of` names a key this integration may not use | Check the key's id and its integration |

For a request made through an integration, `key_expired` and `key_revoked` about the assigned key are 403.

## Request

| Code | Status | Meaning | Do this |
|---|---|---|---|
| `invalid_request` | 400 | The body, a header or a field is not valid for this endpoint | Read the message: it names the field |
| `unsupported_media_type` | 415 | Wrong `Content-Type` | JSON, or `multipart/form-data` for uploads |
| `request_too_large` | 413 | The body is larger than the gateway accepts | Send less or compress it ([limits](attached-files.md)) |
| `context_length_exceeded` | 400 | The input is longer than the model's context window | Shorten it, or use a model with a larger window |
| `unsupported_content` | 400 | The model was sent a message or part it cannot take, such as audio to a Claude model. `param` says which | Remove the part, or use another model |
| `unsupported_parameter` | 400 | The model has no counterpart for a parameter that asks for another kind of answer, such as `n: 2` for a [Claude model](calling-the-gateway.md#claude-models-through-chat-completions), or one of [Google's or Amazon Bedrock's](calling-the-gateway.md#google-and-amazon-bedrock-models-through-chat-completions) | Leave out the one in `param`, or use another model |

A request can be refused before its body has been read (429, 413, 503). The gateway then closes the connection, and a client that is still
sending a large body may see a reset connection instead of the answer. Treat that as the refusal it is, and wait before you try again.

## Model

| Code | Status | Meaning | Do this |
|---|---|---|---|
| `model_not_found` | 404 | No alias or model has this name | See `GET /v1/models` |
| `model_ambiguous` | 400 | Several providers have a model with this name | Use `provider/model`, or an alias |
| `model_not_allowed` | 403 | The key may not use this model, or any provider that has it | Ask for the model to be added to the key |

## Limits and budget

| Code | Status | Meaning | Do this |
|---|---|---|---|
| `rate_limited` | 429 | Too many requests or tokens per minute, or too many at once | Wait as long as `Retry-After` says, then retry |
| `budget_exceeded` | 402 | A key, team or department budget has run out | Wait for the next period, or ask for a larger budget. Do not retry |

## Policy

| Code | Status | Meaning | Do this |
|---|---|---|---|
| `pii_blocked` | 400 | [Personal data](personal-data.md) was found and the key does not allow it | Remove it from the request |
| `content_blocked` | 400, 502 | The [content guard](content-guard.md) refused the request (400) or withheld the answer (502) | Change the request. Do not retry it as it is |
| `content_guard_unavailable` | 503 | The guard cannot be reached, and the key's requests must be checked | Retry later |
| `attachment_not_allowed` | 400 | The key does not allow this kind of [file](attached-files.md) | Send the request without it |
| `tool_not_allowed` | 400 | The request uses a tool the provider runs itself, such as web search | Use function tools, or ask for the setting |
| `storage_not_allowed` | 400 | The request asks the provider to keep the conversation | Leave the field out, or ask for the setting |
| `max_residency_not_met` | 403 | No provider for the model is within the request's `x-fors-max-residency` | Use another model. Raise the level only if the data allows it |

## Provider

| Code | Status | Meaning | Do this |
|---|---|---|---|
| `no_eligible_provider` | 503 | No provider is available for this key, residency and model right now | Retry later. If it stays, the administrator checks the route |
| `all_providers_failed` | 502, 504 | Every provider failed (502) or timed out (504) | Retry later |
| `provider_rejected` | the provider's | The provider refused the request without a readable reason | Check the parameters |
| `service_unavailable` | 503 | The gateway cannot reach its database or Redis, so it cannot check the key or its budget; or it is busy with other large requests (the message says which). Nothing is charged | Retry after the seconds in `Retry-After` |
| `internal_error` | 500 | An unexpected failure in the gateway. Nothing is charged unless a provider had already answered | Retry, and report the `request_id` if it stays |

A provider's own refusal of a request comes back with the provider's status, message and code.

## Live audio

During a [live audio](live-audio.md) session:

| Code | Status | Meaning | Do this |
|---|---|---|---|
| `session_time_limit` | 400 | The session reached its longest time | Connect again |
| `gateway_shutting_down` | 503 | The gateway is restarting | Connect again |
| `provider_disconnected` | 502 | The connection to the provider was lost | Connect again |
