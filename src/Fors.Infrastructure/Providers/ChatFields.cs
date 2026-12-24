using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// Where in a Chat Completions request a value stands, for example <c>messages[2].content[0]</c>. Written out only when the
/// value is refused, so a valid request builds no paths.
/// </summary>
internal readonly record struct ChatPath(string? Name, int Index = -1, string? Child = null, int ChildIndex = -1, string? Inner = null)
{
    /// <summary>The request itself.</summary>
    public static ChatPath Root => default;

    /// <summary>The path of a field of this object.</summary>
    public string Of(string field) => Name is null ? field : $"{this}.{field}";

    public override string ToString() =>
        (Name ?? string.Empty) + (Index < 0 ? string.Empty : $"[{Index}]") + (Child is null ? string.Empty : $".{Child}") + (ChildIndex < 0 ? string.Empty : $"[{ChildIndex}]")
        + (Inner is null ? string.Empty : $".{Inner}");
}

/// <summary>
/// Reads the fields of a client's Chat Completions request. The gateway does not validate a request against a schema, so a
/// field can have any type: a wrong one is refused with its path (<see cref="RequestTranslationException"/>).
/// </summary>
internal static class ChatFields
{
    /// <summary>A string field; null when it is absent or null.</summary>
    public static string? Text(JsonObject owner, string field, ChatPath at) => owner[field] switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        _ => throw RequestTranslationException.Invalid(at.Of(field), "must be a string."),
    };

    public static string RequiredText(JsonObject owner, string field, ChatPath at) =>
        Text(owner, field, at) ?? throw RequestTranslationException.Invalid(at.Of(field), "is missing.");

    /// <summary>A boolean field; null when it is absent or null.</summary>
    public static bool? Flag(JsonObject owner, string field, ChatPath at) => owner[field] switch
    {
        null => null,
        JsonValue value when value.TryGetValue<bool>(out var flag) => flag,
        _ => throw RequestTranslationException.Invalid(at.Of(field), "must be true or false."),
    };

    /// <summary>An array field; null when it is absent or null.</summary>
    public static JsonArray? List(JsonObject owner, string field, ChatPath at) => owner[field] switch
    {
        null => null,
        JsonArray array => array,
        _ => throw RequestTranslationException.Invalid(at.Of(field), "must be an array."),
    };

    /// <summary>An object field; null when it is absent or null.</summary>
    public static JsonObject? Object(JsonObject owner, string field, ChatPath at) => owner[field] switch
    {
        null => null,
        JsonObject value => value,
        _ => throw RequestTranslationException.Invalid(at.Of(field), "must be an object."),
    };

    public static JsonObject RequiredObject(JsonObject owner, string field, ChatPath at) =>
        Object(owner, field, at) ?? throw RequestTranslationException.Invalid(at.Of(field), "is missing.");

    /// <summary>An element of an array, which must be an object.</summary>
    public static JsonObject Item(JsonArray array, int index, ChatPath at) =>
        array[index] as JsonObject ?? throw RequestTranslationException.Invalid(at.ToString(), "must be an object.");

    public static bool IsNumber(JsonNode value, double expected) =>
        value.GetValueKind() == JsonValueKind.Number && value.AsValue().TryGetValue<double>(out var number) && number == expected;
}
