using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Fors.AdminApi.Tests;

/// <summary>What rotating a key does to the expiry of the new key and to the end of the old one.</summary>
public sealed class KeyRotationTests(AdminFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A key that expires in a day, which is long after the test and well before every new date in it.</summary>
    private async Task<(Guid Id, DateTimeOffset ExpiresAt)> KeyAsync(HttpClient client)
    {
        var (_, team, _) = await fixture.OrganisationAsync(client);
        var expiresAt = new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date, TimeSpan.Zero).AddDays(2);
        using var response = await client.PostAsJsonAsync("/api/keys", new
        {
            teamId = team, name = "Rotated", expiresAt, allowedModels = Array.Empty<string>(), allowedResidencies = Array.Empty<string>(), piiPolicy = "Off",
        }, Ct);
        return ((await AdminFixture.ReadAsync(response, HttpStatusCode.Created))["key"]!["id"]!.GetValue<Guid>(), expiresAt);
    }

    private static async Task<JsonNode> RotateAsync(HttpClient client, Guid id, object body, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = await client.PostAsJsonAsync($"/api/keys/{id}/rotate", body, Ct);
        return await AdminFixture.ReadAsync(response, status);
    }

    [Fact]
    public async Task A_key_that_expires_soon_is_rotated_into_one_with_a_later_date()
    {
        using var client = await fixture.ClientAsync();
        var (id, expiresAt) = await KeyAsync(client);

        var rotated = await RotateAsync(client, id, new { mode = "Grace7Days", expiresAt = "2098-05-20T21:59:59Z" });

        rotated["key"]!["expiresAt"]!.GetValue<DateTimeOffset>().ShouldBe(new DateTimeOffset(2098, 5, 20, 21, 59, 59, TimeSpan.Zero));
        var previous = rotated["previousKey"]!;
        previous["expiresAt"]!.GetValue<DateTimeOffset>().ShouldBe(expiresAt); // the old key keeps its own
        previous["status"]!.GetValue<string>().ShouldBe("InGracePeriod");
        var created = rotated["key"]!["createdAt"]!.GetValue<DateTimeOffset>();
        (previous["graceUntil"]!.GetValue<DateTimeOffset>() - created).ShouldBe(TimeSpan.FromDays(7), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task A_key_says_who_made_it_by_name_and_so_does_the_one_that_replaces_it()
    {
        using var client = await fixture.ClientAsync();
        var (id, _) = await KeyAsync(client);
        var recorded = (await client.GetFromJsonAsync<JsonNode>("/api/audit?pageSize=200", Ct))!["items"]!.AsArray()
            .First(e => e!["entityId"]?.GetValue<string>() == id.ToString())!["actorName"]!.GetValue<string>();

        var key = await client.GetFromJsonAsync<JsonNode>($"/api/keys/{id}", Ct);
        key!["createdByName"]!.GetValue<string>().ShouldBe(recorded);
        key["createdBy"]!.GetValue<string>().ShouldNotBe(recorded);

        var rotated = await RotateAsync(client, id, new { mode = "Grace7Days" });
        rotated["key"]!["createdByName"]!.GetValue<string>().ShouldBe(recorded);
    }

    [Fact]
    public async Task Scripts_that_send_only_a_mode_or_nothing_get_what_they_did_before()
    {
        using var client = await fixture.ClientAsync();
        var (first, expiresAt) = await KeyAsync(client);

        var rotated = await RotateAsync(client, first, new { });

        rotated["previousKey"]!["status"]!.GetValue<string>().ShouldBe("Revoked");
        rotated["key"]!["expiresAt"]!.GetValue<DateTimeOffset>().ShouldBe(expiresAt);
    }

    [Fact]
    public async Task The_new_key_can_be_without_an_expiry_but_not_expire_in_the_past()
    {
        using var client = await fixture.ClientAsync();
        var (id, _) = await KeyAsync(client);

        (await RotateAsync(client, id, new { expiresAt = "2020-01-01T00:00:00Z" }, HttpStatusCode.BadRequest))["errors"]!["expiresAt"].ShouldNotBeNull();
        (await RotateAsync(client, id, new { expiresAt = "2098-01-01T00:00:00Z", neverExpires = true }, HttpStatusCode.BadRequest))["errors"].ShouldNotBeNull();

        // Neither refusal touched the key.
        var rotated = await RotateAsync(client, id, new { mode = "Grace24Hours", neverExpires = true });
        rotated["key"]!["expiresAt"].ShouldBeNull();
    }
}
