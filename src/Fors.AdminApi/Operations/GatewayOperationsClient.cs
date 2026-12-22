using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Fors.Infrastructure.Security;

namespace Fors.AdminApi.Operations;

public sealed partial class GatewayOperationsClient(
    IHttpClientFactory clients, IOptions<GatewayLinkOptions> gateway, IOptions<GatewaySecurityOptions> security,
    TimeProvider time, ILogger<GatewayOperationsClient> logger)
{
    public const string HttpClientName = "gateway-operations";

    public async Task<GatewayOperationsStatus?> ReadAsync(CancellationToken ct)
    {
        var status = await SendAsync<GatewayOperationsStatus>(HttpMethod.Get, OperationsSignature.Path, TimeSpan.FromSeconds(5), ct);
        if (status is null)
        {
            return null;
        }

        if (status.Status is not ("Healthy" or "Degraded" or "Unhealthy") || string.IsNullOrWhiteSpace(status.Version) ||
            status.UsageWriter is null || status.UsageWriter.QueueDepth < 0 || status.UsageWriter.Capacity < 1 ||
            status.UsageWriter.QueueDepth > status.UsageWriter.Capacity || status.UsageWriter.InFlightRecords < 0 ||
            status.UsageWriter.ConsecutiveFailures < 0)
        {
            LogUnavailable(logger, "Invalid operations response");
            return null;
        }

        return status;
    }

    /// <summary>Lets the gateway send a test alert; null when it could not be asked. The gateway itself gives the receiver 5 seconds.</summary>
    public Task<AlertTestResult?> TestAlertAsync(CancellationToken ct) =>
        SendAsync<AlertTestResult>(HttpMethod.Post, OperationsSignature.AlertTestPath, TimeSpan.FromSeconds(10), ct);

    private async Task<T?> SendAsync<T>(HttpMethod method, string path, TimeSpan timeout, CancellationToken ct)
        where T : class
    {
        var address = gateway.Value.OperationsAddress;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "https")
        {
            LogUnavailable(logger, "Missing HTTPS operations address");
            return null;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        try
        {
            using var request = new HttpRequestMessage(method, new Uri(uri, path));
            var timestamp = time.GetUtcNow().ToUnixTimeSeconds();
            request.Headers.Add(OperationsSignature.TimestampHeader, timestamp.ToString(CultureInfo.InvariantCulture));
            request.Headers.Add(OperationsSignature.SignatureHeader, OperationsSignature.Sign(security.Value.KeyPepper, timestamp, method.Method, path));
            using var client = clients.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, deadline.Token);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(deadline.Token);
        }
        catch (HttpRequestException)
        {
            LogUnavailable(logger, "HTTP or TLS failure");
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            LogUnavailable(logger, "Probe timed out");
            return null;
        }
        catch (JsonException)
        {
            LogUnavailable(logger, "Invalid operations JSON");
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gateway operations unavailable: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);
}
