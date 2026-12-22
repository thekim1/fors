namespace Fors.Domain.Entities;

/// <summary>
/// What a model costs, in USD: the rates of a <see cref="ModelPrice"/> without its date and source. Every copy and comparison of a
/// price goes through this record, so a new way of pricing is added here and in <see cref="ModelPrice"/> (what each rate means is
/// described there), not in every place that handles prices.
/// </summary>
public record PriceRates(
    decimal InputPerMillionUsd, decimal CachedInputPerMillionUsd, decimal OutputPerMillionUsd,
    decimal AudioInputPerMillionUsd = 0, decimal AudioOutputPerMillionUsd = 0, decimal PerImageUsd = 0,
    decimal? CacheWriteInputPerMillionUsd = null, decimal AudioPerMinuteUsd = 0, decimal PerPageUsd = 0,
    decimal PerMegapixelUsd = 0)
{
    /// <summary>
    /// Whether every rate is the same, or differs by less than <paramref name="tolerance"/> (relative to this one; 0 = must be equal).
    /// A rate that is 0 or not set is only close to itself.
    /// </summary>
    public bool IsCloseTo(PriceRates other, decimal tolerance)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Values().Zip(other.Values()).All(pair => pair.First == pair.Second ||
            (tolerance > 0 && pair is { First: { } a and not 0, Second: { } b } && Math.Abs(b - a) / Math.Abs(a) < tolerance));
    }

    private decimal?[] Values() =>
    [
        InputPerMillionUsd, CachedInputPerMillionUsd, OutputPerMillionUsd, AudioInputPerMillionUsd, AudioOutputPerMillionUsd, PerImageUsd,
        CacheWriteInputPerMillionUsd, AudioPerMinuteUsd, PerPageUsd, PerMegapixelUsd,
    ];
}
