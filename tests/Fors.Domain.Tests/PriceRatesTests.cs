using System.Reflection;
using Fors.Domain.Entities;
using Fors.Domain.Usage;

namespace Fors.Domain.Tests;

public class PriceRatesTests
{
    private static readonly PropertyInfo[] RateProperties = [.. typeof(PriceRates).GetProperties().Where(p => p.CanWrite)];

    /// <summary>A price where every rate has its own value.</summary>
    private static readonly PriceRates All = new(1, 2, 3, 4, 5, 6, 7, 8, 9, 10);

    [Fact]
    public void A_price_has_every_rate_and_no_other()
    {
        typeof(ModelPrice).GetProperties().Where(p => p.Name.EndsWith("Usd", StringComparison.Ordinal)).Select(p => p.Name).Order()
            .ShouldBe(RateProperties.Select(p => p.Name).Order());
        ModelPrice.Of(All).Rates().ShouldBe(All);
    }

    [Fact]
    public void Every_rate_counts_when_prices_are_compared()
    {
        All.IsCloseTo(All with { }, tolerance: 0).ShouldBeTrue();
        foreach (var rate in RateProperties)
        {
            var other = All with { };
            rate.SetValue(other, 99m);
            All.IsCloseTo(other, tolerance: 0.5m).ShouldBeFalse(rate.Name);
        }
    }

    [Fact]
    public void Prices_within_the_tolerance_are_close_but_a_rate_that_was_not_set_is_new()
    {
        var price = new PriceRates(1, 1, 2);

        price.IsCloseTo(price with { InputPerMillionUsd = 1.01m }, tolerance: 0.02m).ShouldBeTrue();
        price.IsCloseTo(price with { InputPerMillionUsd = 1.01m }, tolerance: 0).ShouldBeFalse();
        price.IsCloseTo(price with { InputPerMillionUsd = 1.03m }, tolerance: 0.02m).ShouldBeFalse();
        price.IsCloseTo(price with { PerPageUsd = 0.0001m }, tolerance: 0.02m).ShouldBeFalse();
        price.IsCloseTo(price with { CacheWriteInputPerMillionUsd = 0 }, tolerance: 0.02m).ShouldBeFalse();
    }

    [Fact]
    public void Every_rate_is_charged()
    {
        var usage = new TokenUsage(3_000_000, 1_000_000, 2_000_000, AudioSeconds: 60, AudioInputTokens: 500_000, AudioOutputTokens: 1_000_000,
            Images: 1, CacheWriteInputTokens: 500_000, Pages: 1, Megapixels: 1);
        var cost = CostCalculator.Calculate(usage, ModelPrice.Of(All));
        foreach (var rate in RateProperties)
        {
            var dearer = All with { };
            rate.SetValue(dearer, 99m);
            CostCalculator.Calculate(usage, ModelPrice.Of(dearer)).ShouldBeGreaterThan(cost, rate.Name);
        }
    }

    [Fact]
    public void The_highest_of_two_prices_takes_every_rate_from_the_dearer_one()
    {
        foreach (var rate in RateProperties)
        {
            var dearer = All with { };
            rate.SetValue(dearer, 99m);
            All.Highest(dearer).ShouldBe(dearer, rate.Name);
            dearer.Highest(All).ShouldBe(dearer, rate.Name);
        }

        // Without a price of its own, a cache write costs what input does.
        new PriceRates(5, 1, 1).Highest(new PriceRates(1, 1, 1, CacheWriteInputPerMillionUsd: 2)).CacheWriteInputPerMillionUsd.ShouldBe(5);
        new PriceRates(5, 1, 1).Highest(new PriceRates(1, 1, 1)).CacheWriteInputPerMillionUsd.ShouldBeNull();
    }
}
