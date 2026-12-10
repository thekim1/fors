using System.Text.Json.Nodes;
using Fors.Gateway.Requests;
using Fors.Infrastructure.Providers;

namespace Fors.Gateway.Forms;

/// <summary>The parsed document-conversion upload, or the error to answer with.</summary>
public sealed record DocumentForm(JsonObject? Fields, DocumentUploads? Documents, GatewayError? Error = null);

/// <summary>
/// Reads the <c>multipart/form-data</c> body of <c>/v1/documents/convert</c> (GDM format: one or more documents in
/// <c>files</c>, plus text fields such as <c>model</c>, <c>to_formats</c>, <c>quality</c>, <c>do_ocr</c>,
/// <c>table_mode</c> and <c>page_range</c>) with <see cref="MultipartFormReader"/>. Nothing is written to disk.
/// </summary>
public static class DocumentFormReader
{
    public const int MaxDocuments = 16;

    private static readonly MultipartRules Rules = new(
        GatewayError.MultipartRequired("files", "documents"),
        GatewayError.DocumentsTooLarge,
        static (name, files) => name != "files" || files.Count >= MaxDocuments
            ? GatewayError.DocumentFields(MaxDocuments)
            : null);

    public static async Task<DocumentForm> ReadAsync(HttpRequest request, long maxBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (fields, parts, error) = await MultipartFormReader.ReadAsync(request, maxBytes, Rules, ct);
        if (error is not null)
        {
            return new DocumentForm(null, null, error);
        }

        if (!parts.Any(f => f.Length > 0))
        {
            MultipartFormReader.Return(parts);
            return new DocumentForm(null, null, GatewayError.DocumentMissing);
        }

        List<DocumentFile> files = [.. parts.Where(f => f.Length > 0)
            .Select(f => new DocumentFile(f.Field, f.Data, f.FileName ?? "document", f.ContentType))];
        return new DocumentForm(fields, new DocumentUploads(files, [.. parts.Select(f => f.Buffer)]));
    }
}