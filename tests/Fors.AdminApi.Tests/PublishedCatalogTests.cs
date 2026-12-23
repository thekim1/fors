using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Fors.Infrastructure.Auditing;

namespace Fors.AdminApi.Tests;

/// <summary>What key holders read about models, and a list the admin UI keeps by hand.</summary>
public class PublishedCatalogTests(AdminFixture fixture)
{
    [Fact]
    public async Task The_catalogue_says_what_a_model_is_called_for_and_every_price_it_has()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = await fixture.ClientAsync();
        // Not from now: a clock that steps back would leave the models without a price.
        const string From = "2026-01-01T00:00:00Z";
        var suffix = Guid.NewGuid().ToString("N")[..8];
        using var providerResponse = await client.PostAsJsonAsync("/api/providers", new
        {
            name = "all-" + suffix, displayName = "Serves everything", type = "OpenAICompatible", baseUrl = "https://all.example.se/v1", residency = "Eu", authMode = "None",
            capabilities = new[] { "ChatCompletions", "Streaming", "Embeddings", "Images", "AudioTranscriptions", "Realtime" }, timeoutSeconds = 30, isEnabled = true,
        }, ct);
        var providerId = (await AdminFixture.ReadAsync(providerResponse, HttpStatusCode.Created))["id"]!.GetValue<Guid>();

        async Task<Guid> ModelAsync(string name, string kind, object price)
        {
            using var response = await client.PostAsJsonAsync("/api/models", new { providerId, name = name + suffix, upstreamModel = name, kind, isEnabled = true, price }, ct);
            return (await AdminFixture.ReadAsync(response, HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        }

        await ModelAsync("embed-", "Embedding", new { inputPerMillionUsd = 1, cachedInputPerMillionUsd = 1, outputPerMillionUsd = 0, effectiveFrom = From });
        var cheap = await ModelAsync("whisper-", "Transcription", new { inputPerMillionUsd = 0, cachedInputPerMillionUsd = 0, outputPerMillionUsd = 0, audioPerMinuteUsd = 0.003, effectiveFrom = From });
        var dear = await ModelAsync("whisper2-", "Transcription", new { inputPerMillionUsd = 0, cachedInputPerMillionUsd = 0, outputPerMillionUsd = 0, audioPerMinuteUsd = 0.006, effectiveFrom = From });
        using var routeResponse = await client.PostAsJsonAsync("/api/routes", new
        {
            name = "speech-" + suffix, kind = "Transcription", isEnabled = true,
            targets = new[] { new { modelId = cheap, priority = 0, weight = 1 }, new { modelId = dear, priority = 1, weight = 1 } },
        }, ct);
        await AdminFixture.ReadAsync(routeResponse, HttpStatusCode.Created);

        using var response = await client.GetAsync("/api/catalog", ct);
        var catalog = await AdminFixture.ReadAsync(response);
        var embed = catalog["models"]!.AsArray().Single(m => m!["name"]!.GetValue<string>().EndsWith("embed-" + suffix, StringComparison.Ordinal))!;
        embed["capabilities"]!.AsArray().Select(c => c!.GetValue<string>()).ShouldBe(["Embeddings"]);
        var route = catalog["routes"]!.AsArray().Single(r => r!["name"]!.GetValue<string>() == "speech-" + suffix)!;
        route["capabilities"]!.AsArray().Select(c => c!.GetValue<string>()).ShouldBe(["Streaming", "AudioTranscriptions", "AudioTranslations", "Realtime"], ignoreOrder: true);
        route["price"]!["audioPerMinuteUsd"]!.GetValue<decimal>().ShouldBe(0.006m);
    }

    [Fact]
    public async Task The_audit_log_can_be_filtered_by_everything_it_records()
    {
        var types = await File.ReadAllTextAsync(TypesFile(), TestContext.Current.CancellationToken);
        var listed = Regex.Match(types, @"AUDIT_ENTITIES = \[(.*?)\]", RegexOptions.Singleline).Groups[1].Value;

        Regex.Matches(listed, "'(\\w+)'").Select(m => m.Groups[1].Value).ShouldBe(
            typeof(AuditEntities).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetRawConstantValue()!), ignoreOrder: true);
    }

    private static string TypesFile([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "src", "admin-ui", "src", "api", "types.ts"));
}
