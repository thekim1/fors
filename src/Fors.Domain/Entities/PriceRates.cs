namespace Fors.Domain.Entities;

/// <summary>
/// What a model costs, in USD: the rates of a <see cref="ModelPrice"/> without its date and source. Every copy and comparison of a
/// price goes through this record, so a new way of pricing is added here and in <see cref="ModelPrice"/> (what each rate means is
/// described there), not in every place that handles prices.
/// </summary>
/// <param name="AudioInputPerMillionUsd">Audio tokens of realtime and gpt-4o-transcribe models; 0 bills them as text tokens.</param>
/// <param name="PerImageUsd">Image models billed per picture (DALL·E, FLUX). Token-billed image models (gpt-image-1) use the token prices.</param>
/// <param name="CacheWriteInputPerMillionUsd">Prompt-cache writes (Anthropic); null bills them at the input price.</param>
/// <param name="AudioPerMinuteUsd">Speech-to-text models billed by duration (Whisper).</param>
/// <param name="PerPageUsd">Document models billed per converted page (GDM docling).</param>
/// <param name="PerMegapixelUsd">Image models billed per generated megapixel (GDM FLUX).</param>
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

    /// <summary>Of every rate the higher one, e.g. for the most a route's targets cost.</summary>
    public PriceRates Highest(PriceRates other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(
            Math.Max(InputPerMillionUsd, other.InputPerMillionUsd), Math.Max(CachedInputPerMillionUsd, other.CachedInputPerMillionUsd),
            Math.Max(OutputPerMillionUsd, other.OutputPerMillionUsd), Math.Max(AudioInputPerMillionUsd, other.AudioInputPerMillionUsd),
            Math.Max(AudioOutputPerMillionUsd, other.AudioOutputPerMillionUsd), Math.Max(PerImageUsd, other.PerImageUsd),
            CacheWriteInputPerMillionUsd is null && other.CacheWriteInputPerMillionUsd is null
                ? null
                : Math.Max(CacheWriteInputPerMillionUsd ?? InputPerMillionUsd, other.CacheWriteInputPerMillionUsd ?? other.InputPerMillionUsd),
            Math.Max(AudioPerMinuteUsd, other.AudioPerMinuteUsd), Math.Max(PerPageUsd, other.PerPageUsd),
            Math.Max(PerMegapixelUsd, other.PerMegapixelUsd));
    }

    private decimal?[] Values() =>
    [
        InputPerMillionUsd, CachedInputPerMillionUsd, OutputPerMillionUsd, AudioInputPerMillionUsd, AudioOutputPerMillionUsd, PerImageUsd,
        CacheWriteInputPerMillionUsd, AudioPerMinuteUsd, PerPageUsd, PerMegapixelUsd,
    ];
}
