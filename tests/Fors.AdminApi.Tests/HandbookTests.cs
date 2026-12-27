using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Fors.AdminApi.Handbook;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fors.AdminApi.Tests;

public class HandbookTests(AdminFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("gateway-admin")]
    [InlineData("department-admin")]
    [InlineData("viewer")]
    [InlineData("team-admin")]
    public async Task Every_role_reads_the_handbook(string role)
    {
        using var client = await fixture.ClientAsync(role);
        var index = (await client.GetFromJsonAsync<HandbookIndex>("/api/handbook", AdminFixture.JsonOptions, Ct))!;

        var keys = index.Files.Single(f => f.Path == "pages/keys.md");
        (keys.Source, keys.Title).ShouldBe(("handbook/pages/keys.md", "Keys"));
        keys.Also.ShouldContain("nyckel");
        index.Files.ShouldContain(f => f.Path == "operations/runbook.md" && f.Source == "docs/runbook.md" && f.Title == "Operational runbook");
        index.Version.ShouldNotBeNullOrEmpty();

        using var page = await client.GetAsync("/api/handbook/files/pages/keys.md", Ct);
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        page.Content.Headers.ContentType!.ToString().ShouldBe("text/markdown; charset=utf-8");
        page.Headers.GetValues("Content-Security-Policy").ShouldBe(["default-src 'none'; sandbox"]);
        var bytes = await page.Content.ReadAsByteArrayAsync(Ct);
        Convert.ToHexStringLower(SHA256.HashData(bytes)).ShouldBe(keys.Sha256);
    }

    [Fact]
    public async Task Nobody_reads_it_without_a_role()
    {
        using var anonymous = await fixture.ClientAsync(role: null);
        using var noRole = await fixture.ClientAsync("somebody");
        foreach (var path in new[] { "/api/handbook", "/api/handbook/files/pages/keys.md" })
        {
            using var refused = await anonymous.GetAsync(path, Ct);
            refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            using var forbidden = await noRole.GetAsync(path, Ct);
            forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }
    }

    [Theory]
    [InlineData("README.md")] // for writers
    [InlineData("operations/adr.md")] // for those who develop Fors
    [InlineData("operations/local-development.md")]
    [InlineData("pages/KEYS.md")]
    [InlineData("..%2Fappsettings.json")]
    [InlineData("pages/..%2F..%2Fappsettings.json")]
    [InlineData("%2Fetc%2Fpasswd")]
    public async Task Only_its_own_files_are_served(string path)
    {
        using var client = await fixture.ClientAsync();
        using var response = await client.GetAsync("/api/handbook/files/" + path, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("nyckeln fungerar inte", "pages/keys.md")]
    [InlineData("rotera nyckel", "pages/keys.md")]
    [InlineData("rotate a key", "pages/keys.md")]
    [InlineData("vilka roller finns det", "reference/roles.md")]
    [InlineData("circuit open", "reference/attention.md")]
    [InlineData("no_eligible_provider", "pages/keys.md")]
    public async Task The_search_finds_a_page_in_either_language(string query, string expected)
    {
        using var client = await fixture.ClientAsync("team-admin");
        using var response = await client.PostAsJsonAsync("/api/handbook/search", new { q = query }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var hits = (await response.Content.ReadFromJsonAsync<List<HandbookSearchHit>>(AdminFixture.JsonOptions, Ct))!;

        hits[0].Path.ShouldBe(expected, string.Join('\n', hits));
        hits.Count.ShouldBeLessThanOrEqualTo(HandbookSearch.MaxHits);
        hits.ShouldAllBe(h => h.Excerpt.Length > 0 && h.Excerpt.Length < 200);
    }

    [Theory]
    [InlineData("", HttpStatusCode.BadRequest)]
    [InlineData("   ", HttpStatusCode.BadRequest)]
    [InlineData("?!", HttpStatusCode.OK)]
    [InlineData("qwertyzxcv", HttpStatusCode.OK)]
    public async Task A_search_without_a_match_is_empty_and_one_without_words_is_refused(string query, HttpStatusCode status)
    {
        using var client = await fixture.ClientAsync();
        using var response = await client.PostAsJsonAsync("/api/handbook/search", new { q = query }, Ct);
        response.StatusCode.ShouldBe(status);
        if (status == HttpStatusCode.OK)
        {
            (await response.Content.ReadFromJsonAsync<List<HandbookSearchHit>>(AdminFixture.JsonOptions, Ct)).ShouldBeEmpty();
        }
    }

    [Fact]
    public void A_page_is_read_in_the_sections_Help_shows()
    {
        var page = HandbookPage.Parse(
            "---\r\ntitle: X\r\nalso: [nyckel, api key]\r\n---\r\n\r\n# Keys & *more*\r\n\r\nIntro with a [link](x.md).\r\n\r\n## Why is *New key* gone?\r\n\r\n" +
            "| A | B |\r\n|---|---|\r\n| `key_expired` | b |\r\n\r\n```\r\n# no heading\r\n```\r\n\r\n## Related\r\n\r\n- One\r\n\r\n## Related\r\n");

        page.Title.ShouldBe("Keys & more");
        page.Also.ShouldBe(["nyckel", "api key"]);
        page.Sections.ShouldBe([
            new("Keys & more", null, "Intro with a link."),
            new("Why is New key gone?", "why-is-new-key-gone", "A B key_expired b # no heading"),
            new("Related", "related", "One"),
            new("Related", "related-1", ""),
        ]);
    }

    [Fact]
    public void Without_files_there_is_an_empty_handbook()
    {
        var bundle = new HandbookBundle(Path.Combine(AppContext.BaseDirectory, "no-such-folder"), NullLogger<HandbookBundle>.Instance);
        bundle.Index.Files.ShouldBeEmpty();
        new HandbookSearch(bundle).Search("key").ShouldBeEmpty();
    }
}
