using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace Fors.Gateway.Tests;

/// <summary>
/// The names from before the rename to Fors (0.11 and earlier) were accepted up to 0.15 and are gone
/// (docs/upgrade-guide.md): keys <c>ume-sk-…</c>, the headers <c>x-ume-*</c>, <c>/v1/ume/context</c>, the model facts
/// under <c>ume</c> and the stream cost comment <c>: ume-cost-usd=…</c>.
/// </summary>
public sealed class OldNameTests(GatewayFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_key_from_before_the_rename_is_refused()
    {
        var key = await fixture.CreateKeyAsync(oldPrefix: true);
        key.Secret.ShouldStartWith("ume-sk-");

        using var response = await fixture.SendAsync(key);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Headers_are_only_read_and_written_under_their_fors_names()
    {
        var route = await fixture.CreateRouteAsync("eu/ok", "onprem/ok");
        var key = await fixture.CreateKeyAsync();

        using var response = await fixture.SendAsync(key, route, headers: new Dictionary<string, string> { ["x-ume-max-residency"] = "OnPrem" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("x-fors-residency").Single().ShouldBe("Eu");
        response.Headers.Select(h => h.Key).ShouldNotContain(name => name.StartsWith("x-ume-", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_old_context_path_is_not_served()
    {
        var key = await fixture.CreateKeyAsync();

        using var response = await GetAsync(key, "/v1/ume/context");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_model_facts_are_listed_only_under_fors()
    {
        var key = await fixture.CreateKeyAsync();

        using var response = await GetAsync(key, "/v1/models");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var data = (JsonArray)JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["data"]!;
        data.ShouldNotBeEmpty();
        foreach (var model in data)
        {
            model!["fors"].ShouldNotBeNull();
            model.AsObject().ContainsKey("ume").ShouldBeFalse();
        }
    }

    [Fact]
    public async Task The_old_stream_cost_header_asks_for_nothing()
    {
        var key = await fixture.CreateKeyAsync();

        using var response = await fixture.SendAsync(key, stream: true, includeUsage: true, headers: new Dictionary<string, string> { ["x-ume-stream-cost"] = "1" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync(Ct);
        text.ShouldNotContain("cost-usd=");
    }

    private async Task<HttpResponseMessage> GetAsync(TestKey key, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Secret);
        return await fixture.Client.SendAsync(request, Ct);
    }
}
