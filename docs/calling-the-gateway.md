# Call the gateway

For application developers. Fors speaks the OpenAI and Anthropic APIs, so you keep the SDK you have and change two
things: the **address** and the **key**.

## What you need

- **A key** (`fors-sk-…`) from your team's administrator. Keep it in an environment variable or a secret store, never in
  code, and only on a server: a key in a browser or a mobile app is public.
- **The gateway's address.** The admin console's **Catalogue** shows it.
- **A model name.** Ask for an alias such as `fors/chat-standard` instead of a vendor's model, and the administrator can
  change the model behind it without you noticing. The Catalogue and `GET /v1/models` list what your key may use.

**The address differs between the SDKs.** The Anthropic SDK adds `/v1` itself:

| SDK | Base URL | Key |
|---|---|---|
| OpenAI | `https://llm.example.se/v1` | `Authorization: Bearer` |
| Anthropic | `https://llm.example.se` (**without** `/v1`) | `x-api-key` |

With `/v1` in it, the Anthropic SDK calls `/v1/v1/messages` and gets a 404. Both SDKs send the key the right way when you
give it as their API key.

## Chat

Python, with the OpenAI SDK:

```python
import os
from openai import OpenAI

client = OpenAI(base_url="https://llm.example.se/v1", api_key=os.environ["FORS_API_KEY"])

reply = client.chat.completions.create(
    model="fors/chat-standard",
    messages=[{"role": "user", "content": "Summarise the case in three points."}],
)
print(reply.choices[0].message.content)
```

Node.js:

```js
import OpenAI from "openai";

const client = new OpenAI({ baseURL: "https://llm.example.se/v1", apiKey: process.env.FORS_API_KEY });

const reply = await client.chat.completions.create({
  model: "fors/chat-standard",
  messages: [{ role: "user", content: "Summarise the case in three points." }],
});
console.log(reply.choices[0].message.content);
```

.NET:

```csharp
using OpenAI;
using System.ClientModel;

var client = new OpenAIClient(
    new ApiKeyCredential(Environment.GetEnvironmentVariable("FORS_API_KEY")!),
    new OpenAIClientOptions { Endpoint = new Uri("https://llm.example.se/v1") });

var reply = await client.GetChatClient("fors/chat-standard")
    .CompleteChatAsync("Summarise the case in three points.");
Console.WriteLine(reply.Value.Content[0].Text);
```

`POST /v1/responses` works the same way (`client.responses.create`), for models whose provider has it.

## Streaming

Ask for a stream as usual. `include_usage` adds a last chunk with the token counts, and its `choices` is empty, so check
for that:

```python
stream = client.chat.completions.create(
    model="fors/chat-standard",
    messages=[{"role": "user", "content": "Write a short welcome text."}],
    stream=True,
    stream_options={"include_usage": True},
)
for chunk in stream:
    if chunk.choices and chunk.choices[0].delta.content:
        print(chunk.choices[0].delta.content, end="", flush=True)
    if chunk.usage:
        print(f"\n{chunk.usage.total_tokens} tokens")
```

The gateway falls back to another provider only before the answer starts, which is when the provider sends the first event
(*from 0.16.0*; an error in that event is answered as an HTTP error, not as a stream). A stream that breaks in the middle ends with an
error, and your application decides whether to ask again. A proxy in front of the gateway must not buffer the answer
([Reverse proxy and PKI](runbook.md#reverse-proxy-and-pki)).

## Tools

Function tools work as in the provider's own API, also when the alias points at Claude: the gateway
[translates them](#claude-models-through-chat-completions).

```python
import json

tools = [{
    "type": "function",
    "function": {
        "name": "find_case",
        "description": "Find a case by its number",
        "parameters": {
            "type": "object",
            "properties": {"number": {"type": "string"}},
            "required": ["number"],
        },
    },
}]
messages = [{"role": "user", "content": "What is the status of case 2026-114?"}]

reply = client.chat.completions.create(model="fors/chat-standard", messages=messages, tools=tools)
message = reply.choices[0].message

if message.tool_calls:
    messages.append(message)
    for call in message.tool_calls:
        arguments = json.loads(call.function.arguments)
        result = {"number": arguments["number"], "status": "open"}   # your own lookup
        messages.append({"role": "tool", "tool_call_id": call.id, "content": json.dumps(result)})
    reply = client.chat.completions.create(model="fors/chat-standard", messages=messages, tools=tools)

print(reply.choices[0].message.content)
```

Tools that the provider runs itself, such as web search, send the conversation to other services. A key refuses them
with `tool_not_allowed` unless an administrator has allowed them.

## Anthropic SDK

`POST /v1/messages` serves Claude models, on Anthropic or Azure AI Foundry:

```python
import os
from anthropic import Anthropic

client = Anthropic(base_url="https://llm.example.se", api_key=os.environ["FORS_API_KEY"])   # no /v1

message = client.messages.create(
    model="fors/chat-advanced",
    max_tokens=1024,
    messages=[{"role": "user", "content": "Summarise the case in three points."}],
)
print(message.content[0].text)
```

You need it only for what the Messages API has and Chat Completions does not. For plain chat, Claude answers the OpenAI
SDK too.

## Claude models through Chat Completions

The gateway translates `/v1/chat/completions` for Claude models. A parameter is translated, refused with 400 and its name
(`param` in the error), or ignored because the answer is as good without it. If the alias has a target of another provider,
that one gets what Claude cannot take, and you see an answer instead of the 400.

| Parameter | For a Claude model |
|---|---|
| `messages` | Text, pictures, PDF and text files, tool calls and their results (also with pictures). System and developer messages are put first. `name` and a picture's `detail` are ignored. Audio, video, other files and an OpenAI `file_id` are refused (`unsupported_content`) |
| `max_completion_tokens`, `max_tokens` | Translated; 4,096 when you send neither |
| `temperature`, `top_p`, `top_k`, `stop`, `stream` | Translated. Claude's `temperature` ends at 1, and newer models refuse these three sampling parameters |
| `stream_options` | `include_usage` works as usual |
| `tools`, `tool_choice` | Functions, with `strict`. Newer models refuse `required` and a named function in `tool_choice`. Other types of tools and `allowed_tools` are refused |
| `parallel_tool_calls` | `false` gives at most one call in an answer |
| `response_format` | `json_schema` is translated, and Claude always follows the schema. `json_object` is refused: send a schema |
| `reasoning_effort` | `low` to `max` set Claude's effort, `minimal` is `low`, and `none` turns thinking off. Models without the setting refuse it, and models that always think refuse `none` |
| `n`, `frequency_penalty`, `presence_penalty`, `logit_bias`, `logprobs`, `top_logprobs`, `modalities`, `verbosity` | Refused (`unsupported_parameter`), except with the value they have when left out, such as `n: 1` |
| `metadata`, `prediction`, `prompt_cache_key`, `prompt_cache_retention`, `safety_identifier`, `seed`, `service_tier`, `store`, `user` | Ignored by the translation |
| `functions`, `function_call` | Refused: use `tools` |
| Anything else | Refused (`unsupported_parameter`) |

Claude accepts [fewer JSON Schema features](https://platform.claude.com/docs/en/build-with-claude/structured-outputs/schema-rules)
than OpenAI: objects need `additionalProperties: false`, and `minimum`, `maximum` and `oneOf`, for example, are refused. The error
names what is wrong. For a tool, leaving out `strict` avoids it.

`finish_reason` is `length` when an answer was cut short, also when it stopped following its schema: do not parse it.
Claude's thinking is not in the answer, but its tokens are in the usage. Use `/v1/messages` to see it.

## Embeddings

```python
result = client.embeddings.create(
    model="fors/embeddings",
    input=["First paragraph", "Second paragraph"],
)
vectors = [item.embedding for item in result.data]
```

(`client` is the OpenAI client from [Chat](#chat).) Vectors from different models cannot be compared. If you store them, ask the administrator which model is behind the alias and to tell you before it
changes.

## Which models can I use?

```bash
curl https://llm.example.se/v1/models -H "Authorization: Bearer $FORS_API_KEY"
```

Each entry has a `fors` object with its kind, where it runs, its context window, what it can do and its price.

## Headers

**On the answer:**

| Header | Tells you |
|---|---|
| `x-request-id` | The request's id. Log it, and give it to the administrator when something fails |
| `x-fors-provider`, `x-fors-model` | Who answered |
| `x-fors-residency` | Where it ran: `OnPrem`, `Eu` or `External` |
| `x-fors-fallbacks` | How many providers were tried before the one that answered |
| `x-fors-rule` | The [routing rules](routing-rules.md) that applied |
| `x-fors-cost-usd` | The cost in USD, on complete answers (for streams, see below) |
| `x-fors-budget-remaining-usd` | What is left of the tightest budget |
| `x-fors-pii`, `x-fors-guard` | That [personal data](personal-data.md) was found, or that the [content guard](content-guard.md) flagged something |
| `x-ratelimit-limit-requests`, `x-ratelimit-remaining-requests` | The key's requests per minute, and how many are left |

**On your request,** all optional:

| Header | Does |
|---|---|
| `x-fors-max-residency: OnPrem` | The request may not leave that level (`OnPrem`, `Eu` or `External`), whatever the key allows |
| `x-fors-session: <id>` | Keeps a conversation on one server, so its prompt cache is reused |
| `x-fors-stream-cost: 1` | A stream ends with the comment `: fors-cost-usd=…` |
| `x-fors-run-id`, `x-fors-step` | Your own ids, stored with the usage, to follow a job's cost. Never put personal data in them |

In the OpenAI SDK for Python, send them with `extra_headers={"x-fors-max-residency": "OnPrem"}`, and read the answer's
with `client.chat.completions.with_raw_response.create(...)`.

## Errors and retries

Errors have the SDK's own shape and a stable `code`; [Error codes](errors.md) says what each means and what to do. Retry
429, 502, 503 and 504, with a growing wait, and follow `Retry-After` when it is there. The OpenAI and Anthropic SDKs do
this. Do not retry other 4xx answers: the same request gets the same answer.

## More

- [Attached files](attached-files.md), [speech to text](speech-to-text.md), [image generation](image-generation.md) and
  [live audio](live-audio.md).
- Every endpoint and field: the gateway serves an API reference at `/scalar` and its OpenAPI document at
  `/openapi/v1.json`, unless the administrator has turned them off. Details of the gateway's behaviour:
  [Admin API, data plane](admin-api.md#gateway-data-plane--for-the-developer-portal-snippets).
