using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Fors.AdminApi.Handbook;
using Microsoft.Extensions.DependencyInjection;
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
    [InlineData("rotera nyckeln")]
    [InlineData("rotate a key")]
    public async Task Every_role_searches_it_in_either_language(string query)
    {
        using var client = await fixture.ClientAsync("team-admin");
        using var response = await client.PostAsJsonAsync("/api/handbook/search", new { q = query }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var hits = (await response.Content.ReadFromJsonAsync<List<HandbookSearchHit>>(AdminFixture.JsonOptions, Ct))!;

        hits.ShouldContain(h => h.Path == "pages/keys.md", string.Join('\n', hits));
        hits.Count.ShouldBeLessThanOrEqualTo(HandbookSearch.MaxHits);
        hits.ShouldAllBe(h => h.Excerpt.Length > 0 && h.Excerpt.Length < 200);
    }

    [Theory]
    [InlineData("nycklarna", "pages/keys.md", null)]
    [InlineData("how do I rotate the key?", "pages/keys.md", "replace-a-key")]
    [InlineData("key_revoked", "pages/keys.md", "replace-a-key")]
    [InlineData("revoked", "pages/keys.md", "replace-a-key")]
    [InlineData("budget", "pages/budgets.md", null)]
    [InlineData("postgres", "operations/runbook.md", "backup")]
    [InlineData("the", "pages/budgets.md", null)]
    public void The_search_puts_the_section_about_the_words_first(string query, string path, string? anchor)
    {
        var hit = SearchThreePages(query)[0];
        (hit.Path, hit.Anchor).ShouldBe((path, anchor));
    }

    [Theory]
    [InlineData("kan inte logga in", "pages/settings-sign-in.md", null)]
    [InlineData("budgeten är slut", "pages/budgets.md", null)]
    [InlineData("modellen syns inte", "pages/catalog.md", null)]
    [InlineData("lägga till team", "pages/organisation.md", null)]
    [InlineData("byta logotyp", "pages/settings-branding.md", null)]
    [InlineData("routing rule does not apply", "pages/routing-rules.md", "a-rule-does-not-apply")]
    public void A_problem_in_the_words_of_the_handbook_is_found_first(string query, string path, string? anchor)
    {
        var hits = fixture.Services.GetRequiredService<HandbookSearch>().Search(query);
        (hits[0].Path, hits[0].Anchor).ShouldBe((path, anchor), string.Join('\n', hits));
    }

    [Fact]
    public void The_search_leaves_out_what_shares_little_with_the_words() =>
        SearchThreePages("back up the postgres file to dollars").ShouldHaveSingleItem().Anchor.ShouldBe("backup");

    private static IReadOnlyList<HandbookSearchHit> SearchThreePages(string query)
    {
        var root = Directory.CreateTempSubdirectory("handbook").FullName;
        try
        {
            Write("pages/keys.md", "---\nalso: [nyckel, nycklar]\n---\n# Keys\n\nThe keys of applications.\n\n## Replace a key\n\nRotate it. The old one then gets `key_revoked`.\n\n## Related\n\nA budget limits a key.\n");
            Write("pages/budgets.md", "# Budgets\n\nThe limits in dollars.\n\n## Who sees it\n\nAdmins.\n");
            Write("operations/runbook.md", "# Runbook\n\nTo run it.\n\n## Backup\n\nBack up Postgres. A key file is not in the backup, and a budget is.\n");
            return new HandbookSearch(new HandbookBundle(root, NullLogger<HandbookBundle>.Instance)).Search(query);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        void Write(string file, string text)
        {
            var target = Path.Combine(root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, text);
        }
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
