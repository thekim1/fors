using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Fors.Infrastructure.Security;

public static class OperationsSignature
{
    public const string Path = "/health/operations";

    /// <summary>POST: sends a test alert to the alert webhook.</summary>
    public const string AlertTestPath = "/health/operations/alert-test";
    public const string TimestampHeader = "x-fors-ops-timestamp";
    public const string SignatureHeader = "x-fors-ops-signature";

    /// <summary>The method and path are part of it, so a signature for reading the status cannot be used to send anything.</summary>
    public static string Sign(string pepper, long timestamp, string method = "GET", string path = Path) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(pepper),
            Encoding.UTF8.GetBytes("Fors.Operations.v1\n" + method + "\n" + path + "\n" + timestamp.ToString(CultureInfo.InvariantCulture))));

    public static bool Verify(string pepper, string timestamp, string signature, DateTimeOffset now, string method = "GET", string path = Path)
    {
        var seconds = now.ToUnixTimeSeconds();
        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ||
            value < seconds - 30 || value > seconds + 30 || signature.Length != 64)
        {
            return false;
        }
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(signature), Encoding.ASCII.GetBytes(Sign(pepper, value, method, path)));
    }
}

/// <summary>
/// The gateway's usage writer: queued records, the batch being written, the last successful write, failures in a row,
/// and <c>JournaledBatches</c>, batches the database refused that the usage journal holds until it takes them.
/// </summary>
public sealed record UsageWriterStatus(int QueueDepth, int Capacity, int InFlightRecords, DateTimeOffset? LastWriteAt, int ConsecutiveFailures,
    int JournaledBatches = 0);

/// <summary>Whether <c>Gateway:AlertWebhookUrl</c> is set, and its format. Never the address, which can hold a secret.</summary>
public sealed record AlertWebhookStatus(bool Configured, string Format);

/// <summary>A test alert's outcome. <c>StatusCode</c>: the receiver's answer; null when it did not answer.</summary>
public sealed record AlertTestResult(bool Configured, bool Delivered, int? StatusCode);

/// <summary><c>Alerts</c> is null from a gateway before 0.16.0.</summary>
public sealed record GatewayOperationsStatus(string Status, string Version, UsageWriterStatus UsageWriter, AlertWebhookStatus? Alerts = null);
