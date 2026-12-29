using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.DataApi.Feeds;
using Fors.TestKit;

namespace Fors.DataApi.Tests;

public sealed class DataApiTests(DataApiFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Requests_need_a_valid_token_with_the_right_audience_and_permission()
    {
        (await fixture.Anonymous().GetAsync("/v1/usage/records", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await fixture.Client("usage.detail", audience: "someone-else").GetAsync("/v1/usage/records", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await fixture.Client("catalog.read usage.aggregate").GetAsync("/v1/usage/records", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await fixture.Client("usage.detail").GetAsync("/v1/security/audit", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await fixture.Client("catalog.read usage.detail").GetAsync("/v1/usage/records?limit=1", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        // Entra ID puts application permissions in a "roles" array.
        (await fixture.Client("security.read", claim: "roles").GetAsync("/v1/security/audit?limit=1", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_contract_is_served_only_where_it_is_turned_on()
    {
        foreach (var path in new[] { "/openapi/v1.json", "/scalar", "/" })
        {
            (await fixture.Anonymous().GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
        }

        await using var published = fixture.PublishingItsContract();
        using var client = published.CreateHttpsClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json", Ct));
        document.RootElement.GetProperty("paths").TryGetProperty("/v1/usage/records", out _).ShouldBeTrue();
        (await client.GetAsync("/v1/usage/records", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>A deployment does not serve its contract, so integrators read it in the repository.</summary>
    [Fact]
    public async Task The_contract_in_the_docs_is_the_one_the_service_describes()
    {
        await using var published = fixture.PublishingItsContract();
        using var client = published.CreateHttpsClient();
        var document = System.Text.Json.Nodes.JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", Ct))!.AsObject();
        document.Remove("servers"); // the address it was asked on
        var contract = document.ToJsonString(Indented).ReplaceLineEndings("\n") + "\n";
        var path = ContractFile();
        if (Environment.GetEnvironmentVariable("UPDATE_DATA_API_CONTRACT") == "1")
        {
            await File.WriteAllTextAsync(path, contract, Ct);
        }

        (File.Exists(path) ? (await File.ReadAllTextAsync(path, Ct)).ReplaceLineEndings("\n") : "")
            .ShouldBe(contract, "docs/openapi/data-api.json is out of date: run this test with UPDATE_DATA_API_CONTRACT=1 and commit the file.");
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string ContractFile([System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "docs", "openapi", "data-api.json"));

    [Fact]
    public async Task Usage_feed_pages_by_cursor_until_caught_up()
    {
        var start = await fixture.UsageCursorAsync();
        var department = Guid.NewGuid();
        await fixture.DbAsync(db => { db.UsageRecords.AddRange(Enumerable.Range(0, 5).Select(_ => DataApiFixture.Usage(department))); return db.SaveChangesAsync(Ct); });
        using var client = fixture.Client("usage.detail");

        var ids = new List<long>();
        var cursor = start.ToString(System.Globalization.CultureInfo.InvariantCulture);
        bool hasMore;
        var pages = 0;
        do
        {
            using var page = await ReadAsync(client, $"/v1/usage/records?after={cursor}&limit=2");
            var root = page.RootElement;
            ids.AddRange(root.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()));
            cursor = root.GetProperty("nextCursor").GetString()!;
            hasMore = root.GetProperty("hasMore").GetBoolean();
            pages++;
        }
        while (hasMore);

        ids.Count.ShouldBe(5);
        ids.ShouldBe(ids.Order().ToList());
        pages.ShouldBe(3);
        using var caughtUp = await ReadAsync(client, $"/v1/usage/records?after={cursor}");
        caughtUp.RootElement.GetProperty("items").GetArrayLength().ShouldBe(0);
        caughtUp.RootElement.GetProperty("nextCursor").GetString().ShouldBe(cursor);
    }

    [Fact]
    public async Task Feed_stops_at_a_row_that_has_not_settled()
    {
        var start = await fixture.UsageCursorAsync();
        var department = Guid.NewGuid();
        var settled = DataApiFixture.Usage(department);
        var committing = DataApiFixture.Usage(department, configure: u => u.RecordedAt = DateTimeOffset.UtcNow.AddMinutes(10));
        var after = DataApiFixture.Usage(department);
        await fixture.DbAsync(async db =>
        {
            foreach (var record in new[] { settled, committing, after })
            {
                db.UsageRecords.Add(record);
                await db.SaveChangesAsync(Ct);
            }

            return 0;
        });

        using var page = await ReadAsync(fixture.Client("usage.detail"), $"/v1/usage/records?after={start}");
        var items = page.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).ToList();
        items.ShouldBe([settled.Id]); // not `after`, although it has settled: the cursor must not pass `committing`
        page.RootElement.GetProperty("hasMore").GetBoolean().ShouldBeFalse();
        page.RootElement.GetProperty("nextCursor").GetString().ShouldBe(settled.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // Settle the row; the next poll continues where it stopped.
        await fixture.DbAsync(db => db.UsageRecords.Where(u => u.Id == committing.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.RecordedAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct));
        using var next = await ReadAsync(fixture.Client("usage.detail"), $"/v1/usage/records?after={settled.Id}");
        next.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).ShouldBe([committing.Id, after.Id]);
    }

    [Fact]
    public async Task Personal_data_categories_are_only_in_the_security_feed_by_default()
    {
        var start = await fixture.UsageCursorAsync();
        var department = Guid.NewGuid();
        var pii = DataApiFixture.Usage(department, configure: u => { u.PiiActionApplied = PiiPolicy.Redact; u.PiiCategories = "Email:1"; });
        var refused = DataApiFixture.Usage(department, configure: u => { u.ErrorCode = "model_not_allowed"; u.Outcome = RequestOutcome.Rejected; u.StatusCode = 403; });
        var tool = DataApiFixture.Usage(department, configure: u => { u.ErrorCode = "tool_not_allowed"; u.Outcome = RequestOutcome.Rejected; u.StatusCode = 403; });
        var ordinary = DataApiFixture.Usage(department);
        await fixture.DbAsync(db => { db.UsageRecords.AddRange(pii, refused, tool, ordinary); return db.SaveChangesAsync(Ct); });

        using var detail = await ReadAsync(fixture.Client("usage.detail"), $"/v1/usage/records?after={start}");
        var detailItems = detail.RootElement.GetProperty("items").EnumerateArray().ToList();
        detailItems.Count.ShouldBe(4);
        detailItems.ShouldAllBe(i => i.GetProperty("piiCategories").ValueKind == JsonValueKind.Null);
        detailItems[0].GetProperty("piiAction").GetString().ShouldBe("Redact");

        using var security = await ReadAsync(fixture.Client("security.read"), $"/v1/security/requests?after={start}");
        var securityItems = security.RootElement.GetProperty("items").EnumerateArray().ToList();
        securityItems.Select(i => i.GetProperty("id").GetInt64()).ShouldBe([pii.Id, refused.Id, tool.Id]);
        securityItems[0].GetProperty("piiCategories").GetString().ShouldBe("Email:1");
    }

    [Fact]
    public async Task Security_feed_does_not_read_records_that_do_not_belong_in_it_twice()
    {
        var start = await fixture.UsageCursorAsync();
        var department = Guid.NewGuid();
        var records = Enumerable.Range(0, 7).Select(i => DataApiFixture.Usage(department, configure: u => u.ErrorCode = i == 4 ? "model_not_allowed" : null)).ToArray();
        await AddOneByOneAsync(records);

        // Nothing in the first three records: an empty page, a cursor past them, and more to read.
        var first = await PageAsync(start, read: 3);
        (first.Items.Count, first.NextCursor, first.HasMore).ShouldBe((0, Cursor(records[2]), true));
        var second = await PageAsync(records[2].Id, read: 3);
        second.Items.Select(i => i.Id).ShouldBe([records[4].Id]);
        (second.NextCursor, second.HasMore).ShouldBe((Cursor(records[5]), true));
        var last = await PageAsync(records[5].Id, read: 3);
        (last.Items.Count, last.NextCursor, last.HasMore).ShouldBe((0, Cursor(records[6]), false));

        // The API itself: one page, and the next poll starts after the last record there is.
        using var page = await ReadAsync(fixture.Client("security.read"), $"/v1/security/requests?after={start}");
        page.RootElement.GetProperty("items").GetArrayLength().ShouldBe(1);
        page.RootElement.GetProperty("nextCursor").GetString().ShouldBe(Cursor(records[6]));
        page.RootElement.GetProperty("hasMore").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Security_feed_cursor_never_passes_a_record_that_has_not_settled_or_was_not_handed_out()
    {
        var start = await fixture.UsageCursorAsync();
        var department = Guid.NewGuid();
        UsageRecord Refused() => DataApiFixture.Usage(department, configure: u => u.ErrorCode = "model_not_allowed");
        UsageRecord[] records =
        [
            Refused(), Refused(), DataApiFixture.Usage(department),
            DataApiFixture.Usage(department, configure: u => u.RecordedAt = DateTimeOffset.UtcNow.AddMinutes(10)), Refused(),
        ];
        await AddOneByOneAsync(records);

        // A full page stops at its last item, although more was read.
        var full = await PageAsync(start, size: 1);
        full.Items.Select(i => i.Id).ShouldBe([records[0].Id]);
        (full.NextCursor, full.HasMore).ShouldBe((Cursor(records[0]), true));

        // The fourth has not settled: the cursor stays before it, and the fifth is not handed out yet.
        var waiting = await PageAsync(start);
        waiting.Items.Select(i => i.Id).ShouldBe([records[0].Id, records[1].Id]);
        (waiting.NextCursor, waiting.HasMore).ShouldBe((Cursor(records[2]), false));
        var still = await PageAsync(records[2].Id);
        (still.Items.Count, still.NextCursor, still.HasMore).ShouldBe((0, Cursor(records[2]), false));

        await fixture.DbAsync(db => db.UsageRecords.Where(u => u.Id == records[3].Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.RecordedAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct));
        (await PageAsync(records[2].Id)).Items.Select(i => i.Id).ShouldBe([records[4].Id]);
    }

    private static string Cursor(UsageRecord record) => record.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private Task<FeedPage<SecurityRequestItem>> PageAsync(long after, int size = 100, int read = 100) =>
        fixture.DbAsync(db => DataEndpoints.SecurityRequestsAsync(db, after, size, DateTimeOffset.UtcNow.AddSeconds(5), read, Ct));

    /// <summary>One save each, so that their ids are in this order.</summary>
    private Task<int> AddOneByOneAsync(UsageRecord[] records) => fixture.DbAsync(async db =>
    {
        foreach (var record in records)
        {
            db.UsageRecords.Add(record);
            await db.SaveChangesAsync(Ct);
        }

        return 0;
    });

    [Fact]
    public async Task Aggregates_use_local_days_and_hide_small_departments()
    {
        // 2020-03-15 in Stockholm (UTC+1). The last record is 23:30 UTC, i.e. 00:30 on the 16th locally.
        var large = new Department { Name = "Large dept", CostCenterCode = "AGG-" + Guid.NewGuid().ToString("N")[..8], CreatedAt = DateTimeOffset.UtcNow };
        var small = new Department { Name = "Small dept", CostCenterCode = "AGG-" + Guid.NewGuid().ToString("N")[..8], CreatedAt = DateTimeOffset.UtcNow };
        var day = new DateTimeOffset(2020, 3, 15, 10, 0, 0, TimeSpan.Zero);
        await fixture.DbAsync(db =>
        {
            db.Departments.AddRange(large, small);
            db.UsageRecords.AddRange(
                DataApiFixture.Usage(large.Id, at: day), DataApiFixture.Usage(large.Id, at: day), DataApiFixture.Usage(large.Id, at: day),
                DataApiFixture.Usage(small.Id, key: Guid.NewGuid(), at: day),
                DataApiFixture.Usage(large.Id, at: new DateTimeOffset(2020, 3, 15, 23, 30, 0, TimeSpan.Zero)));
            return db.SaveChangesAsync(Ct);
        });
        using var client = fixture.Client("usage.aggregate");

        using var daily = await ReadAsync(client, "/v1/usage/aggregate?from=2020-03-15&to=2020-03-15");
        var rows = daily.RootElement.GetProperty("items").EnumerateArray().ToList();
        var largeRow = rows.Single(r => r.GetProperty("departmentId").ValueKind != JsonValueKind.Null);
        largeRow.GetProperty("departmentId").GetGuid().ShouldBe(large.Id);
        largeRow.GetProperty("costCenterCode").GetString().ShouldBe(large.CostCenterCode);
        largeRow.GetProperty("requests").GetInt64().ShouldBe(3);
        largeRow.GetProperty("costUsd").GetDecimal().ShouldBe(0.45m);
        largeRow.TryGetProperty("costSek", out _).ShouldBeFalse();
        largeRow.GetProperty("period").GetString().ShouldBe("2020-03-15");
        var other = rows.Single(r => r.GetProperty("departmentId").ValueKind == JsonValueKind.Null);
        other.GetProperty("requests").GetInt64().ShouldBe(1);
        other.GetProperty("departmentName").ValueKind.ShouldBe(JsonValueKind.Null);
        daily.RootElement.GetRawText().ShouldNotContain(small.Id.ToString());

        using var monthly = await ReadAsync(client, "/v1/usage/aggregate?from=2020-03-01&to=2020-03-31&granularity=month");
        monthly.RootElement.GetProperty("items").EnumerateArray().Sum(r => r.GetProperty("requests").GetInt64()).ShouldBe(5);

        (await client.GetAsync("/v1/usage/aggregate?from=2020-01-01&to=2023-01-01", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Csv_has_a_header_cursor_headers_and_defused_formulas()
    {
        var start = await fixture.DbAsync(async db => await db.AuditLog.MaxAsync(a => (long?)a.Id) ?? 0);
        await fixture.DbAsync(db =>
        {
            db.AuditLog.Add(new AuditLogEntry { Timestamp = DateTimeOffset.UtcNow, Actor = "=HYPERLINK(\"x\")", Action = "create", EntityType = "VirtualKey", EntityId = "1" });
            return db.SaveChangesAsync(Ct);
        });

        using var response = await fixture.Client("security.read").GetAsync($"/v1/security/audit?after={start}&format=csv", Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/csv");
        response.Headers.GetValues("X-Next-Cursor").Single().ShouldNotBe(start.ToString(System.Globalization.CultureInfo.InvariantCulture));
        response.Headers.GetValues("X-Has-More").Single().ShouldBe("false");
        var lines = (await response.Content.ReadAsStringAsync(Ct)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].ShouldBe("id,timestamp,actor,action,entityType,entityId,details,recordedAt,actorName,actorRoles,actorDepartments,sourceAddress,sessionId,requestId,userAgent");
        lines.Length.ShouldBe(2);
        lines[1].ShouldContain(",\"'=HYPERLINK(\"\"x\"\")\",create,");
    }

    [Fact]
    public async Task Key_inventory_never_contains_secrets_and_reads_are_logged()
    {
        var team = new Team { Name = "Inventory " + Guid.NewGuid(), DepartmentId = Guid.NewGuid(), CreatedAt = DateTimeOffset.UtcNow };
        var key = new VirtualKey
        {
            Team = team, Name = "Inventory key", Prefix = "fors-sk-Inv1", KeyHash = new string('a', 64), EncryptedSecret = "encrypted-secret-value",
            CreatedAt = DateTimeOffset.UtcNow, RevokedAt = DateTimeOffset.UtcNow.AddDays(-1),
        };
        await fixture.DbAsync(db =>
        {
            db.Departments.Add(new Department { Id = team.DepartmentId, Name = "Inventory dept", CostCenterCode = "INV-" + Guid.NewGuid().ToString("N")[..8], CreatedAt = DateTimeOffset.UtcNow });
            db.VirtualKeys.Add(key);
            return db.SaveChangesAsync(Ct);
        });

        using var response = await ReadAsync(fixture.Client("security.read", client: "siem-connector"), "/v1/security/keys");
        var text = response.RootElement.GetRawText();
        text.ShouldNotContain(key.KeyHash);
        text.ShouldNotContain("encrypted-secret-value");
        var item = response.RootElement.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == key.Id);
        item.GetProperty("status").GetString().ShouldBe("Revoked");
        item.GetProperty("departmentId").GetGuid().ShouldBe(team.DepartmentId);

        fixture.Logs.Text.ShouldContain("Fors.Security|data.read|Data API client siem-connector read /v1/security/keys: status 200");
    }

    [Theory]
    [InlineData("SELECT \"KeyHash\" FROM \"VirtualKeys\"")]
    [InlineData("SELECT \"EncryptedSecret\" FROM \"VirtualKeys\"")]
    [InlineData("SELECT \"EncryptedCredential\" FROM \"ProviderAccounts\"")]
    [InlineData("SELECT \"BaseUrl\" FROM \"ProviderAccounts\"")]
    [InlineData("SELECT * FROM \"DataProtectionKeys\"")]
    [InlineData("SELECT \"CreatedBy\" FROM \"DataApiKeys\"")]
    [InlineData("UPDATE \"DataApiKeys\" SET \"RevokedAt\" = NULL")]
    [InlineData("UPDATE \"DataApiKeys\" SET \"Permissions\" = '{security.read}'")]
    [InlineData("INSERT INTO \"AuditLog\" (\"Timestamp\", \"Actor\", \"Action\", \"EntityType\") VALUES (now(), 'x', 'x', 'x')")]
    public async Task The_data_role_cannot_read_secrets_or_write(string sql)
    {
        await using var connection = new Npgsql.NpgsqlConnection(fixture.DataConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        var error = await Should.ThrowAsync<Npgsql.PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        error.SqlState.ShouldBe("42501"); // insufficient_privilege
    }

    [Fact]
    public async Task Responses_carry_the_security_headers()
    {
        using var feed = await fixture.Client("usage.detail").GetAsync("/v1/usage/records?limit=1", Ct);
        feed.StatusCode.ShouldBe(HttpStatusCode.OK);
        feed.Headers.GetValues("X-Frame-Options").Single().ShouldBe("DENY");
        feed.Headers.GetValues("X-Content-Type-Options").Single().ShouldBe("nosniff");
        feed.Headers.GetValues("Referrer-Policy").Single().ShouldBe("no-referrer");
        feed.Headers.CacheControl!.NoStore.ShouldBeTrue();
        feed.Headers.Contains("Server").ShouldBeFalse();

        // Outside /v1 (the contract) responses may be cached, but still may not be framed.
        await using var published = fixture.PublishingItsContract();
        using var client = published.CreateHttpsClient();
        using var contract = await client.GetAsync("/openapi/v1.json", Ct);
        contract.StatusCode.ShouldBe(HttpStatusCode.OK);
        contract.Headers.GetValues("X-Frame-Options").Single().ShouldBe("DENY");
        (contract.Headers.CacheControl?.NoStore ?? false).ShouldBeFalse();
    }

    [Theory]
    [InlineData("/v1/usage/records?limit=0", "'limit' must be between 1 and")]
    [InlineData("/v1/usage/records?after=abc", "'after' must be a cursor")]
    [InlineData("/v1/usage/records?format=xml", "'format' must be json, ndjson or csv.")]
    public async Task Invalid_parameters_are_answered_with_a_problem(string path, string detail)
    {
        using var response = await fixture.Client("usage.detail").GetAsync(path, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        response.Headers.GetValues("X-Frame-Options").Single().ShouldBe("DENY");
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        problem.RootElement.GetProperty("status").GetInt32().ShouldBe(400);
        problem.RootElement.GetProperty("detail").GetString()!.ShouldStartWith(detail);
    }

    [Theory]
    [InlineData("Month")]
    [InlineData("month")]
    [InlineData("DAY")]
    public async Task Aggregate_granularity_is_case_insensitive(string granularity)
    {
        using var response = await fixture.Client("usage.aggregate").GetAsync($"/v1/usage/aggregate?from=2020-01-01&to=2020-01-31&granularity={granularity}", Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("week")]
    [InlineData("1")]
    public async Task Unknown_aggregate_granularity_is_rejected(string granularity)
    {
        using var response = await fixture.Client("usage.aggregate").GetAsync($"/v1/usage/aggregate?from=2020-01-01&to=2020-01-31&granularity={granularity}", Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("'granularity' must be day or month.");
    }

    [Fact]
    public async Task Budget_limits_are_in_USD_only()
    {
        var budget = new Budget { Scope = BudgetScope.Team, ScopeId = Guid.NewGuid(), LimitUsd = 100m, Period = BudgetPeriod.Monthly, CreatedAt = DateTimeOffset.UtcNow };
        await fixture.DbAsync(db =>
        {
            db.Budgets.Add(budget);
            return db.SaveChangesAsync(Ct);
        });

        using var page = await ReadAsync(fixture.Client("catalog.read"), "/v1/catalog/budgets");
        var item = page.RootElement.GetProperty("items").EnumerateArray().Single(b => b.GetProperty("id").GetGuid() == budget.Id);
        item.GetProperty("limitUsd").GetDecimal().ShouldBe(100m);
        item.TryGetProperty("limitSek", out _).ShouldBeFalse();
    }

    private async Task<JsonDocument> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        return JsonDocument.Parse(body);
    }
}
