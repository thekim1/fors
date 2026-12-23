using Fors.Domain.Entities;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>Anthropic's own API: the OpenAI way, but in pages of 20 unless a larger one is asked for.</summary>
internal sealed class AnthropicModels(ProviderAccount provider) : ProviderModels(provider)
{
    public override Uri ListUri
    {
        get
        {
            var uri = base.ListUri;
            const string PageSize = "limit=1000";
            return new UriBuilder(uri) { Query = uri.Query.Length > 1 ? $"{uri.Query[1..]}&{PageSize}" : PageSize }.Uri;
        }
    }
}
