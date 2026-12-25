using System.Net;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Providers;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>
/// Amazon Bedrock. The endpoint that runs models cannot list them; the region's control plane lists the foundation models,
/// AWS's cross-region inference profiles (<c>eu.…</c>, <c>global.…</c>), and the application inference profiles the
/// organisation has made to follow its costs. Most newer models can only be called through a profile.
/// </summary>
internal sealed class BedrockModels(ProviderAccount provider) : ProviderModels(provider)
{
    private const string EmbeddingModality = "EMBEDDING";
    private const string TextModality = "TEXT";

    public override Uri ListUri => ControlPlane("foundation-models");

    private Uri ControlPlane(string path) => Address(() => ProviderTransport.BuildUri(BedrockEndpoint.ControlPlaneBaseUrl(Provider.BaseUrl), path));

    public override string Hint(HttpStatusCode status) =>
        status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? "Check the credential, and that it may list models (bedrock:ListFoundationModels and bedrock:ListInferenceProfiles)."
        : BedrockEndpoint.Region(Provider.BaseUrl) is null
            ? "Models are listed at AWS's own addresses only. Add them by hand."
        : "Check the AWS region in the address.";

    /// <summary>
    /// The three lists as one, with what each entry needs for both the availability check and discovery: the id, the end of
    /// life, and where a profile sends requests.
    /// </summary>
    public override async Task<(JsonNode? Body, bool Complete)> ReadAsync(ProviderConnection connection, CancellationToken ct)
    {
        var foundation = PagesAsync(connection, ListUri, "modelSummaries", "nextToken", "nextToken", ct);
        var system = ProfilesAsync("SYSTEM_DEFINED");
        var application = ProfilesAsync("APPLICATION");
        await Task.WhenAll(foundation, system, application);

        var (models, modelsComplete) = await foundation;
        var (systemProfiles, systemComplete) = await system;
        var (applicationProfiles, applicationComplete) = await application;
        if (models is null || systemProfiles is null || applicationProfiles is null)
        {
            return (null, false);
        }

        var byId = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in models)
        {
            if (ModelEntry.Text(model, "modelId") is { Length: > 0 } id)
            {
                byId.TryAdd(id, model);
            }
        }

        return (ListOf(
        [
            .. byId.Select(m => Entry(m.Key, ModelEntry.Text(m.Value, "modelName"), m.Value, callable: Has(m.Value, "inferenceTypesSupported", "ON_DEMAND"))),
            .. systemProfiles.Select(p => Profile(p, ModelEntry.Text(p, "inferenceProfileId"), byId)).OfType<JsonObject>(),
            .. applicationProfiles.Select(p => Profile(p, ModelEntry.Text(p, "inferenceProfileArn"), byId)).OfType<JsonObject>(),
        ]), modelsComplete && systemComplete && applicationComplete);

        Task<(IReadOnlyList<JsonObject>? Items, bool Complete)> ProfilesAsync(string type) =>
            PagesAsync(connection, new UriBuilder(ControlPlane("inference-profiles")) { Query = $"maxResults=1000&type={type}" }.Uri, "inferenceProfileSummaries", "nextToken", "nextToken", ct);
    }

    /// <summary>An application inference profile, provisioned throughput or an imported model is called by its ARN, and not every kind is listed.</summary>
    public override bool MayBeUnlisted(string upstreamModel) => BedrockEndpoint.IsArn(upstreamModel);

    public override Task<IReadOnlyList<DiscoveredModel>> MapAsync(JsonArray items, ProviderConnection connection, DiscoverySources sources, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DiscoveredModel>>([.. items.OfType<JsonObject>().Select(Map).OfType<DiscoveredModel>()]);

    /// <summary>A model that can be called by the entry's id and that the gateway has an API for; else null.</summary>
    private DiscoveredModel? Map(JsonObject item)
    {
        if (ModelEntry.Map(item) is not { } model || item["callable"]?.GetValue<bool>() != true)
        {
            return null;
        }

        var baseModel = ModelEntry.Text(item, "base_model");
        var isArn = BedrockEndpoint.IsArn(model.Id);
        var deployment = new ModelDeployment { Name = model.Id, UpstreamModel = model.Id, BaseModel = baseModel };
        var id = BedrockEndpoint.ModelId(deployment);
        var known = ModelEntry.Named(id[(id.IndexOf('.', StringComparison.Ordinal) + 1)..]); // openai.gpt-6.1-sol is gpt-6.1-sol
        deployment.Kind = Has(item, "output_modalities", EmbeddingModality) ? ModelKind.Embedding : known.Kind;
        if (BedrockEndpoint.Api(deployment) == BedrockApi.None ||
            (deployment.Kind == ModelKind.Chat && !(Has(item, "input_modalities", TextModality) && Has(item, "output_modalities", TextModality))))
        {
            return null; // images, video, speech and reranking
        }

        // An ARN is no name to show clients; the profile has one of its own.
        var name = isArn && ModelEntry.Text(item, "profile_name") is { Length: > 0 } own ? own.Replace(' ', '-') : model.Id;
        return model with
        {
            Id = name,
            DisplayName = isArn ? $"{name} ({baseModel})" : model.DisplayName,
            UpstreamModel = isArn ? model.Id : null,
            BaseModel = isArn ? baseModel : null,
            Kind = deployment.Kind,
            ParameterProfile = known.ParameterProfile,
            Residency = Provider.Residency == DataResidency.Eu && LeavesEu(item, model.Id) ? DataResidency.External : null,
        };
    }

    /// <summary>
    /// Whether a request may be processed outside the EU: the id says so, or one of the regions the profile sends requests
    /// to. AWS leaves the region out of the ARN for a profile that uses all of them.
    /// </summary>
    private bool LeavesEu(JsonObject item, string id) =>
        BedrockEndpoint.MayLeaveEu(Provider.BaseUrl, id) || Strings(item, "regions").Any(region => !BedrockEndpoint.IsEuRegion(region));

    /// <summary>A foundation model, or a profile of one, as an entry of the list.</summary>
    private static JsonObject Entry(string id, string? name, JsonObject? model, bool callable) => new()
    {
        ["id"] = id,
        ["display_name"] = string.IsNullOrWhiteSpace(name) ? id : name,
        ["retires_at"] = model?["modelLifecycle"] is JsonObject lifecycle ? ModelEntry.Text(lifecycle, "endOfLifeTime") : null,
        ["callable"] = callable,
        ["input_modalities"] = model?["inputModalities"]?.DeepClone(),
        ["output_modalities"] = model?["outputModalities"]?.DeepClone(),
    };

    /// <summary>A profile under <paramref name="id"/>. It is what its model is; each of its ARNs names that model in one region.</summary>
    private static JsonObject? Profile(JsonObject profile, string? id, Dictionary<string, JsonObject> models)
    {
        var arns = (profile["models"] as JsonArray ?? []).OfType<JsonObject>().Select(m => ModelEntry.Text(m, "modelArn")).OfType<string>().ToList();
        if (string.IsNullOrWhiteSpace(id) || arns.Count == 0)
        {
            return null;
        }

        var model = arns[0][(arns[0].LastIndexOf('/') + 1)..];
        var name = ModelEntry.Text(profile, "inferenceProfileName");
        var entry = Entry(id, name, models.GetValueOrDefault(model), callable: true);
        entry["profile_name"] = name;
        entry["base_model"] = model;
        entry["regions"] = new JsonArray([.. arns.Select(arn => (JsonNode)(arn.Split(':') is { Length: > 3 } parts ? parts[3] : string.Empty)).DistinctBy(r => r.GetValue<string>())]);
        return entry;
    }

    /// <summary>Whether the list <paramref name="name"/> has <paramref name="value"/>; one that is not reported may.</summary>
    private static bool Has(JsonObject item, string name, string value) =>
        item[name] is not JsonArray || Strings(item, name).Contains(value, StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> Strings(JsonObject item, string name) =>
        (item[name] as JsonArray ?? []).OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).OfType<string>();
}
