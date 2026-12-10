using System.Text.Json.Nodes;
using Fors.Domain.Entities;

namespace Fors.Domain.Providers;

/// <summary>
/// GDM bills a document conversion with <c>quality=advanced</c> as a separate model, <c>docling-advanced</c>, while the
/// request still names <c>docling</c> upstream. A deployment whose model name is <see cref="AdvancedModel"/> is always
/// sent with <c>quality=advanced</c>, and an advanced request is refused on a plain GDM docling deployment, so what
/// Fors charges matches what GDM charges.
/// </summary>
public static class GdmDocumentQuality
{
    /// <summary>GDM's billing name for document conversion with <c>quality=advanced</c>; not in <c>/models</c>.</summary>
    public const string AdvancedModel = "docling-advanced";

    public const string Field = "quality";
    public const string Advanced = "advanced";

    /// <summary>A GDM deployment billed as advanced document conversion.</summary>
    public static bool IsAdvanced(ModelDeployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return deployment.ProviderAccount?.Type == ProviderType.Gdm &&
               string.Equals(deployment.ModelName, AdvancedModel, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The form asks for advanced conversion.</summary>
    public static bool RequestsAdvanced(JsonObject fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        return fields[Field] is JsonValue value && value.TryGetValue<string>(out var text) &&
               string.Equals(text.Trim(), Advanced, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A GDM deployment that would convert an advanced request at the standard price.</summary>
    public static bool BillsAdvancedAsStandard(ModelDeployment deployment, JsonObject fields) =>
        deployment.ProviderAccount?.Type == ProviderType.Gdm && !IsAdvanced(deployment) && RequestsAdvanced(fields);
}
