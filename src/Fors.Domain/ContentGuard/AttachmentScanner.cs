using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Domain.ContentGuard;

/// <summary>What <see cref="AttachmentScanner.Inspect"/> found in a request body.</summary>
/// <param name="Kinds">Kinds of file parts present.</param>
/// <param name="Images">Number of image parts.</param>
/// <param name="ImageChars">Characters in the image parts' string values (base64 data or URLs).</param>
public readonly record struct AttachmentScan(AttachmentKinds Kinds, int Images, long ImageChars);

/// <summary>
/// Finds inline file parts (images, documents, audio, video) in OpenAI Chat Completions, OpenAI Responses and
/// Anthropic Messages request bodies, and decides whether a key's <see cref="AttachmentPolicy"/> lets them through.
/// </summary>
public static class AttachmentScanner
{
    /// <summary>Request fields that carry message content. Tool schemas and other parameters are not walked.</summary>
    private static readonly string[] ContentFields = ["messages", "input", "system"];

    public static AttachmentKinds Scan(JsonObject body) => Inspect(body).Kinds;

    public static AttachmentScan Inspect(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var found = new AttachmentScan();
        foreach (var field in ContentFields)
        {
            if (body[field] is JsonArray or JsonObject)
            {
                Walk(body[field], ref found);
            }
        }

        // SystemOne's top-level media arrays: the files are not OpenAI content parts with a type.
        if (body["images"] is JsonArray images && images.Count > 0)
        {
            found = found with
            {
                Kinds = found.Kinds | AttachmentKinds.Image,
                Images = found.Images + images.Count,
                ImageChars = found.ImageChars + StringChars(images),
            };
        }

        if (body["videos"] is JsonArray videos && videos.Count > 0)
        {
            found = found with { Kinds = found.Kinds | AttachmentKinds.Video };
        }

        return found;
    }

    /// <summary>The kinds the policy refuses among those found; <see cref="AttachmentKinds.None"/> means forward.</summary>
    public static AttachmentKinds Disallowed(AttachmentPolicy policy, AttachmentKinds found) => policy switch
    {
        AttachmentPolicy.ImagesOnly => found & ~AttachmentKinds.Image,
        AttachmentPolicy.None => found,
        _ => AttachmentKinds.None,
    };

    /// <summary>
    /// Content part type → kind. Covers the three request formats the gateway accepts, plus <c>video_url</c>
    /// (vLLM and other OpenAI-compatible servers for video models).
    /// </summary>
    public static AttachmentKinds KindOf(string? partType) => partType switch
    {
        "image_url" or "input_image" or "image" => AttachmentKinds.Image,
        "file" or "input_file" or "document" or "container_upload" => AttachmentKinds.Document,
        "input_audio" or "audio" => AttachmentKinds.Audio,
        "video_url" or "input_video" or "video" => AttachmentKinds.Video,
        _ => AttachmentKinds.None,
    };

    private static void Walk(JsonNode? node, ref AttachmentScan found)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["type"] is JsonValue type && type.TryGetValue<string>(out var partType))
                {
                    var kind = KindOf(partType);
                    if (kind != AttachmentKinds.None)
                    {
                        Add(kind == AttachmentKinds.Image ? KindOfImagePart(obj) : kind, obj, ref found);
                        return; // the payload itself (base64, URL, file id) needs no further walking
                    }
                }

                foreach (var (name, child) in obj)
                {
                    if (name == "extra_content")
                    {
                        AddGoogleParts(child, ref found);
                    }
                    else if (child is JsonArray or JsonObject)
                    {
                        Walk(child, ref found); // nested content, e.g. tool_result blocks
                    }
                }

                break;

            case JsonArray arr:
                foreach (var item in arr)
                {
                    Walk(item, ref found);
                }

                break;
        }
    }

    private static void Add(AttachmentKinds kind, JsonNode file, ref AttachmentScan found) => found = kind == AttachmentKinds.Image
        ? found with { Kinds = found.Kinds | kind, Images = found.Images + 1, ImageChars = found.ImageChars + StringChars(file) }
        : found with { Kinds = found.Kinds | kind };

    /// <summary>
    /// What an image part has in it. Google's models take a file of any type in <c>image_url</c>, so data in the request counts as what its media
    /// type says; without one it is not taken for an image. A file at an address is always read as an image.
    /// </summary>
    private static AttachmentKinds KindOfImagePart(JsonObject part)
    {
        const string data = "data:";
        var url = Beginning(part["image_url"] is JsonObject image ? image["url"] : part["image_url"]).TrimStart();
        return url.StartsWith(data, StringComparison.OrdinalIgnoreCase) ? KindOfMediaType(url.AsSpan(data.Length)) : AttachmentKinds.Image;
    }

    private static AttachmentKinds KindOfMediaType(ReadOnlySpan<char> mediaType) =>
        mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ? AttachmentKinds.Image
        : mediaType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ? AttachmentKinds.Audio
        : mediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ? AttachmentKinds.Video
        : AttachmentKinds.Document;

    /// <summary>
    /// The files in a tool's result that Google takes in <c>extra_content.google.parts</c>: <c>{"inlineData":{"mimeType":…,"data":…}}</c> or
    /// <c>fileData</c>, in either spelling and without a type.
    /// </summary>
    private static void AddGoogleParts(JsonNode? extraContent, ref AttachmentScan found)
    {
        if (((extraContent as JsonObject)?["google"] as JsonObject)?["parts"] is not JsonArray parts)
        {
            return;
        }

        foreach (var part in parts)
        {
            if (part is JsonObject file)
            {
                var mediaType = file.Select(field => field.Value).OfType<JsonObject>().Select(data => data["mime_type"] ?? data["mimeType"]).FirstOrDefault(value => value is not null);
                Add(KindOfMediaType(Beginning(mediaType).TrimStart()), file, ref found);
            }
        }
    }

    /// <summary>The first characters of a text, enough to see what kind of file it is; without copying the megabytes that may follow, unless it is written in an unusual way.</summary>
    private static string Beginning(JsonNode? node)
    {
        const int length = 32;
        if (node is not JsonValue value)
        {
            return string.Empty;
        }

        if (!value.TryGetValue<JsonElement>(out var element))
        {
            return value.TryGetValue<string>(out var text) ? text : string.Empty;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        var raw = JsonMarshal.GetRawUtf8Value(element)[1..^1];
        var start = raw[..Math.Min(raw.Length, length)];
        var plain = start is [> (byte)' ' and <= (byte)'~', ..] && !start.Contains((byte)'\\'); // not after a space, nor data:image\/png, as PHP writes it
        return plain ? Encoding.UTF8.GetString(start) : element.GetString()!;
    }

    /// <summary>Measured on the parsed UTF-8 where possible, so a multi-megabyte base64 string is not copied.</summary>
    private static long StringChars(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Sum(p => StringChars(p.Value)),
        JsonArray arr => arr.Sum(StringChars),
        JsonValue v when v.TryGetValue<JsonElement>(out var e) => e.ValueKind == JsonValueKind.String ? JsonMarshal.GetRawUtf8Value(e).Length - 2 : 0,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length,
        _ => 0,
    };
}
