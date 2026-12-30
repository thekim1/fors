using System.Buffers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using Fors.Gateway.Requests;
using Fors.Infrastructure.Providers;

namespace Fors.Gateway.Forms;

/// <summary>
/// Reads the <c>multipart/form-data</c> body of every upload endpoint, by its <see cref="UploadRules"/>. The files go into one
/// pooled in-memory buffer: unlike <c>HttpRequest.ReadFormAsync</c>, nothing is ever written to a temporary file on disk. Text
/// fields become a <see cref="JsonObject"/>, so the rest of the pipeline (model routing, the PII policy on <c>prompt</c>,
/// routing-rule parameters) treats them like a JSON body. Empty file parts are ignored. On a refusal the buffer has been
/// returned; on success the caller owns the files.
/// </summary>
internal static class MultipartFormReader
{
    internal const int MaxFieldBytes = 64 * 1024;
    internal const int MaxFields = 50;

    /// <summary>The fields and files of the form, or the error to refuse it with. <paramref name="maxBytes"/> limits all files together.</summary>
    public static async Task<(JsonObject? Fields, UploadedFiles? Files, GatewayError? Error)> ReadAsync(
        HttpRequest request, UploadRules rules, long maxBytes, BodyMemory.Hold hold, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            || !type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || HeaderUtilities.RemoveQuotes(type.Boundary).Value is not { Length: > 0 and <= 200 } boundary)
        {
            return (null, null, rules.NotMultipart);
        }

        if (request.ContentLength > maxBytes)
        {
            return (null, null, rules.TooLarge(maxBytes));
        }

        var fields = new JsonObject();
        List<FormFilePart> parts = [];
        using var buffer = new FileBuffer(request.ContentLength, maxBytes, hold);
        try
        {
            var reader = new MultipartReader(boundary, request.Body) { HeadersLengthLimit = 16 * 1024 }; // sizes are limited below: files by the buffer, fields as they are read
            var count = 0;
            while (await reader.ReadNextSectionAsync(ct) is { } section)
            {
                if (++count > MaxFields || !ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                    || !disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase) || HeaderUtilities.RemoveQuotes(disposition.Name).Value is not { Length: > 0 } name)
                {
                    return (null, null, GatewayError.InvalidForm);
                }

                if (disposition.IsFileDisposition())
                {
                    if (rules.RefuseFile(name, parts) is { } refused)
                    {
                        return (null, null, refused);
                    }

                    var fileName = FileName(HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value);
                    var start = buffer.Length;
                    await buffer.AppendAsync(section.Body, ct);
                    parts.Add(new FormFilePart(name, start, buffer.Length - start, string.IsNullOrWhiteSpace(fileName) ? null : fileName, section.ContentType));
                    continue;
                }

                var value = await ReadFieldAsync(section.Body, ct);
                if (value is null)
                {
                    return (null, null, GatewayError.FieldTooLarge(name));
                }

                Add(fields, name, value);
            }
        }
        catch (Exception ex) when (ex is FilesTooLargeException
            || (ex is BadHttpRequestException bad && bad.StatusCode == StatusCodes.Status413PayloadTooLarge))
        {
            return (null, null, rules.TooLarge(maxBytes));
        }
        catch (NoRoomException)
        {
            return (null, null, GatewayError.TooManyLargeRequests);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or BadHttpRequestException)
        {
            return (null, null, GatewayError.InvalidForm);
        }

        var bytes = buffer.Bytes;
        UploadedFile[] files = [.. parts.Where(p => p.Length > 0)
            .Select(p => new UploadedFile(p.Field, bytes.AsMemory(p.Start, p.Length), p.FileName ?? rules.DefaultFileName, p.ContentType))];
        return files.All(f => f.IsMask)
            ? (null, null, rules.Missing)
            : (fields, new UploadedFiles(rules.Kind, files, buffer.HandOver()), null);
    }

    /// <summary>The name without any folders, Windows' as well: the provider gets it, whatever the gateway runs on.</summary>
    private static string? FileName(string? path) => path?[(path.AsSpan().LastIndexOfAny('/', '\\') + 1)..];

    /// <summary>
    /// Form values are strings. <c>stream</c> becomes a boolean (the pipeline reads it as one); a repeated name, or one
    /// ending in <c>[]</c>, becomes an array so each value is sent upstream again.
    /// </summary>
    internal static void Add(JsonObject fields, string name, string value)
    {
        JsonNode node = name == "stream" && bool.TryParse(value, out var flag) ? JsonValue.Create(flag) : JsonValue.Create(value);
        if (fields[name] is JsonArray values)
        {
            values.Add(node);
        }
        else if (fields.ContainsKey(name) || name.EndsWith("[]", StringComparison.Ordinal))
        {
            var existing = fields[name];
            fields.Remove(name);
            fields[name] = existing is null ? new JsonArray(node) : new JsonArray(existing, node);
        }
        else
        {
            fields[name] = node;
        }
    }

    private static async Task<string?> ReadFieldAsync(Stream body, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(MaxFieldBytes + 1);
        try
        {
            var length = 0;
            int read;
            while ((read = await body.ReadAsync(buffer.AsMemory(length, MaxFieldBytes + 1 - length), ct)) > 0)
            {
                length += read;
                if (length > MaxFieldBytes)
                {
                    return null;
                }
            }

            return Encoding.UTF8.GetString(buffer, 0, length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// The bytes of all files of a form, one after another in one pooled buffer. <see cref="Dispose"/> returns it unless
    /// <see cref="HandOver"/> gave it to someone else.
    /// </summary>
    private sealed class FileBuffer(long? contentLength, long maxBytes, BodyMemory.Hold hold) : IDisposable
    {
        public byte[] Bytes { get; private set; } = [];

        public int Length { get; private set; }

        public async Task AppendAsync(Stream file, CancellationToken ct)
        {
            if (Bytes.Length == 0)
            {
                Bytes = ArrayPool<byte>.Shared.Rent((int)Math.Clamp(contentLength ?? BodyMemory.Uncounted, 1, Math.Min(maxBytes, BodyMemory.Uncounted - 1)) + 1);
            }

            int read;
            while ((read = await file.ReadAsync(Bytes.AsMemory(Length), ct)) > 0)
            {
                Length += read;
                if (Length > maxBytes)
                {
                    throw new FilesTooLargeException();
                }

                if (Length == Bytes.Length)
                {
                    // As the bytes arrive: Content-Length alone takes no memory. It covers the whole form, slightly more than all files.
                    var size = BodyMemory.NextSize(Length, contentLength, maxBytes);
                    if (!hold.TryGrow(size))
                    {
                        throw new NoRoomException();
                    }

                    var larger = ArrayPool<byte>.Shared.Rent((int)size);
                    Bytes.AsSpan(0, Length).CopyTo(larger);
                    ArrayPool<byte>.Shared.Return(Bytes);
                    Bytes = larger;
                }
            }
        }

        public byte[] HandOver()
        {
            var bytes = Bytes;
            Bytes = [];
            return bytes;
        }

        public void Dispose()
        {
            if (Bytes.Length > 0)
            {
                ArrayPool<byte>.Shared.Return(HandOver());
            }
        }
    }

    private sealed class FilesTooLargeException : Exception;

    private sealed class NoRoomException : Exception;
}
