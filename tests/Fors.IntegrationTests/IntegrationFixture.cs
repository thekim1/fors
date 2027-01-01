extern alias Fake;
extern alias Gateway;
extern alias Migration;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;
using DotNet.Testcontainers.Builders;
using Fors.Domain.Keys;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Security;
using Fors.TestKit;

[assembly: AssemblyFixture(typeof(Fors.IntegrationTests.IntegrationFixture))]

namespace Fors.IntegrationTests;

public sealed class IntegrationFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();
    private static readonly string RedisPassword = TestSecrets.RandomHex();
    // The production ACL (deploy/redis/users.acl.example): the services connect as its restricted gateway user, so a command
    // that user may not run fails here as it would in production.
    private readonly RedisContainer _redis = new RedisBuilder("redis:8-alpine")
        .WithResourceMapping(Encoding.UTF8.GetBytes(RedisAcl(RedisPassword)), FilePath.Of("/etc/redis/users.acl"))
        .WithCommand("redis-server", "--aclfile", "/etc/redis/users.acl")
        .Build();
    private readonly string _pepper = TestSecrets.RandomHex();
    private WebApplicationFactory<Program> _admin = null!;
    private WebApplicationFactory<Gateway::Program> _gateway = null!;
    private WebApplicationFactory<Fake::Program> _fake = null!;
    public IServiceProvider GatewayServices => _gateway.Services;
    public string RedisHost => _redis.Hostname;
    public ushort RedisPort => _redis.GetMappedPublicPort(6379);

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync());
        await TestPostgres.MigrateAsync(_postgres.GetConnectionString());
        _fake = new FakeLlmFactory();
        _fake.UseKestrel(0);
        using var fakeClient = _fake.CreateClient();
        _gateway = new WebApplicationFactory<Gateway::Program>().WithWebHostBuilder(Configure);
        using (var scope = GatewayServices.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
            // The gateway creates no Data Protection keys (the admin API and migration service do); seeding encrypts with one.
            scope.ServiceProvider.GetRequiredService<IKeyManager>().CreateNewKey(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(90));
            var seeder = new Migration::Fors.MigrationService.DevSeeder(
                Options.Create(new Migration::Fors.MigrationService.SeedOptions
                {
                    Enabled = true, FakeLlmUrl = fakeClient.BaseAddress!.ToString().TrimEnd('/') + "/v1",
                }),
                scope.ServiceProvider.GetRequiredService<CredentialProtector>(),
                scope.ServiceProvider.GetRequiredService<KeySecretProtector>(),
                scope.ServiceProvider.GetRequiredService<VirtualKeyHasher>(),
                TimeProvider.System,
                NullLogger<Migration::Fors.MigrationService.DevSeeder>.Instance);
            await seeder.SeedAsync(db, CancellationToken.None);
        }
        _admin = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            Configure(b);
            b.UseSetting("Oidc:Authority", "https://identity.invalid");
            b.UseSetting("Admin:RequestsPerMinute", "10000");
            // Every admin request is the same administrator; no headers needed.
            b.ConfigureTestServices(services => services.AddHeaderAuthentication(o =>
            {
                o.DefaultRole = "gateway-admin";
                o.Subject = "integration-user";
                o.Name = "Integration";
            }));
        });
    }

    private void Configure(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:gatewaydb", _postgres.GetConnectionString());
        builder.UseSetting("ConnectionStrings:redis", _redis.GetConnectionString() + ",user=gateway,password=" + RedisPassword);
        builder.UseSetting("Security:KeyPepper", _pepper);
        builder.UseSetting("Gateway:KeyCacheSeconds", "60");
        builder.UseSetting("Gateway:CatalogCacheSeconds", "60");
        builder.UseSetting("Gateway:DefaultOutputTokenEstimate", "32");
    }

    public async Task<HttpClient> AdminAsync()
    {
        return await _admin.CreateHttpsClient().WithXsrfTokenAsync();
    }

    public HttpClient GatewayClient(string secret)
    {
        var client = _gateway.CreateHttpsClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", secret);
        return client;
    }

    /// <summary>
    /// Another gateway on the same database, Redis and fake provider, whose network to them goes through <paramref name="postgres"/> and
    /// <paramref name="redis"/>, so a test can cut it.
    /// </summary>
    public WebApplicationFactory<Gateway::Program> GatewayBehind(CuttableProxy postgres, CuttableProxy redis, params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Gateway::Program>().WithWebHostBuilder(b =>
        {
            Configure(b);
            b.UseSetting("ConnectionStrings:gatewaydb", new Npgsql.NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Host = "127.0.0.1", Port = postgres.Port, Timeout = 3 }.ConnectionString);
            b.UseSetting("ConnectionStrings:redis", $"127.0.0.1:{redis.Port},user=gateway,password={RedisPassword},abortConnect=false");
            foreach (var (key, value) in settings)
            {
                b.UseSetting(key, value);
            }
        });

    public CuttableProxy PostgresProxy() => new(_postgres.Hostname, _postgres.GetMappedPublicPort(5432));

    public CuttableProxy RedisProxy() => new(RedisHost, RedisPort);

    public Task<System.Net.WebSockets.WebSocket> GatewayRealtimeAsync(string secret, string model, string path = "/v1/realtime")
    {
        var client = _gateway.Server.CreateWebSocketClient();
        client.ConfigureRequest = request => request.Headers.Authorization = "Bearer " + secret;
        return client.ConnectAsync(new Uri($"ws://localhost{path}?model={Uri.EscapeDataString(model)}"), TestContext.Current.CancellationToken);
    }

    public async Task<(Guid Id, string Secret)> KeyAsync(HttpClient admin, int? requestsPerMinute = null)
    {
        await TestClock.InOneBudgetDayAsync(); // every test starts with a key; none runs across a budget period change
        using var departments = await admin.GetAsync("/api/departments");
        var department = (await ReadAsync(departments)).AsArray()[0]!["id"]!.GetValue<Guid>();
        using var teamResponse = await admin.PostAsJsonAsync("/api/teams", new { departmentId = department, name = Guid.NewGuid().ToString("N") });
        var team = (await ReadAsync(teamResponse))["id"]!.GetValue<Guid>();
        using var keyResponse = await admin.PostAsJsonAsync("/api/keys", new
        {
            teamId = team, name = "Integration", allowedModels = Array.Empty<string>(),
            allowedResidencies = Array.Empty<string>(), piiPolicy = "RerouteToOnPrem", requestsPerMinute,
        });
        var result = await ReadAsync(keyResponse);
        return (result["key"]!["id"]!.GetValue<Guid>(), result["secret"]!.GetValue<string>());
    }

    public static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    public Task FlushAsync() =>
        GatewayServices.GetRequiredService<Gateway::Fors.Gateway.Usage.UsageWriter>()
            .FlushAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _admin.DisposeAsync();
        await _gateway.DisposeAsync();
        await _fake.DisposeAsync();
        await _redis.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private static string RedisAcl(string password)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "deploy", "redis", "users.acl.example");
            if (File.Exists(path))
            {
                return File.ReadAllText(path).Replace("#REPLACE_WITH_SHA256_PASSWORD_HASH", ">" + password, StringComparison.Ordinal);
            }
        }

        throw new FileNotFoundException("deploy/redis/users.acl.example not found above the test output directory.");
    }

    /// <summary>A class of its own, since the factory that <c>WithWebHostBuilder</c> returns ignores the port and listens on 5000.</summary>
    private sealed class FakeLlmFactory : WebApplicationFactory<Fake::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Testing");
    }
}
