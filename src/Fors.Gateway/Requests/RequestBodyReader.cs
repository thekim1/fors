using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Fors.Domain;
using Fors.Domain.ContentGuard;
using Fors.Gateway.Forms;
using Fors.Infrastructure.Providers;

namespace Fors.Gateway.Requests;

/// <summary>
/// A client's request: a JSON object, or the form fields of an upload with its files. Both stay in memory until the last
/// attempt is done; <see cref="Dispose"/> returns their pooled buffers.
/// </summary>
/// <param name="Body">The JSON object or the form fields.</param>
/// <param name="Length">The bytes that count as text in the token estimate.</param>
/// <param name="Upload">The files of an upload; null for a JSON body.</param>
internal sealed record RequestBody(JsonObject Body, long Length, UploadedFiles? Upload = null) : IDisposable
{
    /// <summary>JSON bodies this large are walked for images even when the key allows all files (see <see cref="FindAttachments"/>).</summary>
    private const long InspectBytes = 32 * 1024;

    /// <summary>What <see cref="Body"/> reads its values from; null for an upload.</summary>
    public PooledJson? Json { get; init; }

    /// <summary>The memory the body is counted for.</summary>
    public BodyMemory.Hold? Memory { get; init; }

    /// <summary>
    /// The files in the request. A JSON body is walked when <paramref name="policy"/> restricts files, and when it is large, so
    /// inline images do not count as text in the token estimate.
    /// </summary>
    public AttachmentScan FindAttachments(AttachmentPolicy policy) =>
        Upload is not null ? new AttachmentScan(Upload.Kind, Upload.Kind == AttachmentKinds.Image ? Upload.Files.Count(f => !f.IsMask) : 0, 0)
        : policy != AttachmentPolicy.Allowed || Length >= InspectBytes ? AttachmentScanner.Inspect(Body)
        : default;

    /// <summary>
    /// Returns the buffer of a JSON body before the request ends: a stream can last for minutes and does not need the prompt.
    /// <see cref="Body"/> cannot be read afterwards (<see cref="ObjectDisposedException"/>).
    /// </summary>
    public void ReleaseJson()
    {
        if (Json is not null)
        {
            Json.Dispose();
            Memory?.Dispose();
        }
    }

    public void Dispose()
    {
        Json?.Dispose();
        Upload?.Dispose();
        Memory?.Dispose();
    }
}

/// <summary>A parsed document and the pooled buffer it reads from, which <see cref="Dispose"/> returns.</summary>
internal sealed class PooledJson(JsonDocument document, byte[] pooled) : IDisposable
{
    private byte[]? _pooled = pooled;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _pooled, null) is { } buffer)
        {
            // First, so that a late reader gets an exception and never another request's bytes.
            document.Dispose();
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

/// <summary>Reads a request in its endpoint's <see cref="RequestFormat"/>.</summary>
public sealed class RequestBodyReader(IOptionsMonitor<GatewayOptions> options, BodyMemory memory)
{
    /// <summary>The request, or the error to refuse it with. Its memory counts for <paramref name="keyId"/>.</summary>
    internal async Task<(RequestBody? Request, GatewayError? Error)> ReadAsync(HttpContext http, RequestFormat format, Guid keyId, CancellationToken ct)
    {
        var hold = memory.For(keyId);
        var kept = false;
        try
        {
            var (request, error) = await ReadAsync(http, format, hold, ct);
            kept = request is not null;
            return (request, error);
        }
        finally
        {
            if (!kept)
            {
                hold.Dispose();
            }
        }
    }

    private async Task<(RequestBody? Request, GatewayError? Error)> ReadAsync(HttpContext http, RequestFormat format, BodyMemory.Hold hold, CancellationToken ct)
    {
        if (UploadRules.For(format) is not { } rules)
        {
            return http.Request.HasJsonContentType() ? await ReadJsonAsync(http.Request, hold, ct) : (null, GatewayError.JsonRequired);
        }

        var (fields, files, error) = await MultipartFormReader.ReadAsync(http.Request, rules, AllowBodyOf(http, rules.MaxBytes(options.CurrentValue)), hold, ct);

        // Only the form fields count as text: audio is estimated by its length, pictures per picture and documents per page.
        return error is not null ? (null, error) : (new RequestBody(fields!, fields!.ToJsonString().Length, files) { Memory = hold }, null);
    }

    /// <summary>Raises the server's request body limit to an upload endpoint's own, and returns it.</summary>
    private static long AllowBodyOf(HttpContext http, long maxBytes)
    {
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeLimit)
        {
            sizeLimit.MaxRequestBodySize = maxBytes;
        }

        return maxBytes;
    }

    /// <summary>Reads the body into one pooled buffer and parses it.</summary>
    private async Task<(RequestBody? Request, GatewayError? Error)> ReadJsonAsync(HttpRequest request, BodyMemory.Hold hold, CancellationToken ct)
    {
        try
        {
            var maxBodyBytes = options.CurrentValue.MaxRequestBodyBytes;
            if (request.ContentLength > maxBodyBytes)
            {
                throw new BadHttpRequestException("Request body exceeds configured limit.", StatusCodes.Status413PayloadTooLarge);
            }

            // Read into one pooled buffer. It grows as the bytes arrive, so a Content-Length alone takes no memory. The parsed tree reads its values from it, so the request
            // keeps it (PooledJson) instead of copying a large prompt to the large object heap.
            var buffer = ArrayPool<byte>.Shared.Rent((int)Math.Clamp(request.ContentLength ?? 16 * 1024, 1, Math.Min(maxBodyBytes, BodyMemory.Uncounted - 1)) + 1);
            var length = 0;
            var kept = false;
            try
            {
                int read;
                while ((read = await request.Body.ReadAsync(buffer.AsMemory(length), ct)) > 0)
                {
                    length += read;
                    if (length > maxBodyBytes)
                    {
                        throw new BadHttpRequestException("Request body exceeds configured limit.", StatusCodes.Status413PayloadTooLarge);
                    }

                    if (length == buffer.Length)
                    {
                        var size = BodyMemory.NextSize(length, request.ContentLength, maxBodyBytes);
                        if (!hold.TryGrow(size))
                        {
                            return (null, GatewayError.TooManyLargeRequests);
                        }

                        var larger = ArrayPool<byte>.Shared.Rent((int)size);
                        buffer.AsSpan(0, length).CopyTo(larger);
                        ArrayPool<byte>.Shared.Return(buffer);
                        buffer = larger;
                    }
                }

                // Valid JSON that is not an object has no model either.
                var document = JsonDocument.Parse(buffer.AsMemory(0, length), GatewayRequestHandler.JsonOptions);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    document.Dispose();
                    return (null, GatewayError.MissingModel);
                }

                kept = true;
                return (new RequestBody(JsonObject.Create(document.RootElement)!, length) { Json = new PooledJson(document, buffer), Memory = hold }, null);
            }
            finally
            {
                if (!kept)
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return (null, GatewayError.RequestTooLarge);
        }
        catch (IOException)
        {
            return (null, GatewayError.BodyIncomplete); // the client stopped sending, or sent too slowly
        }
        catch (JsonException)
        {
            return (null, GatewayError.InvalidJson);
        }
    }
}
