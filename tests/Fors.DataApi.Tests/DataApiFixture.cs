using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;
using Fors.TestKit;

[assembly: AssemblyFixture(typeof(Fors.DataApi.Tests.DataApiFixture))]
// Feeds read the whole table from a cursor; one test at a time keeps each test's rows contiguous.
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]

namespace Fors.DataApi.Tests;

/// <summary>Real Postgres and real JWT validation; tokens are signed with a key the API is configured to trust.</summary>
public sealed class DataApiFixture : IAsyncLifetime
{
    public const string Issuer = "https://identity.test/realms/fors";
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().WithDatabase("gatewaydb").Build();
    private readonly SymmetricSecurityKey _signingKey = new(RandomNumberGenerator.GetBytes(32));
    private WebApplicationFactory<Program> _factory = null!;
    public IServiceProvider Services => _factory.Services;
    public string DataConnectionString { get; private set; } = string.Empty;
    public CapturingLoggerProvider Logs { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        await using (var owner = OwnerContext())
        {
            await owner.Database.MigrateAsync();
            // The API runs as the production read-only role with the real grants, so a query that touches a column
            // the role may not read (a key hash, a provider credential) fails these tests.
            await owner.Database.ExecuteSqlRawAsync("CREATE ROLE fors_gateway NOLOGIN; CREATE ROLE fors_admin NOLOGIN; CREATE ROLE fors_data LOGIN PASSWORD 'data-test';");
            await owner.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(RepoFile("deploy", "postgres", "app-roles.sql")));
        }

        var dataConnection = DataConnectionString = new Npgsql.NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Username = "fors_data", Password = "data-test" }.ConnectionString;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:gatewaydb", dataConnection);
            builder.UseSetting("DataApi:Authority", Issuer);
            builder.UseSetting("DataApi:SettleSeconds", "0");
            builder.UseSetting("DataApi:MinimumGroupSize", "2");
            // Revocation in the tests takes effect at once; production caches keys for DataApi:KeyCacheSeconds.
            builder.UseSetting("DataApi:KeyCacheSeconds", "0");
            builder.ConfigureLogging(logging => logging.AddProvider(Logs));
            builder.ConfigureTestServices(services =>
            {
                // With DataApi:SettleSeconds 0 the feeds' cutoff is the host's "now", and a row just written got its
                // RecordedAt from the database's clock: a few milliseconds of skew between the two (Docker Desktop)
                // left it unsettled and the feed empty. The API's clock runs a few seconds ahead instead, so a row
                // written by the test has always settled; the tests' own times are minutes apart.
                services.AddSingleton<TimeProvider>(new AheadTimeProvider(TimeSpan.FromSeconds(5)));
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
                {
                    // No metadata download: the issuer and key are given directly.
                    o.Configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                    o.Configuration.SigningKeys.Add(_signingKey);
                    o.TokenValidationParameters.ValidIssuer = Issuer;
                    o.TokenValidationParameters.IssuerSigningKey = _signingKey;
                });
            });
        });
    }

    /// <summary>A context with the database owner's rights, for migrations and test data.</summary>
    public GatewayDbContext OwnerContext() => TestPostgres.Context(_postgres.GetConnectionString());

    private static string RepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(Path.Combine(parts));
    }

    /// <summary>The service with its OpenAPI document and reference turned on, as in local runs.</summary>
    public WebApplicationFactory<Program> PublishingItsContract() =>
        _factory.WithWebHostBuilder(builder => builder.UseSetting("DataApi:PublishApiReference", "true"));

    /// <summary>A client whose permissions are in <paramref name="claim"/>: "scope" (space-separated) or "roles" (Entra ID style).</summary>
    public HttpClient Client(string permissions, string claim = "scope", string audience = "fors-data-api", string client = "etl-test")
    {
        var http = _factory.CreateHttpsClient();
        var claims = new Dictionary<string, object> { ["azp"] = client };
        claims[claim] = claim == "scope" ? permissions : permissions.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = audience, Expires = DateTime.UtcNow.AddMinutes(5), Claims = claims,
            Subject = new ClaimsIdentity([new Claim("sub", "service-account-" + client)]),
            SigningCredentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256),
        });
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    /// <summary>A client that presents a Data API key, in the Authorization header (Bearer) or in X-Api-Key.</summary>
    public HttpClient KeyClient(string key, bool apiKeyHeader = false)
    {
        var http = _factory.CreateHttpsClient();
        if (apiKeyHeader)
        {
            http.DefaultRequestHeaders.Add("X-Api-Key", key);
        }
        else
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return http;
    }

    /// <summary>Stores a new Data API key and returns it with its plaintext.</summary>
    public async Task<(DataApiKey Key, string Secret)> CreateKeyAsync(string[] permissions, Action<DataApiKey>? configure = null)
    {
        await TestClock.InOneBudgetDayAsync(); // aggregates count per day in Stockholm
        var generated = Domain.Keys.DataApiKeyHasher.Generate();
        var key = new DataApiKey { Name = "integration-" + Guid.NewGuid().ToString("N")[..8], Prefix = generated.Prefix, KeyHash = generated.Hash, Permissions = [.. permissions], CreatedAt = DateTimeOffset.UtcNow };
        configure?.Invoke(key);
        await DbAsync(db => { db.DataApiKeys.Add(key); return db.SaveChangesAsync(TestContext.Current.CancellationToken); });
        return (key, generated.PlainText);
    }

    public HttpClient Anonymous() => _factory.CreateHttpsClient(allowAutoRedirect: true);

    public async Task<T> DbAsync<T>(Func<GatewayDbContext, Task<T>> work)
    {
        await using var db = OwnerContext();
        return await work(db);
    }

    /// <summary>The highest usage record id so far: a test reads its own rows from here.</summary>
    public Task<long> UsageCursorAsync() => DbAsync(async db => await db.UsageRecords.MaxAsync(u => (long?)u.Id) ?? 0);

    public static UsageRecord Usage(Guid department, Guid? key = null, DateTimeOffset? at = null, Action<UsageRecord>? configure = null)
    {
        var record = new UsageRecord
        {
            RequestId = Guid.NewGuid().ToString("N"), Timestamp = at ?? DateTimeOffset.UtcNow, VirtualKeyId = key ?? Guid.NewGuid(),
            TeamId = Guid.NewGuid(), DepartmentId = department, Endpoint = GatewayEndpoint.ChatCompletions, RequestedModel = "fors/chat",
            InputTokens = 100, OutputTokens = 20, CostUsd = 0.15m, StatusCode = 200, Outcome = RequestOutcome.Success,
        };
        configure?.Invoke(record);
        return record;
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _postgres.DisposeAsync();
    }
}

/// <summary>The system clock, <paramref name="ahead"/> later (see the fixture's test services).</summary>
internal sealed class AheadTimeProvider(TimeSpan ahead) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + ahead;
}
