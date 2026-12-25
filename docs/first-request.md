# Your first model, key and request

You have signed in to a new installation and its admin console is empty. This page takes you to a first answer: a
team that owns the cost, a provider, a model with a price, a route, a key and one request.

You need the role `gateway-admin` ([Identity provider and roles](identity-and-roles.md)), and either an API key from a
provider or the address of a model server of your own.

## Set it up

1. **Department and team.** Under **Organisation**, choose **New department** and enter its name and cost center. Then
   choose **Add team** on it. Every key belongs to a team, and the team's department pays for its requests.

2. **Provider.** Under **Providers & models**, choose **New provider** and enter its **Type**, **Base URL** and **Credential** (the
   provider's own API key), and its **Residency** (on-prem, EU or external). Residency is what keeps a request inside the
   building or the EU, so set it to where the data is really processed.

   | Provider | Type | Base URL |
   |---|---|---|
   | OpenAI | OpenAI | `https://api.openai.com/v1` |
   | Anthropic | Anthropic | `https://api.anthropic.com/v1` |
   | Azure AI Foundry | Azure AI Foundry | the project endpoint from the Foundry portal |
   | Amazon Bedrock (*from 0.17.0*) | Amazon Bedrock | filled in from the AWS region ([credential and residency](providers-and-models.md#amazon-bedrock)) |
   | Google, for organisations (*from 0.17.0*) | Google Vertex AI | filled in from the project and location ([setup](providers-and-models.md#google-vertex-ai-or-the-gemini-api)) |
   | Google, with an API key (*from 0.17.0*) | Gemini API | filled in |
   | vLLM, LiteLLM or another OpenAI-compatible server | OpenAI-compatible | `https://<your server>/v1` |

   In production the address must be `https`. A server behind your own CA needs that CA in the gateway's trust store
   ([Reverse proxy and PKI](runbook.md#reverse-proxy-and-pki)).

3. **Model.** Open the provider and choose **Discover models**. A list proves that the address and the credential work.
   Pick one model and add it. Check that it has a **price** and is **enabled**: without a price its requests are not counted in
   usage or budgets. A model on your own server can cost 0.

4. **Route.** Under **Routes**, choose **New route**, name it `fors/chat-standard` and add the model as its target.
   Applications ask for this alias, so you can change the model behind it later, or add a fallback, without changing them.

5. **Key.** Under **Keys**, choose **New key**: the team, a name, an expiry date and the models it may use. The secret is
   shown **once**. Copy it now.

6. **Request.** Put the key in an environment variable and call the gateway. With Docker Compose the gateway listens on
   port 8443, and `--cacert` names the installation's own CA ([how to get it](quick-start-docker.md#trust-the-certificate));
   leave both out behind a proxy with a public certificate.

   ```bash
   export FORS_API_KEY='fors-sk-...'
   curl -i --cacert fors-ca.pem https://llm.example.se:8443/v1/chat/completions \
     -H "Authorization: Bearer $FORS_API_KEY" \
     -H "Content-Type: application/json" \
     -d '{"model": "fors/chat-standard", "messages": [{"role": "user", "content": "Hello"}]}'
   ```

   The answer has the provider's text and the gateway's headers: `x-fors-provider` and `x-fors-model` say who answered,
   `x-fors-residency` where, and `x-fors-cost-usd` what it cost.

7. **See it.** **Usage** › *Requests and costs* lists the request with its tokens, cost and latency. The text of the
   request and the answer is not there, because it is never stored.

## If it does not work

| What you see | Why | Do this |
|---|---|---|
| `curl: (60) SSL certificate problem` | The client does not trust the installation's CA | Use `--cacert`, or a certificate the client trusts |
| `curl: (6) Could not resolve host` | The gateway's name is not in DNS | Add it to DNS, or to `/etc/hosts` for a test |
| *Discover models* fails | The provider's address or credential is wrong, or the server may not reach it | Check both, then the firewall ([Network and ports](network-and-ports.md)) |
| 401 `invalid_api_key` | The key is missing or cut off, or `FORS_API_KEY` is empty in this shell | Run `echo ${#FORS_API_KEY}`: it prints the key's length, not the key |
| 404 `model_not_found` | No route or model has that name | Compare with `GET /v1/models`, which lists what the key may use |
| 403 `model_not_allowed` | The key may not use that model | Edit the key's models |
| 503 `no_eligible_provider` | The model or provider is disabled, or the key's residencies do not include the provider's | Enable them, or change the key's residencies under **Advanced** |
| 502 `all_providers_failed` | The provider refused or did not answer | Open the request under **Usage**, and the provider under **Health & operations** |

Every code: [Error codes](errors.md).

## Next

- [Call the gateway](calling-the-gateway.md) from Python, Node.js or .NET, with streaming and tools.
- [Routing rules](routing-rules.md) to keep personal data on-prem.
- A budget for the team, under **Budgets & alerts**, before the key goes into an application.
