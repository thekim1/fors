using System.Text.Json;
using Fors.AdminApi.Catalog;
using Fors.AdminApi.Catalog.Pricing;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Tests;

/// <summary>No rate is lost between the database, the API and the configuration export.</summary>
public class PriceContractTests
{
    private static readonly PriceRates All = new(1, 2, 3, 4, 5, 6, 7, 8, 9, 10);
    private static readonly DateTimeOffset From = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Requests_and_exports_carry_every_rate()
    {
        var request = PriceRequest.Of(ModelPrice.Of(All, From));

        request.EffectiveFrom.ShouldBe(From);
        request.ToRates().ShouldBe(All);
        JsonSerializer.Deserialize<PriceRequest>(JsonSerializer.Serialize(request, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!.ToRates().ShouldBe(All);
    }

    [Fact]
    public void A_price_is_answered_flat_with_every_rate_its_date_and_its_source()
    {
        var price = ModelPrice.Of(All, From);
        price.Source = "models.dev openai/gpt-5.4";
        var json = JsonSerializer.SerializeToElement(PriceDto.Of(price), JsonSerializerOptions.Web);

        json.EnumerateObject().Select(p => p.Name).Order().ShouldBe(new[]
        {
            "audioInputPerMillionUsd", "audioOutputPerMillionUsd", "audioPerMinuteUsd", "cacheWriteInputPerMillionUsd", "cachedInputPerMillionUsd",
            "effectiveFrom", "inputPerMillionUsd", "outputPerMillionUsd", "perImageUsd", "perMegapixelUsd", "perPageUsd", "source",
        }.Order());
        json.GetProperty("perImageUsd").GetDecimal().ShouldBe(6);
        json.GetProperty("source").GetString().ShouldBe("models.dev openai/gpt-5.4");
    }

    [Fact]
    public void A_list_price_keeps_what_the_list_does_not_give()
    {
        var list = new ListPrice(20, 30);

        list.ToRates(All).ShouldBe(All with { InputPerMillionUsd = 20, OutputPerMillionUsd = 30 });
        list.ToRates().ShouldBe(new PriceRates(20, 20, 30));
        list.ToRates(new PriceRates(5, 5, 6)).CachedInputPerMillionUsd.ShouldBe(20);
    }
}
