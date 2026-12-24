using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Fors.Domain.Entities;
using Fors.Domain.Requests;

namespace Fors.Infrastructure.Persistence.Configurations;

/// <summary>Kinds of column that several tables have.</summary>
internal static class Columns
{
    /// <summary>How lists and policies are written in their jsonb columns.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Raised by the admin API (<see cref="IVersioned"/>); a save that read an older version fails. Rows saved by a release that does
    /// not know the column keep what they have.
    /// </summary>
    public static void Version(PropertyBuilder<int> property) => property.HasDefaultValue(0).IsConcurrencyToken();

    /// <summary>A <see cref="RequestPolicy"/> as one jsonb column, compared by content (its dictionaries are not values).</summary>
    public static void Policy(PropertyBuilder<RequestPolicy?> property) =>
        property.HasColumnType("jsonb").HasConversion(
            new ValueConverter<RequestPolicy?, string?>(p => SerializePolicy(p), s => DeserializePolicy(s)),
            new ValueComparer<RequestPolicy?>(
                (a, b) => SerializePolicy(a) == SerializePolicy(b),
                p => (SerializePolicy(p) ?? string.Empty).GetHashCode(StringComparison.Ordinal),
                p => DeserializePolicy(SerializePolicy(p))));

    private static string? SerializePolicy(RequestPolicy? policy) =>
        policy is null || policy.IsEmpty ? null : JsonSerializer.Serialize(policy, Json);

    private static RequestPolicy? DeserializePolicy(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<RequestPolicy>(json, Json);
}
