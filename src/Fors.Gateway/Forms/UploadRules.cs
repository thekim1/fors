using Fors.Domain;
using Fors.Gateway.Requests;

namespace Fors.Gateway.Forms;

/// <summary>A file part as it was read: where its bytes are in the upload's buffer.</summary>
internal readonly record struct FormFilePart(string Field, int Start, int Length, string? FileName, string? ContentType);

/// <summary>What one kind of upload accepts; the reading is the same for all of them (<see cref="MultipartFormReader"/>).</summary>
/// <param name="Kind">What the files are.</param>
/// <param name="DefaultFileName">The name of a file sent without one.</param>
/// <param name="MaxBytes">The limit of all files together.</param>
/// <param name="NotMultipart">The answer when the body is not <c>multipart/form-data</c>.</param>
/// <param name="TooLarge">The answer when the files together exceed the limit (given in bytes).</param>
/// <param name="Missing">The answer when there is no file, only empty ones, or a mask without a picture.</param>
/// <param name="RefuseFile">Checks a file part before it is read, given its field name and the parts read so far; null accepts it.</param>
internal sealed record UploadRules(
    AttachmentKinds Kind,
    string DefaultFileName,
    Func<GatewayOptions, long> MaxBytes,
    GatewayError NotMultipart,
    Func<long, GatewayError> TooLarge,
    GatewayError Missing,
    Func<string, IReadOnlyList<FormFilePart>, GatewayError?> RefuseFile)
{
    /// <summary>gpt-image-1 takes up to 16 pictures to combine.</summary>
    public const int MaxImages = 16;

    public const int MaxDocuments = 16;

    /// <summary>
    /// <c>/v1/audio/transcriptions</c> and <c>/v1/audio/translations</c> (OpenAI format): one <c>file</c>, and text fields such as
    /// <c>model</c>, <c>language</c>, <c>prompt</c>, <c>response_format</c> and <c>stream</c>.
    /// </summary>
    public static UploadRules Audio { get; } = new(AttachmentKinds.Audio, "audio", static options => options.MaxAudioRequestBodyBytes,
        GatewayError.MultipartRequired("file", "audio file"), GatewayError.AudioTooLarge, GatewayError.AudioFileMissing,
        static (field, files) => field != "file" || files.Count > 0 ? GatewayError.OneAudioFile : null);

    /// <summary>
    /// <c>/v1/images/edits</c> (OpenAI format): one or more pictures in <c>image</c> or <c>image[]</c>, an optional <c>mask</c>, and
    /// text fields such as <c>model</c>, <c>prompt</c>, <c>n</c>, <c>size</c> and <c>quality</c>.
    /// </summary>
    public static UploadRules Images { get; } = new(AttachmentKinds.Image, "image", static options => options.MaxImageRequestBodyBytes,
        GatewayError.MultipartRequired("image", "pictures"), GatewayError.ImagesTooLarge, GatewayError.ImageMissing,
        static (field, files) => field is not ("image" or "image[]" or "mask")
            || (field == "mask" && files.Any(f => f.Length > 0 && f.Field == "mask"))
            || files.Count(f => f.Length > 0) >= MaxImages + 1
                ? GatewayError.ImageFields(MaxImages)
                : null);

    /// <summary>
    /// <c>/v1/documents/convert</c> (GDM format): one or more documents in <c>files</c>, and text fields such as <c>model</c>,
    /// <c>to_formats</c>, <c>quality</c>, <c>do_ocr</c>, <c>table_mode</c> and <c>page_range</c>.
    /// </summary>
    public static UploadRules Documents { get; } = new(AttachmentKinds.Document, "document", static options => options.MaxDocumentRequestBodyBytes,
        GatewayError.MultipartRequired("files", "documents"), GatewayError.DocumentsTooLarge, GatewayError.DocumentMissing,
        static (field, files) => field != "files" || files.Count >= MaxDocuments ? GatewayError.DocumentFields(MaxDocuments) : null);

    /// <summary>The rules of an endpoint's format; null when it is not an upload.</summary>
    public static UploadRules? For(RequestFormat format) => format switch
    {
        RequestFormat.AudioUpload => Audio,
        RequestFormat.ImageUpload => Images,
        RequestFormat.DocumentUpload => Documents,
        _ => null,
    };
}
