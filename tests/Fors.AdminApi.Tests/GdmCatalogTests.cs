using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Fors.AdminApi.Catalog.Discovery;
using Fors.AdminApi.Catalog.Gdm;
using Fors.AdminApi.Catalog.Pricing;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Security;

namespace Fors.AdminApi.Tests;

public sealed class GdmCatalogTests
{
    private static readonly CredentialProtector Protector = new(new EphemeralDataProtectionProvider());
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Public_payload_is_read_as_typed_models_with_context_and_prices()
    {
        const string rsc = """
            1:"$Sreact.fragment"
            5:["$","$L1b",null,{"models":[{"id":"gemma4-31b-it","description":"Chat model","types":["chatcompletion"],"context":"262 144","lifecycle":"production","retiresAt":null,"price":{"input":3.75,"output":7.5,"hour":null,"megapixel":null,"page":null}},{"id":"vemsa-diarization","description":"Diarization","types":["transcription"],"context":null,"lifecycle":"production","retiresAt":null,"price":{"input":null,"output":null,"hour":4.9,"megapixel":null,"page":null}},{"id":"flux2-klein-9b","description":"Images","types":["chatcompletion","image"],"context":null,"lifecycle":"production","retiresAt":null,"price":{"input":null,"output":null,"hour":null,"megapixel":0.4,"page":null}},{"id":"docling","description":"Documents","types":["document"],"context":null,"lifecycle":"test","retiresAt":null,"price":{"input":null,"output":null,"hour":null,"megapixel":null,"page":0.1}}]}]
            """;

        var catalog = GdmCatalogParser.Parse(rsc);

        catalog.Models.Count.ShouldBe(4);
        var chat = catalog.Find("gemma4-31b-it")!;
        chat.Kind.ShouldBe(ModelKind.Chat);
        chat.ContextWindow.ShouldBe(262144);
        chat.Price.InputPerMillionSek.ShouldBe(3.75m);
        chat.Price.OutputPerMillionSek.ShouldBe(7.5m);
        catalog.Find("vemsa-diarization")!.Kind.ShouldBe(ModelKind.Transcription);
        catalog.Find("vemsa-diarization")!.Price.HourSek.ShouldBe(4.9m);
        catalog.Find("flux2-klein-9b")!.Kind.ShouldBe(ModelKind.Image);
        catalog.Find("docling")!.Kind.ShouldBe(ModelKind.DocumentConversion);
        catalog.Find("docling")!.Price.PageSek.ShouldBe(0.1m);
        Should.Throw<GdmCatalogException>(() => GdmCatalogParser.Parse("1:\"no models here\""));
    }

    [Fact]
    public void Model_status_json_is_read_like_the_public_page()
    {
        const string json = """
            {"data":[{"id":"gemma4-31b-it","description":"Chat model","use":"Chat","types":["chatcompletion"],"context":"262 144","lifecycle":"production","retiresAt":null,"confidential":true,"price":{"input":3.75,"output":7.5,"hour":null,"megapixel":null,"page":null}},
                     {"id":"gpt-oss-120b","types":["chatcompletion"],"context":"131 072","lifecycle":"deprecated","retiresAt":"2026-12-27T00:00:00.000Z","price":{"input":2.5,"output":8,"hour":null,"megapixel":null,"page":null}},
                     {"id":"kb-whisper-large","types":["transcription"],"context":null,"lifecycle":"production","retiresAt":null,"price":{"input":null,"output":null,"hour":1.9,"megapixel":null,"page":null}}]}
            """;

        var catalog = GdmCatalogParser.Parse(json);

        catalog.Models.Count.ShouldBe(3);
        catalog.Find("gemma4-31b-it")!.ContextWindow.ShouldBe(262144);
        catalog.Find("gemma4-31b-it")!.Price.OutputPerMillionSek.ShouldBe(7.5m);
        catalog.Find("gpt-oss-120b")!.Lifecycle.ShouldBe("deprecated");
        catalog.Find("gpt-oss-120b")!.RetiresAt.ShouldBe(new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero));
        catalog.Find("kb-whisper-large")!.Price.HourSek.ShouldBe(1.9m);
        Should.Throw<GdmCatalogException>(() => GdmCatalogParser.Parse("""{"data":[]}"""));
        Should.Throw<GdmCatalogException>(() => GdmCatalogParser.Parse("""{"error":"Unauthorized"}"""));
    }

    [Fact]
    public void Riksbank_rate_is_read_and_an_implausible_one_refused()
    {
        var now = new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.Zero);
        var rate = RiksbankExchangeRateService.Parse("""{"date":"2026-12-14","value":10.49981}""");

        rate.ShouldBe(new GdmExchangeRate(10.49981m, new DateOnly(2026, 12, 14)));
        rate.SourceSuffix.ShouldBe(" at 10.49981 SEK/USD (Riksbank 2026-12-14)");
        new GdmExchangeRate(10m).SourceSuffix.ShouldBeEmpty();
        RiksbankExchangeRateService.Validate(rate, last: new GdmExchangeRate(10.2m, new DateOnly(2026, 12, 11)), now).ShouldBe(rate);
        Should.Throw<RiksbankRateException>(() => RiksbankExchangeRateService.Parse("""{"date":"2026-12-14"}"""));
        Should.Throw<RiksbankRateException>(() => RiksbankExchangeRateService.Parse("<html>"));
        Should.Throw<RiksbankRateException>(() => RiksbankExchangeRateService.Validate(rate with { SekPerUsd = 0.095m }, null, now));
        Should.Throw<RiksbankRateException>(() => RiksbankExchangeRateService.Validate(rate with { Date = new DateOnly(2026, 11, 1) }, null, now));
        Should.Throw<RiksbankRateException>(() => RiksbankExchangeRateService.Validate(rate, last: new GdmExchangeRate(7m, new DateOnly(2026, 12, 11)), now));
    }

    [Fact]
    public void Gdm_provider_with_riksbank_rate_uses_its_own_list_and_ignores_small_drift()
    {
        var catalog = new GdmCatalog([new("gemma", ["chatcompletion"], null, null, null, null, new(3.75m, 7.5m, null, null, null))]);
        var day = new GdmExchangeRate(10m, new DateOnly(2026, 12, 14));
        var list = ModelList.Empty
            .WithProvider(GdmPriceConverter.ListId, GdmPriceConverter.ToListModels(catalog, new GdmExchangeRate(11m)))
            .WithProvider(GdmPriceConverter.RiksbankListId, GdmPriceConverter.ToListModels(catalog, day));
        var fixedProvider = new ProviderAccount { Name = "gdm", BaseUrl = "https://ai.gdm.se/api/v1", Type = ProviderType.Gdm };
        var dailyProvider = new ProviderAccount { Name = "gdm-daily", BaseUrl = "https://ai.gdm.se/api/v1", Type = ProviderType.Gdm, RiksbankExchangeRate = true };

        ModelList.ProviderId(fixedProvider).ShouldBe("gdm");
        ModelList.ProviderId(dailyProvider).ShouldBe("gdm-riksbank");
        list.Find(fixedProvider, "gemma")!.SourceLabel.ShouldBe("GDM public list: gdm/gemma");
        list.Find(fixedProvider, "gemma")!.PriceTolerance.ShouldBe(0);
        var daily = list.Find(dailyProvider, "gemma")!;
        daily.Price.ShouldBe(new ListPrice(0.375m, 0.75m));
        daily.SourceLabel.ShouldBe("GDM public list: gdm/gemma at 10 SEK/USD (Riksbank 2026-12-14)");

        var current = ModelList.Changed(null, daily.Price!)!;
        // 1% weaker krona: not a new price; 3%: a new one.
        var drift = GdmPriceConverter.ToListPrice(catalog.Find("gemma")!.Price, 10.1m)!;
        ModelList.Changed(current, drift, daily.PriceTolerance).ShouldBeNull();
        ModelList.Changed(current, drift).ShouldNotBeNull();
        ModelList.Changed(current, GdmPriceConverter.ToListPrice(catalog.Find("gemma")!.Price, 10.3m)!, daily.PriceTolerance).ShouldNotBeNull();
    }

    [Fact]
    public void Every_current_gdm_model_has_a_fallback_kind() =>
        new Dictionary<string, ModelKind>
        {
            ["bge-reranker-v2-m3"] = ModelKind.Rerank,
            ["clef"] = ModelKind.Decision,
            ["docling"] = ModelKind.DocumentConversion,
            ["docling-advanced"] = ModelKind.DocumentConversion,
            ["flux2-klein-9b"] = ModelKind.Image,
            ["gemma4-31b-it"] = ModelKind.Chat,
            ["gpt-oss-120b"] = ModelKind.Chat,
            ["inkling-2-mini"] = ModelKind.Chat,
            ["kb-whisper-large"] = ModelKind.Transcription,
            ["laya-multilingual"] = ModelKind.Decision,
            ["minimax-m3.1-flash"] = ModelKind.Chat,
            ["multilingual-e5-large"] = ModelKind.Embedding,
            ["multilingual-e5-large-instruct"] = ModelKind.Embedding,
            ["mxbai-rerank-large-v2"] = ModelKind.Rerank,
            ["pianissimo-sv"] = ModelKind.Transcription,
            ["pianissimo-sv-live"] = ModelKind.Realtime,
            ["qwen3.8-27b"] = ModelKind.Chat,
            ["qwen4-35b-a3b"] = ModelKind.Chat,
            ["sten-tts-1.7b"] = ModelKind.SpeechSynthesis,
            ["timestral-209m"] = ModelKind.Forecast,
            ["vemsa-diarization"] = ModelKind.Transcription,
        }.ShouldAllBe(pair => GdmModelKinds.FromId(pair.Key) == pair.Value);

    [Fact]
    public void Sek_prices_become_usd_and_duration_prices_become_per_minute()
    {
        var catalog = new GdmCatalog(
        [
            new("gemma", ["chatcompletion"], 1000, null, null, null, new(3.75m, 7.5m, null, null, null)),
            new("whisper", ["transcription"], null, null, null, null, new(null, null, 1.9m, null, null)),
            new("flux", ["image"], null, null, null, null, new(null, null, null, 0.4m, null)),
            new("docling", ["document"], null, null, null, null, new(null, null, null, null, 0.1m)),
        ]);

        var models = GdmPriceConverter.ToListModels(catalog, new GdmExchangeRate(10m));

        models["gemma"].Price.ShouldBe(new(0.375m, 0.75m));
        models["whisper"].Price!.AudioPerMinute.ShouldBe(0.0031666667m);
        models["flux"].Price!.PerMegapixel.ShouldBe(0.04m);
        models["docling"].Price!.PerPage.ShouldBe(0.01m);
        GdmPriceConverter.ToListPrice(catalog.Find("whisper")!.Price, 10m)!.ToRates().AudioPerMinuteUsd.ShouldBe(0.0031666667m);
    }

    [Fact]
    public void Gdm_catalogue_feeds_the_price_list_with_its_own_source_and_audio_duration()
    {
        var catalog = new GdmCatalog(
        [
            new("whisper", ["transcription"], null, null, null, null, new(null, null, 4.9m, null, null)),
            new("gemma", ["chatcompletion"], null, null, null, null, new(3.75m, 7.5m, null, null, null)),
        ]);
        var list = ModelList.Empty.WithProvider("gdm", GdmPriceConverter.ToListModels(catalog, new GdmExchangeRate(10m)));
        var provider = new ProviderAccount { Name = "gdm", BaseUrl = "https://ai.gdm.se/api/v1", Type = ProviderType.Gdm, AutoUpdatePrices = true };
        var model = new ModelDeployment { Name = "whisper", UpstreamModel = "whisper", Kind = ModelKind.Transcription, ProviderAccount = provider };

        list.Mode(model, updatesOn: true).ShouldBe(PriceMode.List);
        var listed = list.Find(provider, "whisper")!;
        listed.SourceLabel.ShouldBe("GDM public list: gdm/whisper");
        ModelList.Changed(null, listed.Price!)!.AudioPerMinuteUsd.ShouldBe(0.0081666667m);
        list.Find(provider, "gemma")!.Price.ShouldBe(new ListPrice(0.375m, 0.75m));
    }

    [Fact]
    public void Advanced_document_model_keeps_a_price_of_its_own_despite_the_upstream_docling_model()
    {
        var catalog = new GdmCatalog(
        [
            new("docling", ["document"], null, null, null, null, new(null, null, null, null, 0.1m)),
        ]);
        var list = ModelList.Empty.WithProvider("gdm", GdmPriceConverter.ToListModels(catalog, new GdmExchangeRate(10m)));
        var provider = new ProviderAccount { Name = "gdm", BaseUrl = "https://ai.gdm.se/api/v1", Type = ProviderType.Gdm, AutoUpdatePrices = true };
        var advanced = new ModelDeployment
        {
            Name = "docling-advanced",
            UpstreamModel = "docling",
            BaseModel = "docling-advanced",
            Kind = ModelKind.DocumentConversion,
            ProviderAccount = provider,
        };

        list.Mode(advanced, updatesOn: true).ShouldBe(PriceMode.Unlisted);
        list.Find(provider, advanced.ModelName).ShouldBeNull();
    }

    [Fact]
    public async Task Model_list_service_merges_gdm_and_converts_prices_at_the_configured_rate()
    {
        const string modelsDev = """{"anthropic":{"models":{}}}""";
        const string gdmJson = """
            {"data":[{"id":"gemma4-31b-it","description":"Gemma","types":["chatcompletion"],"context":"262 144","lifecycle":"production","retiresAt":null,"price":{"input":3.75,"output":7.5,"hour":null,"megapixel":null,"page":null}}]}
            """;
        var today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var gdmHandler = new FakeProvider(gdmJson);
        var factory = new FakeClientFactory(new Dictionary<string, HttpMessageHandler>
        {
            [ModelListService.HttpClientName] = new FakeProvider(modelsDev),
            [GdmCatalogService.HttpClientName] = gdmHandler,
            [RiksbankExchangeRateService.HttpClientName] = new FakeProvider($$"""{"date":"{{today}}","value":12.5}"""),
        });
        var options = Options.Create(new AdminOptions
        {
            PriceListUrl = "https://models.dev.test/api.json",
            GdmCatalogUrl = "https://gdm.test/api/model-status",
            GdmSekPerUsd = 10m,
        });
        using var gdm = new GdmCatalogService(factory, options, TimeProvider.System, NullLogger<GdmCatalogService>.Instance);
        using var riksbank = new RiksbankExchangeRateService(factory, options, TimeProvider.System, NullLogger<RiksbankExchangeRateService>.Instance);
        using (var unused = new ModelListService(factory, options, TimeProvider.System, NullLogger<ModelListService>.Instance, gdm, riksbank))
        {
            (await unused.GetAsync(Ct, reload: true)).Find("gdm-riksbank", "gemma4-31b-it")!.Price.ShouldBeNull();
            riksbank.Current.ShouldBeNull(); // no provider uses the rate, so Riksbanken is not asked
        }

        riksbank.InUse = true;
        using var list = new ModelListService(factory, options, TimeProvider.System, NullLogger<ModelListService>.Instance, gdm, riksbank);

        var models = await list.GetAsync(Ct, reload: true);

        var gemma = models.Find("gdm", "gemma4-31b-it")!;
        gemma.ContextWindow.ShouldBe(262144);
        gemma.Price.ShouldBe(new ListPrice(0.375m, 0.75m));
        gemma.SourceLabel.ShouldBe("GDM public list: gdm/gemma4-31b-it");
        var daily = models.Find("gdm-riksbank", "gemma4-31b-it")!;
        daily.Price.ShouldBe(new ListPrice(0.3m, 0.6m));
        daily.SourceLabel.ShouldBe($"GDM public list: gdm/gemma4-31b-it at 12.5 SEK/USD (Riksbank {today})");
        gdmHandler.LastRequest!.Headers.Contains("RSC").ShouldBeFalse(); // the JSON API is not asked for the page's payload
        riksbank.Current.ShouldBe(new GdmExchangeRate(12.5m, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task Gdm_discovery_uses_public_types_context_and_prices_and_keeps_all_models()
    {
        using var list = new FakeProvider("""
            {"data":[{"id":"gemma4-31b-it"},{"id":"vemsa-diarization"},{"id":"pianissimo-sv-live"},
                     {"id":"sten-tts-1.7b"},{"id":"docling"},{"id":"clef"},{"id":"timestral-209m"},{"id":"flux2-klein-9b"}]}
            """);
        var catalog = new GdmCatalog(
        [
            new("gemma4-31b-it", ["chatcompletion"], 262144, "Gemma", null, null, new(3.75m, 7.5m, null, null, null)),
            new("vemsa-diarization", ["transcription"], null, null, null, null, new(null, null, 4.9m, null, null)),
            new("pianissimo-sv-live", ["realtime"], null, null, null, null, new(null, null, 7m, null, null)),
            new("sten-tts-1.7b", ["speech"], null, null, null, null, new(null, null, 9m, null, null)),
            new("docling", ["document"], null, null, null, null, new(null, null, null, null, 0.1m)),
            new("clef", ["systemone"], null, null, null, null, new(2.4m, null, null, null, null)),
            new("timestral-209m", ["forecast"], null, null, null, null, new(0.95m, 9.5m, null, null, null)),
            new("flux2-klein-9b", ["chatcompletion", "image"], null, null, null, null, new(null, null, null, 0.4m, null)),
        ]);
        using var http = new HttpClient(list, disposeHandler: false);
        var provider = new ProviderAccount
        {
            Name = "gdm",
            BaseUrl = "https://ai.gdm.se/api/v1",
            Type = ProviderType.Gdm,
            AuthMode = ProviderAuthMode.Bearer,
            EncryptedCredential = Protector.Protect("secret"),
            Deployments = [new ModelDeployment { Name = "docling", UpstreamModel = "docling", Kind = ModelKind.DocumentConversion }],
        };

        var models = (await ModelDiscovery.DiscoverAsync(provider, http, Protector, true, Ct,
            new DiscoverySources(GdmCatalog: _ => Task.FromResult(catalog), GdmRate: new GdmExchangeRate(10m)))).Models.ToDictionary(m => m.Id);

        models.Count.ShouldBe(9); // GDM bills quality=advanced as docling-advanced, although it is not in /models.
        models[GdmModelKinds.AdvancedDocument].Kind.ShouldBe(ModelKind.DocumentConversion);
        models[GdmModelKinds.AdvancedDocument].UpstreamModel.ShouldBe("docling");
        models[GdmModelKinds.AdvancedDocument].BaseModel.ShouldBe(GdmModelKinds.AdvancedDocument);
        models[GdmModelKinds.AdvancedDocument].Price.ShouldBeNull();
        models[GdmModelKinds.AdvancedDocument].PriceSource!.ShouldContain("enter its per-page price");
        models[GdmModelKinds.AdvancedDocument].AlreadyAdded.ShouldBeFalse(); // shares upstream "docling", different billing model
        models["docling"].AlreadyAdded.ShouldBeTrue();
        models["gemma4-31b-it"].Kind.ShouldBe(ModelKind.Chat);
        models["gemma4-31b-it"].ContextWindow.ShouldBe(262144);
        models["gemma4-31b-it"].Price.ShouldBe(new PriceRates(0.375m, 0.375m, 0.75m));
        models["vemsa-diarization"].Kind.ShouldBe(ModelKind.Transcription);
        models["vemsa-diarization"].Price!.AudioPerMinuteUsd.ShouldBe(0.0081666667m);
        models["pianissimo-sv-live"].Kind.ShouldBe(ModelKind.Realtime);
        models["sten-tts-1.7b"].Kind.ShouldBe(ModelKind.SpeechSynthesis);
        models["docling"].Kind.ShouldBe(ModelKind.DocumentConversion);
        models["clef"].Kind.ShouldBe(ModelKind.Decision);
        models["timestral-209m"].Kind.ShouldBe(ModelKind.Forecast);
        models["flux2-klein-9b"].Kind.ShouldBe(ModelKind.Image);
    }

    private sealed class FakeProvider(string json) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class FakeClientFactory(IReadOnlyDictionary<string, HttpMessageHandler> handlers) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handlers[name], disposeHandler: false);
    }
}