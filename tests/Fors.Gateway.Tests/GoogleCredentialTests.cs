using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Google;
using Fors.TestKit;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Time.Testing;

namespace Fors.Gateway.Tests;

/// <summary>Google service accounts, the access tokens they are exchanged for, and what Google's errors mean.</summary>
public sealed class GoogleCredentialTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_service_account_signs_for_an_access_token()
    {
        var credential = TestGoogleKey.Create(out var publicKey);
        using var provider = new FakeProvider(new FakeTimeProvider(Start));
        (await provider.Http.GoogleTokens.GetAsync(credential, Ct)).ShouldBe(("google-token", null));

        var sent = provider.TokenRequests.ShouldHaveSingleItem();
        sent.Address.AbsoluteUri.ShouldBe("https://oauth2.googleapis.com/token");
        var form = QueryHelpers.ParseQuery(sent.Text);
        form["grant_type"].ToString().ShouldBe("urn:ietf:params:oauth:grant-type:jwt-bearer");
        var parts = form["assertion"].ToString().Split('.');
        Part(parts[0]).ToJsonString().ShouldBe("""{"alg":"RS256","typ":"JWT","kid":"0123456789abcdef"}""");
        Part(parts[1]).ToJsonString().ShouldBe($$"""
            {"iss":"{{TestGoogleKey.ClientEmail}}","scope":"https://www.googleapis.com/auth/cloud-platform","aud":"https://oauth2.googleapis.com/token","iat":{{Start.ToUnixTimeSeconds()}},"exp":{{Start.ToUnixTimeSeconds() + 3600}}}
            """);
        using var rsa = RSA.Create(publicKey);
        rsa.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).ShouldBeTrue();

        static JsonNode Part(string part) => JsonNode.Parse(Base64Url.DecodeFromChars(part))!;
    }

    /// <summary>A key file from elsewhere must not decide where the assertion goes: it is as good as a password.</summary>
    [Fact]
    public async Task The_address_in_the_key_file_is_never_used()
    {
        var credential = JsonNode.Parse(TestGoogleKey.Create())!.AsObject();
        credential["token_uri"] = "https://attacker.example/token";
        using var provider = new FakeProvider();
        (await provider.Http.GoogleTokens.GetAsync(credential.ToJsonString(), Ct)).Failure.ShouldBeNull();
        provider.TokenRequests.ShouldHaveSingleItem().Address.Host.ShouldBe("oauth2.googleapis.com");
        provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_token_is_kept_and_renewed_before_it_ends()
    {
        var time = new FakeTimeProvider(Start);
        var credential = TestGoogleKey.Create();
        using var provider = new FakeProvider(time);
        var tokens = provider.Http.GoogleTokens;
        var number = 0;
        provider.TokenAnswer = () => Token($"token-{++number}");

        (await tokens.GetAsync(credential, Ct)).Token.ShouldBe("token-1");
        time.Advance(TimeSpan.FromMinutes(45));
        (await tokens.GetAsync(credential, Ct)).Token.ShouldBe("token-1");
        provider.TokenRequests.Count.ShouldBe(1);

        // The last ten minutes: the old token is still given while a new one is on its way.
        time.Advance(TimeSpan.FromMinutes(6));
        (await tokens.GetAsync(credential, Ct)).Token.ShouldBe("token-1");
        await Eventually(async () => (await tokens.GetAsync(credential, Ct)).Token == "token-2");
        provider.TokenRequests.Count.ShouldBe(2);

        // Another key has a token of its own.
        (await tokens.GetAsync(TestGoogleKey.Create(), Ct)).Token.ShouldBe("token-3");
    }

    [Fact]
    public async Task A_renewal_that_fails_changes_nothing_while_the_token_works()
    {
        var time = new FakeTimeProvider(Start);
        var credential = TestGoogleKey.Create();
        using var provider = new FakeProvider(time);
        var tokens = provider.Http.GoogleTokens;
        (await tokens.GetAsync(credential, Ct)).Token.ShouldBe("google-token");

        provider.TokenAnswer = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        time.Advance(TimeSpan.FromMinutes(52));
        for (var i = 0; i < 20; i++)
        {
            (await tokens.GetAsync(credential, Ct)).Token.ShouldBe("google-token");
        }

        provider.TokenRequests.Count.ShouldBeLessThanOrEqualTo(2); // not one try for every request

        time.Advance(TimeSpan.FromMinutes(10)); // now the token has ended
        var (token, failure) = await tokens.GetAsync(credential, Ct);
        token.ShouldBeNull();
        failure!.Kind.ShouldBe(FailureKind.Transient);
        failure.Reason.ShouldBe("http_503:google_token");
    }

    [Fact]
    public async Task Many_requests_at_once_wait_for_one_token()
    {
        var credential = TestGoogleKey.Create();
        using var release = new ManualResetEventSlim();
        using var provider = new FakeProvider();
        provider.TokenAnswer = () =>
        {
            release.Wait(TimeSpan.FromSeconds(10), Ct);
            return Token("token");
        };
        using var gone = new CancellationTokenSource();
        var tokens = provider.Http.GoogleTokens;
        var cancelled = tokens.GetAsync(credential, gone.Token).AsTask();
        var waiting = Enumerable.Range(0, 20).Select(_ => tokens.GetAsync(credential, Ct).AsTask()).ToList();
        await gone.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => cancelled); // a client that leaves ends only its own wait
        release.Set();
        (await Task.WhenAll(waiting)).ShouldAllBe(result => result.Token == "token");
        provider.TokenRequests.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(400, """{"error":"invalid_grant","error_description":"Invalid grant: account not found"}""", ProviderFailureCause.CredentialRejected, "google_token:invalid_grant")]
    [InlineData(401, """{"error":"invalid_client"}""", ProviderFailureCause.CredentialRejected, "google_token:invalid_client")]
    [InlineData(400, """{"error":"<script> something the log must not have"}""", ProviderFailureCause.CredentialRejected, "google_token:http_400")]
    [InlineData(400, "no json", ProviderFailureCause.CredentialRejected, "google_token:http_400")]
    [InlineData(429, "{}", ProviderFailureCause.RateLimited, "http_429:google_token")]
    [InlineData(500, "{}", ProviderFailureCause.ServerError, "http_500:google_token")]
    [InlineData(200, "{}", ProviderFailureCause.InvalidAnswer, "google_token:invalid_answer")]
    [InlineData(200, "<html>", ProviderFailureCause.InvalidAnswer, "google_token:invalid_answer")]
    public async Task Without_a_token_the_request_is_not_sent(int status, string body, ProviderFailureCause cause, string reason)
    {
        using var provider = new FakeProvider { AuthMode = ProviderAuthMode.GoogleServiceAccount, Credential = TestGoogleKey.Create() };
        provider.TokenAnswer = () => new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) };
        var failure = (await provider.SendAsync(ProviderType.VertexAI, "https://aiplatform.googleapis.com/v1/projects/p/locations/global", "gemini-4-flash", GatewayEndpoint.ChatCompletions, """{"messages":[]}""")).Failure();
        failure.Cause.ShouldBe(cause);
        failure.Reason.ShouldBe(reason);
        failure.CanFallBack.ShouldBeTrue();
        provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_connection_that_fails_is_worth_another_try()
    {
        using var provider = new FakeProvider { TokenAnswer = () => throw new HttpRequestException(HttpRequestError.NameResolutionError, "no such host") };
        var (_, failure) = await provider.Http.GoogleTokens.GetAsync(TestGoogleKey.Create(), Ct);
        failure!.Cause.ShouldBe(ProviderFailureCause.ConnectionFailed);
        failure.Reason.ShouldBe("connection_error:google_token:NameResolutionError");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AIzaSyExampleApiKey")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"type":"authorized_user","client_id":"x","client_secret":"y","refresh_token":"z"}""")]
    [InlineData("""{"type":"external_account","audience":"//iam.googleapis.com/projects/1/locations/global/workloadIdentityPools/x"}""")]
    [InlineData("""{"type":"service_account","client_email":"a@b","private_key":"-----BEGIN PRIVATE KEY-----\nnot a key\n-----END PRIVATE KEY-----\n"}""")]
    [InlineData("""{"type":"service_account","client_email":"a@b"}""")]
    public async Task Anything_but_a_service_accounts_key_is_not_a_credential(string? credential)
    {
        GoogleServiceAccountKey.TryParse(credential, out _).ShouldBeFalse();
        using var provider = new FakeProvider();
        (await provider.Http.GoogleTokens.GetAsync(credential, Ct)).Failure.ShouldBe(ProviderFailure.CredentialInvalid);
        provider.TokenRequests.ShouldBeEmpty();
    }

    [Fact]
    public void Only_what_is_used_of_a_key_is_stored()
    {
        var original = TestGoogleKey.Create();
        GoogleServiceAccountKey.TryParse(original, out var key).ShouldBeTrue();
        key!.ClientEmail.ShouldBe(TestGoogleKey.ClientEmail);
        key.ProjectId.ShouldBe("my-project");
        key.ToString()!.ShouldNotContain("PRIVATE");

        var stored = JsonNode.Parse(key.ToCredential())!.AsObject();
        stored.Select(p => p.Key).ShouldBe(["type", "project_id", "private_key_id", "private_key", "client_email"]);
        GoogleServiceAccountKey.TryParse(key.ToCredential(), out var again).ShouldBeTrue();
        again!.ToCredential().ShouldBe(key.ToCredential());
    }

    /// <summary>Answers seen from Google, or in its documentation.</summary>
    [Theory]
    [InlineData(400, """[{"error":{"code":400,"message":"Please pass a valid API key","status":"INVALID_ARGUMENT"}}]""", ProviderFailureCause.CredentialRejected, "authentication_error")]
    [InlineData(400, """[{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"API_KEY_INVALID","domain":"googleapis.com"}]}}]""", ProviderFailureCause.CredentialRejected, "authentication_error")]
    [InlineData(401, """{"error":{"code":401,"message":"Request had invalid authentication credentials.","status":"UNAUTHENTICATED"}}""", ProviderFailureCause.CredentialRejected, "authentication_error")]
    [InlineData(403, """{"error":{"code":403,"message":"Permission 'aiplatform.endpoints.predict' denied","status":"PERMISSION_DENIED","details":[{"reason":"IAM_PERMISSION_DENIED"}]}}""", ProviderFailureCause.AccessDenied, "permission_error")]
    [InlineData(403, """{"error":{"code":403,"message":"This API method requires billing to be enabled.","status":"PERMISSION_DENIED","details":[{"reason":"BILLING_DISABLED"}]}}""", ProviderFailureCause.OutOfCredit, "invalid_request_error")]
    [InlineData(400, """[{"error":{"code":400,"message":"User location is not supported for the API use.","status":"FAILED_PRECONDITION"}}]""", ProviderFailureCause.AccessDenied, "permission_error")]
    [InlineData(404, """[{"error":{"code":404,"message":"models/x is not found","status":"NOT_FOUND"}}]""", ProviderFailureCause.ModelNotFound, "not_found_error")]
    [InlineData(429, """[{"error":{"code":429,"message":"You exceeded your current quota","status":"RESOURCE_EXHAUSTED"}}]""", ProviderFailureCause.RateLimited, "rate_limit_error")]
    [InlineData(503, """[{"error":{"code":503,"message":"The model is overloaded.","status":"UNAVAILABLE"}}]""", ProviderFailureCause.ServerError, "api_error")]
    [InlineData(400, """[{"error":{"code":400,"message":"Unknown name \"Please pass a valid API key\": Cannot find field.","status":"INVALID_ARGUMENT"}}]""", ProviderFailureCause.RequestRejected, "invalid_request_error")]
    public void An_error_has_the_cause_Google_means(int status, string body, ProviderFailureCause cause, string type)
    {
        var failure = GoogleErrors.Failure(status, body, TimeSpan.FromSeconds(1));
        failure.Cause.ShouldBe(cause);
        failure.StatusCode.ShouldBe(status);
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(1));
        JsonNode.Parse(failure.Body!)!["error"]!["type"]!.GetValue<string>().ShouldBe(type);
    }

    [Theory]
    [InlineData("""{"type":"error","error":{"type":"invalid_request_error","message":"max_tokens: Field required"}}""")] // Claude on Vertex AI
    [InlineData("<html>")]
    [InlineData("")]
    public void An_error_in_another_shape_stays_as_it_is(string body) => GoogleErrors.Failure(400, body, null).Body.ShouldBe(body);

    private static HttpResponseMessage Token(string token) => new(HttpStatusCode.OK) { Content = new StringContent($$"""{"access_token":"{{token}}","expires_in":3600}""") };

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 500 && !await condition(); i++)
        {
            await Task.Delay(10, Ct);
        }

        (await condition()).ShouldBeTrue();
    }
}
