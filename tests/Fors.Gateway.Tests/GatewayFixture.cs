using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Testcontainers.PostgreSql;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Keys;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Security;
using Fors.TestKit;
using WireMock.Logging;
using WireMock.Matchers;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

[assembly: AssemblyFixture(typeof(Fors.Gateway.Tests.GatewayFixture))]

namespace Fors.Gateway.Tests;

public sealed class GatewayFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();
    private readonly Dictionary<string, ModelDeployment> _models = new(StringComparer.Ordinal);
    private WebApplicationFactory<Program> _factory = null!;
    public WireMockServer Upstream { get; private set; } = null!;
    public RealtimeUpstream Realtime { get; } = new();
    public HttpClient Client { get; private set; } = null!;
    public CapturingLoggerProvider Logs { get; } = new();
    public IServiceProvider Services => _factory.Services;

    /// <summary>The configured <c>Gateway:IntegrationApiUrl</c>, as <c>/v1/fors/context</c> hands it out.</summary>
    public const string IntegrationApiUrl = "https://adminapi:8443/integration/v1";

    /// <summary>The configured <c>Gateway:OidcAuthority</c>, as <c>/v1/fors/context</c> hands it out.</summary>
    public const string OidcAuthority = "https://idp.example.se/realms/fors";
    public Guid DepartmentId { get; private set; }
    private readonly string _keyPepper = TestSecrets.RandomHex(); // fixed, so derived gateways accept the same keys
    public string ProviderSecret { get; } = TestSecrets.RandomHex();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        await TestPostgres.MigrateAsync(_postgres.GetConnectionString());
        Upstream = WireMockServer.Start();
        await Realtime.StartAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:gatewaydb", _postgres.GetConnectionString());
            builder.UseSetting("Security:KeyPepper", _keyPepper);
            builder.UseSetting("Gateway:KeyCacheSeconds", "0");
            builder.UseSetting("Gateway:CatalogCacheSeconds", "0");
            builder.UseSetting("Gateway:MaxRequestBodyBytes", "4096");
            builder.UseSetting("Gateway:MaxAudioRequestBodyBytes", (256 * 1024).ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting("Gateway:MaxImageRequestBodyBytes", (256 * 1024).ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting("Gateway:Realtime:BudgetCheckSeconds", "1");
            builder.UseSetting("Gateway:Realtime:MaxSessionsPerKey", "2");
            // Content guard: only keys with a guard policy use it (every test key is Off unless the test says otherwise).
            builder.UseSetting("Gateway:ContentGuard:Model", "onprem/guard");
            builder.UseSetting("Gateway:ContentGuard:CheckAnswers", "true");
            builder.UseSetting("Gateway:ContentGuard:BlockedPatterns:0", "Test answer"); // the mock provider's answer
            // Tests flush refused-key counts themselves; a timed flush between a test's requests would split its row in two.
            builder.UseSetting("Gateway:Security:AuthFailureFlushSeconds", "3600");
            builder.UseSetting("Gateway:IntegrationApiUrl", IntegrationApiUrl);
            builder.UseSetting("Gateway:OidcAuthority", OidcAuthority);
            builder.ConfigureLogging(logging =>
            {
                logging.SetMinimumLevel(LogLevel.Trace);
                logging.AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace);
                logging.AddProvider(Logs);
            });
        });
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
            var department = new Department { Name = "Tests", CostCenterCode = "TEST", CreatedAt = DateTimeOffset.UtcNow };
            DepartmentId = department.Id;
            db.Departments.Add(department);
            // The gateway creates no Data Protection keys (the admin API does), so the test makes the one it encrypts with.
            scope.ServiceProvider.GetRequiredService<IKeyManager>().CreateNewKey(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(90));
            var protector = scope.ServiceProvider.GetRequiredService<CredentialProtector>();
            foreach (var (name, residency, type) in new[]
            {
                ("onprem", DataResidency.OnPrem, ProviderType.OpenAICompatible),
                ("eu", DataResidency.Eu, ProviderType.OpenAICompatible),
                ("external", DataResidency.External, ProviderType.OpenAICompatible),
                ("anthropic", DataResidency.External, ProviderType.Anthropic),
                ("slow", DataResidency.Eu, ProviderType.OpenAICompatible),
            })
            {
                var provider = new ProviderAccount
                {
                    Name = name, Type = type, Residency = residency, BaseUrl = Upstream.Url + "/v1",
                    AuthMode = type == ProviderType.Anthropic ? ProviderAuthMode.XApiKeyHeader : ProviderAuthMode.Bearer,
                    EncryptedCredential = protector.Protect(ProviderSecret),
                    Capabilities = ProviderCapabilities.ChatCompletions | ProviderCapabilities.Streaming |
                        (type == ProviderType.Anthropic ? ProviderCapabilities.AnthropicMessages : ProviderCapabilities.Embeddings | ProviderCapabilities.Responses | ProviderCapabilities.Rerank |
                             ProviderCapabilities.Decision | ProviderCapabilities.Forecast),
                    TimeoutSeconds = name == "slow" ? 1 : 10, CreatedAt = DateTimeOffset.UtcNow,
                };
                foreach (var model in name == "slow" ? new[] { "slow" }
                    : name == "eu" ? new[] { "ok", "fail503", "fail429", "quota429", "flaky503", "bad400", "embedding", "rerank", "decision", "forecast" }
                    : name == "onprem" ? new[] { "ok", "fail503", "fail429", "bad400", "embedding", "guard", "rerank" }
                    : name == "anthropic" ? new[] { "ok", "fail503", "fail429", "bad400", "embedding" }
                    : new[] { "ok", "fail503", "fail429", "bad400", "embedding", "rerank" })
                {
                    var deployment = new ModelDeployment
                    {
                        Name = name + "/" + model, UpstreamModel = name + "-" + model,
                        Kind = model switch
                        {
                            "embedding" => ModelKind.Embedding,
                            "rerank" => ModelKind.Rerank,
                            "decision" => ModelKind.Decision,
                            "forecast" => ModelKind.Forecast,
                            _ => ModelKind.Chat,
                        },
                        Prices = [new ModelPrice { InputPerMillionUsd = 1, CachedInputPerMillionUsd = 0.5m, OutputPerMillionUsd = 2, EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1) }],
                    };
                    provider.Deployments.Add(deployment);
                    _models.Add(deployment.Name, deployment);
                    Map(deployment.UpstreamModel, type, model);
                }
                db.ProviderAccounts.Add(provider);
            }

            // Speech to text: one provider per upstream behaviour, told apart by base path (multipart bodies are not matched).
            foreach (var (name, model, price) in new[]
            {
                ("speech", "whisper", new ModelPrice { AudioPerMinuteUsd = 0.006m }),
                ("speechtext", "whisper", new ModelPrice { AudioPerMinuteUsd = 0.006m }),
                ("speechtokens", "transcribe", new ModelPrice { InputPerMillionUsd = 6, OutputPerMillionUsd = 10 }),
                ("speechfail", "whisper", new ModelPrice { AudioPerMinuteUsd = 0.006m }),
            })
            {
                price.EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1);
                var deployment = new ModelDeployment { Name = name + "/" + model, UpstreamModel = name + "-" + model, Kind = ModelKind.Transcription, Prices = [price] };
                db.ProviderAccounts.Add(new ProviderAccount
                {
                    Name = name, Type = ProviderType.OpenAICompatible, Residency = DataResidency.Eu, BaseUrl = $"{Upstream.Url}/{name}/v1",
                    AuthMode = ProviderAuthMode.Bearer, EncryptedCredential = protector.Protect(ProviderSecret),
                    Capabilities = ProviderCapabilities.AudioTranscriptions | ProviderCapabilities.Streaming, TimeoutSeconds = 10,
                    CreatedAt = DateTimeOffset.UtcNow, Deployments = [deployment],
                });
                _models.Add(deployment.Name, deployment);
            }

            MapSpeech();

            // Text to speech: binary WAV with duration headers.
            foreach (var (name, model) in new[] { ("tts", "tts") })
            {
                var price = new ModelPrice { AudioPerMinuteUsd = 0.006m, EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1) };
                var deployment = new ModelDeployment { Name = name + "/" + model, UpstreamModel = name + "-" + model, Kind = ModelKind.SpeechSynthesis, Prices = [price] };
                db.ProviderAccounts.Add(new ProviderAccount
                {
                    Name = name, Type = ProviderType.OpenAICompatible, Residency = DataResidency.Eu, BaseUrl = $"{Upstream.Url}/{name}/v1",
                    AuthMode = ProviderAuthMode.Bearer, EncryptedCredential = protector.Protect(ProviderSecret),
                    Capabilities = ProviderCapabilities.AudioSpeech, TimeoutSeconds = 10, CreatedAt = DateTimeOffset.UtcNow, Deployments = [deployment],
                });
                _models.Add(deployment.Name, deployment);
            }

            MapTts();

            // Document conversion: one JSON answer with usage.pages.
            foreach (var (name, model) in new[] { ("docs", "document") })
            {
                var price = new ModelPrice { PerPageUsd = 0.001m, EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1) };
                var deployment = new ModelDeployment { Name = name + "/" + model, UpstreamModel = name + "-" + model, Kind = ModelKind.DocumentConversion, Prices = [price] };
                db.ProviderAccounts.Add(new ProviderAccount
                {
                    Name = name, Type = ProviderType.OpenAICompatible, Residency = DataResidency.Eu, BaseUrl = $"{Upstream.Url}/{name}/v1",
                    AuthMode = ProviderAuthMode.Bearer, EncryptedCredential = protector.Protect(ProviderSecret),
                    Capabilities = ProviderCapabilities.DocumentConversion, TimeoutSeconds = 10, CreatedAt = DateTimeOffset.UtcNow, Deployments = [deployment],
                });
                _models.Add(deployment.Name, deployment);
            }

            // A document server that answers without usage: charged by the page estimate.
            {
                var price = new ModelPrice { PerPageUsd = 0.001m, EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1) };
                var deployment = new ModelDeployment { Name = "docsnousage/document", UpstreamModel = "docsnousage-document", Kind = ModelKind.DocumentConversion, Prices = [price] };
                db.ProviderAccounts.Add(new ProviderAccount
                {
                    Name = "docsnousage", Type = ProviderType.OpenAICompatible, Residency = DataResidency.Eu, BaseUrl = $"{Upstream.Url}/docsnousage/v1",
                    AuthMode = ProviderAuthMode.Bearer, EncryptedCredential = protector.Protect(ProviderSecret),
                    Capabilities = ProviderCapabilities.DocumentConversion, TimeoutSeconds = 10, CreatedAt = DateTimeOffset.UtcNow, Deployments = [deployment],
                });
                _models.Add(deployment.Name, deployment);
            }

            // GDM docling: standard and advanced share the upstream model; the advanced deployment is billed as docling-advanced.
            {
                var standard = new ModelDeployment
                {
                    Name = "gdmdocs/docling", UpstreamModel = "docling", Kind = ModelKind.DocumentConversion,
                    Prices = [new ModelPrice { PerPageUsd = 0.001m, EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1) }],
                };
                var advanced = new ModelDeployment
                {
                    Name = "gdmdocs/docling-advanced", UpstreamModel = "docling", BaseModel = "docling-advanced", Kind = ModelKind.DocumentConversion,
                    Prices = [new ModelPrice { PerPageUsd = 0.01m, EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1) }],
                };
                db.ProviderAccounts.Add(new ProviderAccount
                {
                    Name = "gdmdocs", Type = ProviderType.Gdm, Residency = DataResidency.Eu, BaseUrl = $"{Upstream.Url}/gdmdocs/v1",
                    AuthMode = ProviderAuthMode.Bearer, EncryptedCredential = protector.Protect(ProviderSecret),
                    Capabilities = ProviderCapabilities.DocumentConversion, TimeoutSeconds = 10, CreatedAt = DateTimeOffset.UtcNow, Deployments = [standard, advanced],
                });
                _models.Add(standard.Name, standard);
                _models.Add(advanced.Name, advanced);

                // One that is down, so that an alias goes on to its next target.
                var failing = new ModelDeployment
                {
                    Name = "gdmdocsfail/docling", UpstreamModel = "docling", Kind = ModelKind.DocumentConversion,
                    Prices = [new ModelPrice { PerPageUsd = 0.001m, EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1) }],
                };
                db.ProviderAccounts.Add(new ProviderAccount
                {
                    Name = "gdmdocsfail", Type = ProviderType.Gdm, Residency = DataResidency.Eu, BaseUrl = $"{Upstream.Url}/gdmdocsfail/v1",
                    AuthMode = ProviderAuthMode.Bearer, EncryptedCredential = protector.Protect(ProviderSecret),
                    Capabilities = ProviderCapabilities.DocumentConversion, TimeoutSeconds = 10, CreatedAt = DateTimeOffset.UtcNow, Deployments = [failing],
                });
                _models.Add(failing.Name, failing);
            }

            MapDocuments();

            // Images: imgpic bills per picture (DALL·E: no usage in the answer), imgtokens by tokens (gpt-image-1), imgfail is down.
            foreach (var (name, price) in new[]
            {
                ("imgpic", new ModelPrice { PerImageUsd = 0.04m }),
                ("imgtokens", new ModelPrice { InputPerMillionUsd = 5, OutputPerMillionUsd = 40 }),
                ("imgmp", new ModelPrice { PerMegapixelUsd = 0.04m }),
                ("imgmpone", new ModelPrice { PerMegapixelUsd = 0.04m }),
                ("imgfail", new ModelPrice { PerImageUsd = 0.04m }),
            })
            {
                price.EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1);
                var deployment = new ModelDeployment { Name = name + "/image", UpstreamModel = name + "-image", Kind = ModelKind.Image, Prices = [price] };
                db.ProviderAccounts.Add(new ProviderAccount
                {
                    Name = name, Type = ProviderType.OpenAICompatible, Residency = DataResidency.Eu, BaseUrl = $"{Upstream.Url}/{name}/v1",
                    AuthMode = ProviderAuthMode.Bearer, EncryptedCredential = protector.Protect(ProviderSecret),
                    Capabilities = ProviderCapabilities.Images, TimeoutSeconds = 10, CreatedAt = DateTimeOffset.UtcNow, Deployments = [deployment],
                });
                _models.Add(deployment.Name, deployment);
            }

            MapImages();

            // Live audio: providers on the scripted WebSocket upstream, told apart by base path (livefail, livedown and liverefuse refuse the handshake).
            foreach (var (name, residency) in new[] { ("live", DataResidency.Eu), ("livefail", DataResidency.Eu), ("livedown", DataResidency.Eu), ("liverefuse", DataResidency.Eu), ("liveonprem", DataResidency.OnPrem), ("gdm", DataResidency.Eu) })
            {
                var gdm = name == "gdm";
                var provider = new ProviderAccount
                {
                    Name = name, Type = ProviderType.OpenAICompatible, Residency = residency, BaseUrl = $"{Realtime.Url}/{name}/v1",
                    AuthMode = ProviderAuthMode.Bearer, EncryptedCredential = protector.Protect(ProviderSecret),
                    Capabilities = gdm ? ProviderCapabilities.VllmRealtime : ProviderCapabilities.Realtime | ProviderCapabilities.AudioTranscriptions,
                    TimeoutSeconds = 10, CreatedAt = DateTimeOffset.UtcNow,
                };
                var models = gdm
                    ? new[] { ("live", ModelKind.Realtime, new ModelPrice { AudioPerMinuteUsd = 0.006m }) }
                    : [
                        ("whisper", ModelKind.Transcription, new ModelPrice { AudioPerMinuteUsd = 0.006m }),
                        ("whisper-large", ModelKind.Transcription, new ModelPrice { AudioPerMinuteUsd = 0.06m }),
                        ("realtime", ModelKind.Realtime, new ModelPrice { InputPerMillionUsd = 4, CachedInputPerMillionUsd = 0.4m, OutputPerMillionUsd = 16, AudioInputPerMillionUsd = 32, AudioOutputPerMillionUsd = 64 }),
                        ("interpret", ModelKind.SpeechTranslation, new ModelPrice { AudioPerMinuteUsd = 0.02m }),
                    ];
                foreach (var (model, kind, price) in models)
                {
                    price.EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1);
                    var deployment = new ModelDeployment { Name = name + "/" + model, UpstreamModel = name + "-" + model, Kind = kind, Prices = [price] };
                    provider.Deployments.Add(deployment);
                    _models.Add(deployment.Name, deployment);
                }

                db.ProviderAccounts.Add(provider);
            }

            await db.SaveChangesAsync();
        }
        Client = _factory.CreateHttpsClient();
    }

    /// <summary>A second gateway on the same database and upstreams, with some services replaced. Dispose it.</summary>
    public WebApplicationFactory<Program> Derive(Action<IServiceCollection> configure, Action<IWebHostBuilder>? host = null) =>
        _factory.WithWebHostBuilder(builder =>
        {
            host?.Invoke(builder);
            builder.ConfigureTestServices(configure);
        });

    private void Map(string model, ProviderType type, string behavior)
    {
        var path = type == ProviderType.Anthropic ? "/v1/messages" : "/v1/*";
        var request = Request.Create().WithPath(path).UsingPost()
            .WithBody(new JsonPartialMatcher(new { model }));
        var response = Response.Create().WithHeader("Content-Type", "application/json");
        if (behavior == "guard")
        {
            // A Llama Guard-style guard model: unsafe (category S1) when the text has the marker, safe otherwise.
            static IResponseBuilder Verdict(string verdict) => Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
                .WithBody(new JsonObject
                {
                    ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = verdict } }),
                    ["usage"] = new JsonObject { ["prompt_tokens"] = 10, ["completion_tokens"] = 2 },
                }.ToJsonString());
            Upstream.Given(Request.Create().WithPath("/v1/*").UsingPost().WithBody(new WildcardMatcher($"*\"{model}\"*GUARD-UNSAFE*")))
                .AtPriority(5).RespondWith(Verdict("unsafe\nS1"));
            Upstream.Given(request).AtPriority(10).RespondWith(Verdict("safe"));
            return;
        }

        if (behavior == "rerank")
        {
            // Berget AI's documented answer (Cohere v1 shape plus an OpenAI-style usage).
            Upstream.Given(Request.Create().WithPath("/v1/rerank").UsingPost().WithBody(new JsonPartialMatcher(new { model }))).AtPriority(10)
                .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json").WithBody(
                    """{"id":"rr-1","model":"BAAI/bge-reranker-v2-m3","object":"reranking","results":[{"index":1,"relevance_score":0.91},{"index":0,"relevance_score":0.12}],"usage":{"prompt_tokens":120,"total_tokens":120}}"""));
            return;
        }

        if (behavior == "flaky503")
        {
            // Fails once, then answers: what a retry of the same deployment is for.
            Upstream.Given(request).InScenario(model).WillSetStateTo("failed-once").AtPriority(10)
                .RespondWith(Response.Create().WithStatusCode(503).WithHeader("Content-Type", "application/json")
                    .WithBody("""{"error":{"message":"Service unavailable"}}"""));
            Upstream.Given(request).InScenario(model).WhenStateIs("failed-once").AtPriority(10)
                .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
                    .WithBody("""{"id":"chatcmpl-test","object":"chat.completion","choices":[{"index":0,"message":{"role":"assistant","content":"Test answer"},"finish_reason":"stop"}],"usage":{"prompt_tokens":100,"completion_tokens":20}}"""));
            return;
        }

        if (behavior == "quota429")
        {
            // A quota answer that says when to come back, as Azure OpenAI sends it.
            response.WithStatusCode(429).WithHeader("Retry-After", "30")
                .WithBody("""{"error":{"code":"429","message":"Rate limit exceeded. Try again in 30 seconds."}}""");
        }
        else if (behavior == "decision")
        {
            response.WithStatusCode(200).WithBody("""{"model":"eu-decision","answers":{"outage":{"type":"noul","noul":0.99}},"usage":{"input_tokens":245,"output_tokens":0}}""");
        }
        else if (behavior == "forecast")
        {
            response.WithStatusCode(200).WithBody("""{"model":"eu-forecast","prediction_length":24,"quantile_levels":[0.1,0.5,0.9],"forecast":[{"variate":0,"quantiles":[[15.64,16.07,16.25]]}],"usage":{"input_tokens":11,"output_tokens":24}}""");
        }
        else if (behavior.StartsWith("fail", StringComparison.Ordinal) || behavior == "bad400")
        {
            var status = behavior == "fail503" ? 503 : behavior == "fail429" ? 429 : 400;
            response.WithStatusCode(status).WithBody("""{"error":{"type":"invalid_request_error","message":"Upstream rejected request","innererror":{"deployment":"internal-deployment-7"}},"organization":"org-internal-42"}""");
        }
        else
        {
            response.WithStatusCode(200).WithBody(type == ProviderType.Anthropic
                ? """{"id":"msg_test","type":"message","role":"assistant","model":"claude-test","content":[{"type":"text","text":"Test answer"}],"stop_reason":"end_turn","usage":{"input_tokens":100,"output_tokens":20}}"""
                : """{"id":"chatcmpl-test","object":"chat.completion","choices":[{"index":0,"message":{"role":"assistant","content":"Test answer"},"finish_reason":"stop"}],"usage":{"prompt_tokens":100,"completion_tokens":20,"prompt_tokens_details":{"cached_tokens":10}}}""");
            if (behavior == "slow")
            {
                response.WithDelay(TimeSpan.FromSeconds(3));
            }
        }
        Upstream.Given(request).AtPriority(10).RespondWith(response);
        if (type == ProviderType.Anthropic && behavior == "ok")
        {
            Upstream.Given(Request.Create().WithPath("/v1/messages/count_tokens").UsingPost().WithBody(new JsonPartialMatcher(new { model })))
                .AtPriority(1)
                .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json").WithBody("""{"input_tokens":1234}"""));
        }

        if (type != ProviderType.Anthropic && behavior == "ok")
        {
            Upstream.Given(Request.Create().WithPath("/v1/chat/completions").UsingPost()
                .WithBody(new JsonPartialMatcher(new { model, stream = true })))
                .AtPriority(1)
                .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "text/event-stream")
                    .WithBody("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Test answer\"}}]}\n\n" +
                        "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":100,\"completion_tokens\":20,\"prompt_tokens_details\":{\"cached_tokens\":10}}}\n\n" +
                        "data: [DONE]\n\n"));
        }
    }

    private void MapSpeech()
    {
        IRequestBuilder Speech(string provider) => Request.Create().WithPath($"/{provider}/v1/audio/*").UsingPost();
        Upstream.Given(Speech("speech")).RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
            .WithBody("""{"text":"Hej från Umeå","usage":{"type":"duration","seconds":90}}"""));
        Upstream.Given(Speech("speechtext")).RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "text/plain; charset=utf-8")
            .WithBody("Hej från Umeå\n"));
        Upstream.Given(Speech("speechtokens")).AtPriority(10).RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
            .WithBody("""{"text":"Hej","usage":{"type":"tokens","input_tokens":1000,"output_tokens":50,"total_tokens":1050,"input_token_details":{"audio_tokens":1000,"text_tokens":0}}}"""));
        Upstream.Given(Speech("speechtokens").WithHeader("Accept", "*text/event-stream*")).AtPriority(1).RespondWith(Response.Create().WithStatusCode(200)
            .WithHeader("Content-Type", "text/event-stream")
            .WithBody("""
                data: {"type":"transcript.text.delta","delta":"Hej"}

                data: {"type":"transcript.text.done","text":"Hej","usage":{"type":"tokens","input_tokens":1000,"output_tokens":50,"total_tokens":1050}}


                """));
        Upstream.Given(Speech("speechfail")).RespondWith(Response.Create().WithStatusCode(503).WithHeader("Content-Type", "application/json")
            .WithBody("""{"error":{"message":"Fake provider unavailable","type":"server_error"}}"""));
    }

    private void MapTts()
    {
        Upstream.Given(Request.Create().WithPath("/tts/v1/audio/speech").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200)
                .WithHeader("Content-Type", "audio/wav")
                .WithHeader("X-Audio-Duration-Seconds", "4.93")
                .WithHeader("X-Audio-Original-Duration-Seconds", "5.50")
                .WithHeader("X-Audio-Trimmed-Seconds", "0.57")
                .WithBody(Wav(4.93)));
    }

    private void MapDocuments()
    {
        Upstream.Given(Request.Create().WithPath("/docs/v1/documents/convert").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
                .WithBody("""{"document":{"md_content":"# Rapport"},"status":"success","processing_time":1.42,"errors":[],"usage":{"pages":12,"unit":"pages"}}"""));
        Upstream.Given(Request.Create().WithPath("/docsnousage/v1/documents/convert").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
                .WithBody("""{"document":{"md_content":"# Rapport"},"status":"success"}"""));
        Upstream.Given(Request.Create().WithPath("/gdmdocs/v1/documents/convert").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
                .WithBody("""{"document":{"md_content":"# Rapport"},"status":"success","usage":{"pages":2,"unit":"pages"}}"""));
        Upstream.Given(Request.Create().WithPath("/gdmdocsfail/v1/documents/convert").UsingPost()).RespondWith(Response.Create().WithStatusCode(503));
    }

    private void MapImages()
    {
        IRequestBuilder Images(string provider) => Request.Create().WithPath($"/{provider}/v1/images/*").UsingPost();
        Upstream.Given(Images("imgpic")).RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
            .WithBody("""{"created":1,"data":[{"b64_json":"AAAA","revised_prompt":"a"},{"url":"https://example.invalid/b.png"}]}"""));
        Upstream.Given(Images("imgtokens")).RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
            .WithBody("""{"created":1,"data":[{"b64_json":"AAAA"}],"usage":{"total_tokens":1500,"input_tokens":500,"output_tokens":1000,"input_tokens_details":{"text_tokens":100,"image_tokens":400}}}"""));
        Upstream.Given(Images("imgmp")).RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
            .WithBody("""{"created":1,"data":[{"b64_json":"AAAA"},{"b64_json":"BBBB"}]}"""));
        // Asked for more pictures than it returns, at a size the answer reports.
        Upstream.Given(Images("imgmpone")).RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
            .WithBody("""{"created":1,"size":"512x512","data":[{"b64_json":"AAAA"}]}"""));
        Upstream.Given(Images("imgfail")).RespondWith(Response.Create().WithStatusCode(503).WithHeader("Content-Type", "application/json")
            .WithBody("""{"error":{"message":"Fake provider unavailable","type":"server_error"}}"""));
    }

    /// <summary>A minimal PNG signature plus padding: the gateway never decodes pictures.</summary>
    public static byte[] Png(int length = 64)
    {
        var png = new byte[length];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(png, 0);
        return png;
    }

    /// <summary>POST /v1/images/edits: the pictures go in <c>image</c> (or <c>image[]</c> when several), the mask in <c>mask</c>.</summary>
    public async Task<HttpResponseMessage> SendImageEditAsync(TestKey? key, string model, IReadOnlyList<byte[]> images, byte[]? mask = null,
        IDictionary<string, string>? fields = null, string imageField = "image")
    {
        using var form = new MultipartFormDataContent { { new StringContent(model), "model" }, { new StringContent("Gör den blå"), "prompt" } };
        foreach (var (name, value) in fields ?? new Dictionary<string, string>())
        {
            form.Add(new StringContent(value), name);
        }

        foreach (var (image, index) in images.Select((image, index) => (image, index)))
        {
            var content = new ByteArrayContent(image);
            content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(content, imageField, $"bild{index}.png");
        }

        if (mask is not null)
        {
            var content = new ByteArrayContent(mask);
            content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(content, "mask", "mask.png");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/images/edits") { Content = form };
        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Secret);
        }

        return await Client.SendAsync(request);
    }

    /// <summary>A PCM WAV file (16 kHz, mono, 16-bit) of the given length; its header gives the exact duration.</summary>
    public static byte[] Wav(double seconds)
    {
        const int byteRate = 16_000 * 2;
        var dataLength = (int)(seconds * byteRate);
        var wav = new byte[44 + dataLength];
        var span = wav.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], 36 + dataLength);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1); // mono
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], 16_000);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], byteRate);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], dataLength);
        return wav;
    }

    /// <summary>Posts an OpenAI-style multipart upload; a null <paramref name="file"/> leaves the file part out.</summary>
    public async Task<HttpResponseMessage> SendAudioAsync(TestKey? key, string model, byte[]? file, string endpoint = "/v1/audio/transcriptions",
        IDictionary<string, string>? fields = null, string fileName = "samtal.wav")
    {
        using var form = new MultipartFormDataContent { { new StringContent(model), "model" } };
        foreach (var (name, value) in fields ?? new Dictionary<string, string>())
        {
            form.Add(new StringContent(value), name);
        }

        if (file is not null)
        {
            var content = new ByteArrayContent(file);
            content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(content, "file", fileName);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = form };
        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Secret);
        }

        return await Client.SendAsync(request);
    }

    /// <summary>Opens a live session through the gateway; a refused handshake throws with the status code in the message.</summary>
    public async Task<System.Net.WebSockets.WebSocket> ConnectRealtimeAsync(TestKey? key, string model, string path = "/v1/realtime", string query = "",
        IDictionary<string, string>? headers = null)
    {
        var client = _factory.Server.CreateWebSocketClient();
        client.ConfigureRequest = request =>
        {
            if (key is not null)
            {
                request.Headers.Authorization = "Bearer " + key.Secret;
            }

            foreach (var (name, value) in headers ?? new Dictionary<string, string>())
            {
                request.Headers[name] = value;
            }
        };
        return await client.ConnectAsync(new Uri($"ws://localhost{path}?model={Uri.EscapeDataString(model)}{query}"), TestContext.Current.CancellationToken);
    }

    /// <summary>The one usage record of a key, once the writer has flushed.</summary>
    public async Task<UsageRecord> UsageForKeyAsync(Guid keyId)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        UsageRecord? record = null;
        while (record is null)
        {
            await Services.GetRequiredService<UsageWriter>().FlushAsync(cts.Token);
            using var scope = Services.CreateScope();
            record = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().UsageRecords.SingleOrDefaultAsync(u => u.VirtualKeyId == keyId, cts.Token);
            if (record is null)
            {
                await Task.Delay(50, cts.Token); // the session is still being accounted after the close
            }
        }

        return record;
    }

    /// <param name="configure">Changes the key before it is stored.</param>
    /// <param name="oldPrefix">A key from before the rename to Fors (<c>ume-sk-…</c>), as 0.11 issued them; refused after 0.15.</param>
    public async Task<TestKey> CreateKeyAsync(Action<VirtualKey>? configure = null, bool oldPrefix = false)
    {
        await TestClock.InOneBudgetDayAsync(); // every test starts with a key; none runs across a budget period change
        using var scope = Services.CreateScope();
        var hasher = scope.ServiceProvider.GetRequiredService<VirtualKeyHasher>();
        var generated = hasher.Generate();
        if (oldPrefix)
        {
            var plain = "ume-sk-" + generated.PlainText[VirtualKeyHasher.KeyPrefix.Length..];
            generated = new GeneratedKey(plain, plain[..11], hasher.Hash(plain));
        }
        var team = new Team { Name = Guid.NewGuid().ToString(), DepartmentId = DepartmentId, CreatedAt = DateTimeOffset.UtcNow };
        var key = new VirtualKey { Team = team, TeamId = team.Id, Name = "Test key", Prefix = generated.Prefix, KeyHash = generated.Hash, CreatedAt = DateTimeOffset.UtcNow };
        configure?.Invoke(key);
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.VirtualKeys.Add(key);
        await db.SaveChangesAsync();
        return new TestKey(key.Id, team.Id, generated.PlainText);
    }

    public Guid DeploymentId(string model) => _models[model].Id;

    /// <summary>A new deployment on an existing provider, answered like that provider's <paramref name="like"/> model.</summary>
    public async Task<string> AddDeploymentAsync(string provider, string like, int? contextWindow, ParameterProfile profile = ParameterProfile.Standard)
    {
        var template = _models[provider + "/" + like];
        var deployment = new ModelDeployment
        {
            Name = $"{provider}/{like}-{Guid.NewGuid():N}", UpstreamModel = template.UpstreamModel, Kind = template.Kind, ContextWindow = contextWindow, ParameterProfile = profile,
            ProviderAccountId = template.ProviderAccountId,
            Prices = [new ModelPrice { InputPerMillionUsd = 1, OutputPerMillionUsd = 2, EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1) }],
        };
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.ModelDeployments.Add(deployment);
        await db.SaveChangesAsync();
        _models.Add(deployment.Name, deployment);
        return deployment.Name;
    }

    public async Task<string> CreateRouteAsync(params string[] models)
    {
        var route = new RouteAlias
        {
            Name = "test/" + Guid.NewGuid(), Kind = _models[models[0]].Kind,
            Targets = [.. models.Select((m, i) => new RouteTarget { ModelDeploymentId = _models[m].Id, Priority = i })],
        };
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.RouteAliases.Add(route);
        await db.SaveChangesAsync();
        return route.Name;
    }

    public Task AddBudgetAsync(BudgetScope scopeType, Guid id, decimal limit) => AddBudgetAsync(scopeType, id, limit, BudgetPeriod.Monthly);

    public async Task AddBudgetAsync(BudgetScope scopeType, Guid id, decimal limit, BudgetPeriod period)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.Budgets.Add(new Budget { Scope = scopeType, ScopeId = id, LimitUsd = limit, Period = period, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    public Task<HttpResponseMessage> SendAsync(TestKey? key, string model = "eu/ok", string endpoint = "/v1/chat/completions", string prompt = "Test prompt", bool stream = false, bool includeUsage = false, IDictionary<string, string>? headers = null)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = prompt }),
            ["max_tokens"] = 20, ["stream"] = stream,
        };
        if (includeUsage)
        {
            body["stream_options"] = new JsonObject { ["include_usage"] = true };
        }
        return SendRawAsync(key, endpoint, body.ToJsonString(), headers: headers);
    }

    public async Task<HttpResponseMessage> SendRawAsync(TestKey? key, string endpoint, string body, string contentType = "application/json", IDictionary<string, string>? headers = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(body, Encoding.UTF8, contentType) };
        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.Add(name, value);
        }

        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Secret);
        }
        return await Client.SendAsync(request);
    }

    /// <summary>
    /// The requests the mock provider received that match, once there are at least <paramref name="atLeast"/>. WireMock logs
    /// a request only after it has answered it, so a test that already has the gateway's response can look before the entry
    /// exists; read the log through this, never through <c>Upstream.LogEntries</c> directly.
    /// </summary>
    public async Task<ILogEntry[]> UpstreamRequestsAsync(Func<ILogEntry, bool> match, int atLeast = 1)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var found = Upstream.LogEntries.Where(match).ToArray();
            if (found.Length >= atLeast)
            {
                return found;
            }

            if (cts.IsCancellationRequested)
            {
                throw new ShouldAssertException($"The mock provider received {found.Length} matching request(s) within 10 s, expected at least {atLeast}.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), CancellationToken.None);
        }
    }

    /// <summary>The body of the one request sent to <paramref name="provider"/> (path <c>/provider/...</c>) that contains <paramref name="marker"/>.</summary>
    public async Task<string> UpstreamBodyAsync(string provider, string marker, Encoding? encoding = null)
    {
        var bodies = (await UpstreamRequestsAsync(e => e.RequestMessage!.Path.StartsWith($"/{provider}/", StringComparison.Ordinal)
            && Body(e, encoding).Contains(marker, StringComparison.Ordinal))).Select(e => Body(e, encoding));
        return bodies.ShouldHaveSingleItem();
    }

    private static string Body(ILogEntry entry, Encoding? encoding) =>
        entry.RequestMessage!.BodyAsBytes is { } bytes ? (encoding ?? Encoding.UTF8).GetString(bytes) : entry.RequestMessage.Body ?? string.Empty;

    public async Task<UsageRecord> UsageAsync(HttpResponseMessage response)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await Services.GetRequiredService<UsageWriter>().FlushAsync(cts.Token);
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var requestId = response.Headers.GetValues("x-request-id").Single();
        return await db.UsageRecords.SingleAsync(u => u.RequestId == requestId, cts.Token);
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
        Upstream?.Dispose();
        await Realtime.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

public sealed record TestKey(Guid Id, Guid TeamId, string Secret);
