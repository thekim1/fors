extern alias Gateway;

using Fors.AdminApi.Catalog;
using Fors.Domain;
using Fors.Domain.Entities;
using Gateway::Fors.Gateway.Routing;

namespace Fors.IntegrationTests;

/// <summary>
/// The admin API decides what a name means (<see cref="ModelNames"/>) before it renames, replaces or deletes a model; the
/// gateway decides it for each request (<see cref="CatalogSnapshot.Resolve"/>). They must agree on every kind of name.
/// </summary>
public sealed class ModelNamesTests
{
    [Fact]
    public void The_admin_api_and_the_gateway_resolve_every_name_to_the_same_model()
    {
        var a = Provider("a", "unique", "shared", "routed", "b/odd");
        var b = Provider("b", "Shared", "odd", "other");
        var on = new RouteAlias { Name = "routed", Kind = ModelKind.Chat };
        var off = new RouteAlias { Name = "a/unique", Kind = ModelKind.Chat, IsEnabled = false }; // a disabled route keeps its name
        var models = a.Deployments.Concat(b.Deployments).ToList();
        var names = new ModelNames(models, [on.Name, off.Name]);
        var gateway = new CatalogSnapshot([a, b], [on, off], [], DateTimeOffset.UnixEpoch);

        string[] all = [.. models.SelectMany(m => new[] { m.Name, m.Name.ToUpperInvariant(), $"a/{m.Name}", $"b/{m.Name}" }), "unknown"];
        foreach (var name in all.Distinct(StringComparer.Ordinal))
        {
            var target = gateway.Routes.ContainsKey(name) ? null : gateway.Resolve(name)?.Targets.Single().ModelDeploymentId;
            (names.Resolve(name)?.Id).ShouldBe(target, name);
        }

        names.Resolve("shared").ShouldBeNull();
        names.Resolve("routed").ShouldBeNull();
        names.Resolve("a/routed").ShouldNotBeNull();
    }

    private static ProviderAccount Provider(string name, params string[] models)
    {
        var provider = new ProviderAccount { Name = name, BaseUrl = "https://provider.test/v1" };
        provider.Deployments = [.. models.Select(m => new ModelDeployment { Name = m, UpstreamModel = m, ProviderAccount = provider, ProviderAccountId = provider.Id })];
        return provider;
    }
}
