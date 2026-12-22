using Fors.AdminApi.Catalog;
using Fors.Domain;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Tests;

public class ModelNamesTests
{
    private static ModelDeployment Model(string provider, string name) => new()
    {
        Name = name, UpstreamModel = name, ProviderAccount = new ProviderAccount { Name = provider, BaseUrl = "https://x", Type = ProviderType.OpenAICompatible },
    };

    private readonly ModelDeployment _alone = Model("north", "alone");
    private readonly ModelDeployment _north = Model("north", "shared");
    private readonly ModelDeployment _south = Model("south", "Shared");

    [Fact]
    public void A_plain_name_several_providers_share_leads_to_no_model()
    {
        var names = new ModelNames([_alone, _north, _south]);

        names.Resolve("ALONE").ShouldBe(_alone);
        names.Resolve("north/alone").ShouldBe(_alone);
        names.Resolve("shared").ShouldBeNull();
        names.Resolve("south/shared").ShouldBe(_south);
        (names.Public(_alone), names.Public(_north)).ShouldBe(("alone", "north/shared"));
    }

    [Fact]
    public void A_name_is_known_when_a_route_or_a_model_has_it()
    {
        var names = new ModelNames([_alone, _north, _south], ["Shared", "route"]);

        names.IsKnown("ROUTE").ShouldBeTrue();
        names.IsKnown("shared").ShouldBeTrue(); // the route, not one of the models
        names.IsKnown("alone").ShouldBeTrue();
        names.IsKnown("north/shared").ShouldBeTrue();
        names.IsKnown("unknown").ShouldBeFalse();
        new ModelNames([_alone, _north, _south]).IsKnown("shared").ShouldBeFalse();
    }
}
