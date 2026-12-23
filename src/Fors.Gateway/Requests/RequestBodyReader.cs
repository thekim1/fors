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
/// A client's request: a JSON object, or the form fields of an upload with its files. The files stay in memory until the last
/// attempt is done; <see cref="Dispose"/> returns their pooled buffers.
/// </summary>
/// <param name="Body">The JSON object or the form fields.</param>
/// <param name="Length">The bytes that count as text in the token estimate.</param>
/// <param name="Upload">The files of an upload; null for a JSON body.</param>
internal sealed record RequestBody(JsonObject Body, long Length, UploadedFiles? Upload = null) : IDisposable
{
    /// <summary>JSON bodies this large are walked for images even when the key allows all files (see <see cref="FindAttachments"/>).</summary>
    private const long InspectBytes = 32 * 1024;

    /// <summary>
    /// The files in the request. A JSON body is walked when <paramref name="policy"/> restricts files, and when it is large, so
    /// inline images do not count as text in the token estimate.
    /// </summary>
    public AttachmentScan FindAttachments(AttachmentPolicy policy) =>
        Upload is not null ? new AttachmentScan(Upload.Kind, Upload.Kind == AttachmentKinds.Image ? Upload.Files.Count(f => !f.IsMask) : 0, 0)
        : policy != AttachmentPolicy.Allowed || Length >= InspectBytes ? AttachmentScanner.Inspect(Body)
        : default;

    public void Dispose() => Upload?.Dispose();
}

/// <summary>Reads a request in its endpoint's <see cref="RequestFormat"/>.</summary>
public sealed class RequestBodyReader(IOptionsMonitor<GatewayOptions> options)
{
    /// <summary>The request, or the error to refuse it with.</summary>
    internal async Task<(RequestBody? Request, GatewayError? Error)> ReadAsync(HttpContext http, RequestFormat format, CancellationToken ct)
    {
        if (UploadRules.For(format) is not { } rules)
        {
            return http.Request.HasJsonContentType() ? await ReadJsonAsync(http.Request, ct) : (null, GatewayError.JsonRequired);
        }

        var (fields, files, error) = await MultipartFormReader.ReadAsync(http.Request, rules, AllowBodyOf(http, rules.MaxBytes(options.CurrentValue)), ct);

        // Only the form fields count as text: audio is estimated by its length, pictures per picture and documents per page.
        return error is not null ? (null, error) : (new RequestBody(fields!, fields!.ToJsonString().Length, files), null);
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
    private async Task<(RequestBody? Request, GatewayError? Error)> ReadJsonAsync(HttpRequest request, CancellationToken ct)
    {
        try
        {
            var maxBodyBytes = options.CurrentValue.MaxRequestBodyBytes;
            if (request.ContentLength > maxBodyBytes)
            {
                throw new BadHttpRequestException("Request body exceeds configured limit.", StatusCodes.Status413PayloadTooLarge);
            }

            // Read into one pooled buffer sized from Content-Length; the parsed tree does not reference it afterwards.
            var buffer = ArrayPool<byte>.Shared.Rent((int)Math.Clamp(request.ContentLength ?? 16 * 1024, 1, maxBodyBytes) + 1);
            var length = 0;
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
                        var larger = ArrayPool<byte>.Shared.Rent((int)Math.Min(buffer.Length * 2L, maxBodyBytes + 1));
                        buffer.AsSpan(0, length).CopyTo(larger);
                        ArrayPool<byte>.Shared.Return(buffer);
                        buffer = larger;
                    }
                }

                // Valid JSON that is not an object has no model either.
                return JsonNode.Parse(buffer.AsSpan(0, length), documentOptions: GatewayRequestHandler.JsonOptions) is JsonObject body
                    ? (new RequestBody(body, length), null)
                    : (null, GatewayError.MissingModel);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return (null, GatewayError.RequestTooLarge);
        }
        catch (JsonException)
        {
            return (null, GatewayError.InvalidJson);
        }
    }
}
