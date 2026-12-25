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

    /// <summary>The form asks for advanced conversion, also as one of several values: it can hold a field twice, and the provider chooses which one counts.</summary>
    public static bool RequestsAdvanced(JsonObject fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        return fields[Field] is JsonArray values ? values.Any(SaysAdvanced) : SaysAdvanced(fields[Field]);

        static bool SaysAdvanced(JsonNode? node) =>
            node is JsonValue value && value.TryGetValue<string>(out var text) && string.Equals(text.Trim(), Advanced, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A GDM deployment that would convert an advanced request at the standard price.</summary>
    public static bool BillsAdvancedAsStandard(ModelDeployment deployment, JsonObject fields) =>
        deployment.ProviderAccount?.Type == ProviderType.Gdm && !IsAdvanced(deployment) && RequestsAdvanced(fields);

    /// <summary>
    /// Makes the request ask for the conversion that the deployment is billed as: always advanced for <see cref="AdvancedModel"/>, whatever
    /// the client sent, and never for a plain one. There it is a request policy that asks, since a client is refused before; it is left out.
    /// </summary>
    /// <param name="ignored">Gets the field's name when it is left out.</param>
    public static void Match(JsonObject fields, ModelDeployment deployment, ISet<string> ignored)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(ignored);
        if (IsAdvanced(deployment))
        {
            fields[Field] = Advanced;
        }
        else if (BillsAdvancedAsStandard(deployment, fields))
        {
            fields.Remove(Field);
            ignored.Add(Field);
        }
    }
}
