using Fors.Domain;

namespace Fors.AdminApi.Catalog.Gdm;

/// <summary>A price from GDM's public model catalogue, in SEK excluding VAT. The units follow the published price list.</summary>
public sealed record GdmCatalogPrice(
    decimal? InputPerMillionSek,
    decimal? OutputPerMillionSek,
    decimal? HourSek,
    decimal? MegapixelSek,
    decimal? PageSek);

/// <summary>
/// A model in GDM's public model catalogue. GDM's authenticated <c>/api/v1/models</c> returns only ids, so this
/// supplies the type, context window and list price that discovery and price updates need until GDM offers a
/// supported pricing API.
/// </summary>
public sealed record GdmCatalogModel(
    string Id,
    string[] Types,
    int? ContextWindow,
    string? Description,
    string? Lifecycle,
    DateTimeOffset? RetiresAt,
    GdmCatalogPrice Price)
{
    /// <summary>The gateway's model kind, null when GDM reports a type this version does not know.</summary>
    public ModelKind? Kind => GdmModelKinds.FromTypes(Types);
}

/// <summary>The public GDM catalogue, keyed by model id (case-insensitively).</summary>
public sealed class GdmCatalog
{
    public static readonly GdmCatalog Empty = new([]);

    private readonly Dictionary<string, GdmCatalogModel> _models;

    public GdmCatalog(IEnumerable<GdmCatalogModel> models)
    {
        ArgumentNullException.ThrowIfNull(models);
        _models = new Dictionary<string, GdmCatalogModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in models)
        {
            _models[model.Id] = model;
        }
    }

    public IReadOnlyCollection<GdmCatalogModel> Models => _models.Values;

    public GdmCatalogModel? Find(string id) => _models.GetValueOrDefault(id);
}

/// <summary>The public GDM model types, and a fallback for the current models when the public catalogue cannot be read.</summary>
public static class GdmModelKinds
{
    /// <summary>GDM's billing name for document conversion with <c>quality=advanced</c>; not in <c>/models</c>.</summary>
    public const string AdvancedDocument = Fors.Domain.Providers.GdmDocumentQuality.AdvancedModel;

    private static readonly Dictionary<string, ModelKind> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bge-reranker-v2-m3"] = ModelKind.Rerank,
        ["clef"] = ModelKind.Decision,
        ["docling"] = ModelKind.DocumentConversion,
        [AdvancedDocument] = ModelKind.DocumentConversion,
        ["flux2-klein-9b"] = ModelKind.Image,
        ["gemma4-31b-it"] = ModelKind.Chat,
        ["gpt-oss-120b"] = ModelKind.Chat,
        ["inkling-2-mini"] = ModelKind.Chat,
        ["kb-whisper-large"] = ModelKind.Transcription,
        ["laya-multilingual"] = ModelKind.Decision,
        ["minimax-m3.1-flash"] = ModelKind.Chat,
        ["multilingual-e5-large"] = ModelKind.Embedding,
        ["multilingual-e5-large-instruct"] = ModelKind.Embedding,
        ["mxbai-rerank-large-v2"] = ModelKind.Rerank,
        ["pianissimo-sv"] = ModelKind.Transcription,
        ["pianissimo-sv-live"] = ModelKind.Realtime,
        ["qwen3.8-27b"] = ModelKind.Chat,
        ["qwen4-35b-a3b"] = ModelKind.Chat,
        ["sten-tts-1.7b"] = ModelKind.SpeechSynthesis,
        ["timestral-209m"] = ModelKind.Forecast,
        ["vemsa-diarization"] = ModelKind.Transcription,
    };

    /// <summary>The known kind of a GDM model id; null when it is not in the fallback list.</summary>
    public static ModelKind? FromId(string id) => Known.GetValueOrDefault(id);

    /// <summary>
    /// GDM's <c>types</c> array mapped to a gateway model kind. A model can have more than one type
    /// (<c>flux2-klein-9b</c> is both chatcompletion and image); the most specific endpoint wins.
    /// </summary>
    public static ModelKind? FromTypes(IReadOnlyList<string> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        var set = types.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return set.Contains("image") ? ModelKind.Image
            : set.Contains("embedding") ? ModelKind.Embedding
            : set.Contains("rerank") ? ModelKind.Rerank
            : set.Contains("transcription") ? ModelKind.Transcription
            : set.Contains("realtime") ? ModelKind.Realtime
            : set.Contains("speech") ? ModelKind.SpeechSynthesis
            : set.Contains("document") ? ModelKind.DocumentConversion
            : set.Contains("systemone") ? ModelKind.Decision
            : set.Contains("forecast") ? ModelKind.Forecast
            : set.Contains("chatcompletion") ? ModelKind.Chat
            : null;
    }
}