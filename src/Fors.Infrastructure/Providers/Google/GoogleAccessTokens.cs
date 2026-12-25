using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fors.Domain;

namespace Fors.Infrastructure.Providers.Google;

/// <summary>
/// Access tokens for Google Cloud service accounts. A token is valid for an hour and is renewed in the background before it ends, so
/// that only the first request of an instance waits for one. Neither the key nor a token is ever logged or stored.
/// </summary>
public sealed class GoogleAccessTokens(HttpClient http, TimeProvider time)
{
    /// <summary>
    /// Always this address, whatever <c>token_uri</c> says in the key: the assertion is as good as a password for a few minutes, and a key file from
    /// elsewhere must not decide where it goes.
    /// </summary>
    public static readonly Uri TokenAddress = new("https://oauth2.googleapis.com/token");

    private const string Scope = "https://www.googleapis.com/auth/cloud-platform";
    private const int MaxAnswerBytes = 64 * 1024;

    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan ExchangeTimeout = TimeSpan.FromSeconds(20);

    /// <summary>A token is renewed this long before it ends, and no longer used at all in its last minute.</summary>
    private static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan UnusableBefore = TimeSpan.FromMinutes(1);

    /// <summary>How long a renewal that failed is left alone while the old token still works.</summary>
    private static readonly TimeSpan RenewalPause = TimeSpan.FromSeconds(30);

    /// <summary>By the hash of the credential, so that a changed key gets its own token and no key is kept here.</summary>
    private readonly ConcurrentDictionary<string, Account> _accounts = new(StringComparer.Ordinal);

    /// <summary>
    /// The token for <paramref name="credential"/>, or why there is none. One exchange at a time for each key; a caller that is cancelled does not
    /// cancel it for the others.
    /// </summary>
    public async ValueTask<(string? Token, ProviderFailure? Failure)> GetAsync(string? credential, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(credential))
        {
            return (null, ProviderFailure.CredentialInvalid);
        }

        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(credential)));
        var account = _accounts.GetOrAdd(id, static _ => new Account());
        var now = time.GetUtcNow();
        var current = account.Token;
        if (current is not null && now < current.RenewAt)
        {
            return (current.Value, null);
        }

        Task<Exchanged> exchange;
        lock (account)
        {
            current = account.Token; // another request may have renewed it since
            if (current is not null && now < current.RenewAt)
            {
                return (current.Value, null);
            }

            if (account.Exchange is not { IsCompleted: false })
            {
                if (current is null || now >= current.EndsAt || now >= account.NextRenewal)
                {
                    account.NextRenewal = now + RenewalPause;
                    account.Exchange = Task.Run(() => ExchangeAsync(account, credential), CancellationToken.None);
                    RemoveEnded(now);
                }
            }

            exchange = account.Exchange!;
        }

        if (current is not null && now < current.EndsAt)
        {
            return (current.Value, null); // the renewal goes on behind this request
        }

        var result = await exchange.WaitAsync(cancellationToken);
        return (result.Token, result.Failure);
    }

    /// <summary>Exchanges a signed assertion for a token. Never throws: several requests may be waiting, or none.</summary>
    private async Task<Exchanged> ExchangeAsync(Account account, string credential)
    {
        if (!GoogleServiceAccountKey.TryParse(credential, out var key))
        {
            return new Exchanged(null, ProviderFailure.CredentialInvalid);
        }

        var now = time.GetUtcNow();
        try
        {
            using var timeout = new CancellationTokenSource(ExchangeTimeout);
            using var form = new FormUrlEncodedContent(
            [
                new("grant_type", "urn:ietf:params:oauth:grant-type:jwt-bearer"),
                new("assertion", key.CreateAssertion(Scope, TokenAddress.AbsoluteUri, now, Lifetime)),
            ]);
            using var response = await http.PostAsync(TokenAddress, form, timeout.Token);
            await response.Content.LoadIntoBufferAsync(MaxAnswerBytes, timeout.Token);
            var body = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                return new Exchanged(null, Refused((int)response.StatusCode, body));
            }

            using var document = JsonDocument.Parse(body);
            if (Text(document.RootElement, "access_token") is not { } token)
            {
                return new Exchanged(null, new ProviderFailure(502, ProviderFailureCause.InvalidAnswer, "google_token:invalid_answer"));
            }

            var seconds = document.RootElement.TryGetProperty("expires_in", out var expires) && expires.ValueKind == JsonValueKind.Number && expires.TryGetInt32(out var lifetime) && lifetime > 0
                ? lifetime
                : (int)Lifetime.TotalSeconds;
            var ends = now + TimeSpan.FromSeconds(seconds) - UnusableBefore;
            account.Token = new AccessToken(token, ends - RenewBefore > now ? ends - RenewBefore : ends, ends);
            return new Exchanged(token, null);
        }
        catch (OperationCanceledException)
        {
            return new Exchanged(null, new ProviderFailure(504, ProviderFailureCause.Timeout, "google_token:timeout"));
        }
        catch (HttpRequestException ex)
        {
            return new Exchanged(null, new ProviderFailure(502, ProviderFailureCause.ConnectionFailed, $"connection_error:google_token:{ex.HttpRequestError}"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException or CryptographicException)
        {
            return new Exchanged(null, new ProviderFailure(502, ProviderFailureCause.InvalidAnswer, "google_token:invalid_answer"));
        }
    }

    /// <summary>
    /// <c>{"error":"invalid_grant","error_description":…}</c>: the service account or its key is deleted or disabled, or the clock is wrong.
    /// Anything else in the 400s is a refusal too; the rest passes.
    /// </summary>
    private static ProviderFailure Refused(int status, byte[] body)
    {
        var cause = status switch
        {
            408 or 429 => ProviderFailureCause.RateLimited,
            >= 500 => ProviderFailureCause.ServerError,
            _ => ProviderFailureCause.CredentialRejected,
        };
        string? error = null;
        try
        {
            using var document = JsonDocument.Parse(body);
            error = Text(document.RootElement, "error");
        }
        catch (JsonException)
        {
        }

        // Google's code for the refusal, never its description. A 5xx keeps its status in front, which makes it worth another try.
        return cause != ProviderFailureCause.CredentialRejected
            ? new ProviderFailure(status, cause, $"http_{status}:google_token")
            : new ProviderFailure(401, cause, error is { Length: <= 40 } && error.All(c => char.IsAsciiLetterLower(c) || c == '_') ? $"google_token:{error}" : $"google_token:http_{status}");
    }

    /// <summary>Forgets the accounts whose token has ended, which are those of changed or deleted keys.</summary>
    private void RemoveEnded(DateTimeOffset now)
    {
        foreach (var (id, account) in _accounts)
        {
            if (account.Token is { } token && now > token.EndsAt + Lifetime)
            {
                _accounts.TryRemove(id, out _);
            }
        }
    }

    private static string? Text(JsonElement owner, string name) =>
        owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private sealed class Account
    {
        private AccessToken? _token;

        public AccessToken? Token
        {
            get => Volatile.Read(ref _token);
            set => Volatile.Write(ref _token, value);
        }

        /// <summary>The latest exchange, finished or under way. Read and set under the account's lock.</summary>
        public Task<Exchanged>? Exchange { get; set; }

        public DateTimeOffset NextRenewal { get; set; }
    }

    private sealed class AccessToken(string value, DateTimeOffset renewAt, DateTimeOffset endsAt)
    {
        public string Value { get; } = value;
        public DateTimeOffset RenewAt { get; } = renewAt;
        public DateTimeOffset EndsAt { get; } = endsAt;
    }

    private sealed class Exchanged(string? token, ProviderFailure? failure)
    {
        public string? Token { get; } = token;
        public ProviderFailure? Failure { get; } = failure;
    }
}
