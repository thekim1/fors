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

`POST /v1/responses` works the same way (`client.responses.create`), for models whose provider has it. Your request goes on as you wrote it. A setting that the key's or
team's request policy adds is put where this API has it, such as `reasoning.effort`, or left out when OpenAI does not have it here; `x-fors-ignored` then names it.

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

Function tools work as in the provider's own API, also when the alias points at Claude or a model on Amazon Bedrock: the gateway
[translates them](#claude-models-through-chat-completions). Send the assistant's message back as you got it, as below: some models, such as Gemini 3 and later, put
more in it than the standard fields and want that back.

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

`POST /v1/messages` serves Claude models, on Anthropic, Azure AI Foundry, Amazon Bedrock or Google Vertex AI (the last two *from 0.17.0*):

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

Your request goes on as you wrote it. Only what the key's or team's request policy adds is left out, when the model does not take it; `x-fors-ignored` then
names it. The policy's `reasoning_effort` sets Claude's effort (`output_config.effort`).

Headers of Anthropic's API: `anthropic-version`, `anthropic-beta` and `client.beta` (`?beta=true`) work when Anthropic or Azure AI Foundry serves the model.
Only betas that the gateway knows, and your key allows, are sent on ([which](admin-api.md#anthropic-betas)); `x-fors-ignored` names those left out. The answer has Anthropic's
`anthropic-ratelimit-*`, which are the limits of the organisation's account and not of your key, and `x-should-retry`, which the SDK follows.
Claude Code's session keeps a conversation on one server by itself. To run `claude -p` in CI, or the Claude Agent SDK, with a key:
[CI and agents without a person](claude-apps-gateway.md#ci-and-agents-without-a-person).

On Amazon Bedrock and Vertex AI, Claude lacks some of it: pictures and documents by address (send them in the request), the Files API, MCP servers, and tools that
Anthropic runs, except web search on Vertex AI.

## Claude models through Chat Completions

The gateway translates `/v1/chat/completions` to what the Claude model behind the alias takes, which differs between its versions. A parameter that the model does not
have is left out, and the answer's header `x-fors-ignored` names it. Only what asks for another kind of answer is refused, with 400 and its name (`param` in the
error). If the alias has a target of another provider, that one gets it, and you see an answer instead of the 400.

| Parameter | For a Claude model |
|---|---|
| `messages` | Text, pictures, PDF and text files, tool calls and their results (also with pictures). System and developer messages are put first. `name` and a picture's `detail` are ignored. Audio, video, other files and an OpenAI `file_id` are refused (`unsupported_content`) |
| `max_completion_tokens`, `max_tokens` | Translated. Claude's thinking counts too, so leave room for it. When you send neither, the limit is 16,000 tokens (4,096 up to Claude 3.5) |
| `temperature`, `top_p`, `top_k` | Up to Claude 4.6: translated. A `temperature` above 1 becomes 1, and `top_p` is left out when there is a `temperature`. From Claude 4.7: left out, as these models have no such settings |
| `stop`, `stream` | Translated |
| `stream_options` | `include_usage` works as usual |
| `tools`, `tool_choice` | Functions, with `strict`. The newest models cannot be forced to use a tool: for `required` or a named function, the gateway asks the model to use it, which is no guarantee. Other types of tools and `allowed_tools` are refused |
| `parallel_tool_calls` | `false` gives at most one call in an answer |
| `response_format` | `json_schema` is translated, and Claude always follows the schema. For `json_object`, the gateway asks the model to answer with JSON, which is no guarantee: send a schema when you can |
| `reasoning_effort` | Sets Claude's effort, at the closest level that the model has; `minimal` is `low`. `none` turns thinking off, or is `low` for a model that always thinks. Left out for models without the setting, such as Haiku 4.5 |
| `n` above 1, sound in `modalities`, `web_search_options` | Refused (`unsupported_parameter`) |
| `functions`, `function_call` | Refused: use `tools` |
| Anything else, such as `frequency_penalty`, `presence_penalty`, `logit_bias`, `logprobs`, `verbosity`, `seed` and `user` | Left out |

*Before 0.17.1*, more was refused, such as penalties and `json_object`, and Claude 4.7 and later refused a `temperature`.

The gateway reads the version from the model's name. A Claude deployment with a name of its own needs its [base model](providers-and-models.md) for this; without
one it gets every setting it has a place for.

For Claude on Amazon Bedrock and Vertex AI, a picture must be in the request (`data:image/png;base64,…`): those clouds do not fetch addresses.

Claude accepts [fewer JSON Schema features](https://platform.claude.com/docs/en/build-with-claude/structured-outputs/schema-rules)
than OpenAI: objects need `additionalProperties: false`, and `minimum`, `maximum` and `oneOf`, for example, are refused. The error
names what is wrong. For a tool, leaving out `strict` avoids it.

`finish_reason` is `length` when an answer was cut short, also when it stopped following its schema: do not parse it.
Claude's thinking is not in the answer, but its tokens are in the usage. Use `/v1/messages` to see it.

## Google and Amazon Bedrock models through Chat Completions

*From 0.17.0*

Google's models have an OpenAI-compatible API, which differs between the Gemini API and Vertex AI. For most chat models on Amazon Bedrock, such as Nova, Llama and
Mistral, the gateway translates to *Converse*, Bedrock's own API. As for Claude, a parameter that the model does not have is left out and named in `x-fors-ignored`, and
what asks for another kind of answer goes to the alias's next target or is refused with its name. Bedrock's GPT, Grok, GLM 5.3 and later, Kimi K3 and Amazon Ergo, and the open models on Vertex AI, are not in the table: they get
your request as it is.

| Parameter | Google's models | Models through Converse |
|---|---|---|
| `messages` | Text, pictures, sound and files; an OpenAI `file_id` is refused | Text, pictures (PNG, JPEG, GIF, WebP), documents (PDF, Word, Excel, CSV, HTML, Markdown, text), audio, tool calls and their results. Pictures by address, video and `file_id` are refused |
| `max_completion_tokens`, `max_tokens`, `temperature`, `top_p`, `stop`, `stream` | Yes | Yes |
| `stream_options` | `include_usage` works as usual | `include_usage` works as usual |
| `tools`, `tool_choice` | Functions. Other types of tools and `allowed_tools` are refused | Functions, with `strict`. `none` is refused once tools have been used in the conversation |
| `parallel_tool_calls: false` with tools | Gemini API; refused by Vertex AI | Refused |
| `response_format` | Yes | `json_schema`. For `json_object`, the gateway asks the model to answer with JSON, which is no guarantee |
| `reasoning_effort` | Yes; the levels differ between models | Yes. `minimal` is `low`, and `none` is left out |
| `n` | Yes | Refused above 1 |
| `modalities` | Yes | Sound is refused |
| `functions`, `function_call` | Vertex AI; refused by the Gemini API: use `tools` | Refused: use `tools` |
| `web_search_options` | Vertex AI, for a key that may use the provider's tools; refused by the Gemini API | Refused |
| `presence_penalty` | Yes | Left out |
| `frequency_penalty`, `seed` | Vertex AI; left out for the Gemini API | Left out |
| `service_tier`, `user` | Gemini API; left out for Vertex AI | Left out |
| `logprobs`, `top_logprobs`, `logit_bias`, `verbosity`, `top_k`, `metadata`, `moderation`, `prediction`, `prompt_cache_key`, `prompt_cache_options`, `prompt_cache_retention`, `safety_identifier`, `store`; other servers' `min_p`, `repetition_penalty`, `chat_template_kwargs` and `thinking` | Left out | Left out |
| `extra_body` | Google's own settings, see below | Left out |
| Anything else | The Gemini API answers for itself; Vertex AI: left out | Left out |

*Before 0.17.1*, most of what is left out here was refused. Google's models also refuse a name written like `maxTokens`: use the names above.

**Google's own settings** go in the field `extra_body`, which the OpenAI SDK for Python puts in the request like this:

```python
reply = client.chat.completions.create(
    model="fors/chat-gemini",
    messages=[{"role": "user", "content": "Summarise the case in three points."}],
    extra_body={"extra_body": {"google": {"thinking_config": {"include_thoughts": True}}}},
)
```

`google.tools` (Google's search, for example) and `google.cached_content` need the same permissions on the key as other providers' tools and storage.
A Gemini model's thinking is charged as output, although Google counts it only in `total_tokens`.

## Embeddings

```python
result = client.embeddings.create(
    model="fors/embeddings",
    input=["First paragraph", "Second paragraph"],
)
vectors = [item.embedding for item in result.data]
```

(`client` is the OpenAI client from [Chat](#chat).) Google's models and those on Amazon Bedrock (*from 0.17.0*) take `input` as text, not as tokens; LangChain's
`OpenAIEmbeddings` sends tokens unless it has `check_embedding_ctx_length=False`. A text that is too long is refused on Amazon Bedrock and Vertex AI, not cut; the Gemini API may cut it. One request to them has at most
2048 texts, as at OpenAI. For Cohere's models on
Bedrock and `gemini-embedding-001` on Vertex AI, say what the texts are for with `extra_body={"input_type": "search_query"}` when you embed a search, and `search_document` for
what is searched in.

Vectors from different models cannot be compared. If you store them, ask the administrator which model is behind the alias and to tell you before it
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
| `x-fors-ignored` | Parameters that the model does not have and that were left out, such as `frequency_penalty, temperature` (*from 0.17.1*), and Anthropic betas that were not sent on. One that changes nothing, such as `n: 1`, is not named |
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
