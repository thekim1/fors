using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Fors.AdminApi.Tests.ApiTypes;

/// <summary>
/// Writes the admin API's OpenAPI document as TypeScript types: one interface per request and response record, and one list and
/// union per enum. In an answer every field is there; in a request a field may be left out when the API does not require it or takes null.
/// </summary>
internal sealed partial class TypeScriptTypes
{
    private const string SchemaPath = "#/components/schemas/";
    private readonly JsonObject _schemas;
    private readonly HashSet<string> _requests = new(StringComparer.Ordinal);

    private TypeScriptTypes(JsonNode document)
    {
        _schemas = document["components"]!["schemas"]!.AsObject();
        foreach (var operation in document["paths"]!.AsObject().SelectMany(path => path.Value!.AsObject()).Select(o => o.Value).OfType<JsonObject>())
        {
            MarkRequest(operation["requestBody"]);
        }
    }

    public static string Write(JsonNode document) => new TypeScriptTypes(document).Write();

    private string Write()
    {
        var file = new StringBuilder("""
            // Generated from the admin API's OpenAPI document. Do not edit: change the C# record, then run scripts/Update-ApiTypes.ps1.
            // The names the admin UI uses, and types narrower than the API declares, are in types.ts.

            /** ISO 8601 date-time string. */
            export type IsoDateTime = string

            """);
        foreach (var (name, schema) in _schemas.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            file.Append('\n');
            Comment(file, schema!, "");
            if (schema!["enum"] is JsonArray values)
            {
                var list = $"{WordStart().Replace(name, "_$1").ToUpperInvariant()}_VALUES";
                Line(file, $"export const {list} = [{string.Join(", ", values.OfType<JsonValue>().Select(v => $"'{v}'"))}] as const");
                Line(file, $"export type {name} = (typeof {list})[number]");
                continue;
            }

            if (schema["properties"] is not JsonObject properties)
            {
                Line(file, $"export type {name} = {Type(schema)}");
                continue;
            }

            var required = (schema["required"] as JsonArray)?.Select(r => r!.GetValue<string>()).ToHashSet(StringComparer.Ordinal) ?? [];
            Line(file, $"export interface {name} {{");
            foreach (var (property, value) in properties)
            {
                Comment(file, value!, "  ");
                var type = Type(value!);
                var optional = _requests.Contains(name) && (!required.Contains(property) || type.EndsWith("| null", StringComparison.Ordinal));
                Line(file, $"  {property}{(optional ? "?" : "")}: {type}");
            }

            Line(file, "}");
        }

        return file.ToString();
    }

    /// <summary>Remembers every schema a request body holds, however deep.</summary>
    private void MarkRequest(JsonNode? node)
    {
        if (node is JsonArray items)
        {
            foreach (var item in items) { MarkRequest(item); }
        }
        else if (node is JsonObject o)
        {
            if (Reference(o) is { } name && _requests.Add(name)) { MarkRequest(_schemas[name]); }
            foreach (var (_, value) in o) { MarkRequest(value); }
        }
    }

    private static string? Reference(JsonNode schema) => schema["$ref"]?.GetValue<string>() is { } path && path.StartsWith(SchemaPath, StringComparison.Ordinal) ? path[SchemaPath.Length..] : null;

    private static string Type(JsonNode schema)
    {
        if (Reference(schema) is { } name) { return name; }
        if (schema["oneOf"] is JsonArray choices)
        {
            return string.Join(" | ", choices.Select(c => Type(c!)).OrderBy(t => t == "null"));
        }

        var types = schema["type"] switch
        {
            JsonArray several => several.Select(t => t!.GetValue<string>()).ToList(),
            JsonValue one => [one.GetValue<string>()],
            _ => [],
        };
        var nullable = types.Remove("null") ? " | null" : "";
        if (nullable.Length > 0 && types.Count == 0) { return "null"; }
        // The API also reads numbers written as text; the admin UI never sends them so, and answers never hold them.
        var type = types.Contains("number") || types.Contains("integer") ? "number"
            : types.Contains("string") ? schema["format"]?.GetValue<string>() == "date-time" ? "IsoDateTime" : "string"
            : types.Contains("boolean") ? "boolean"
            : types.Contains("array") ? Type(schema["items"]!) is var item && item.Contains(' ', StringComparison.Ordinal) ? $"({item})[]" : $"{item}[]"
            : types.Contains("object") ? $"Record<string, {(schema["additionalProperties"] is JsonObject value ? Type(value) : "unknown")}>"
            : "unknown";
        return type + nullable;
    }

    private static void Line(StringBuilder file, string text) => file.Append(text).Append('\n');

    private static void Comment(StringBuilder file, JsonNode schema, string indent)
    {
        if (schema["description"]?.GetValue<string>() is { } text)
        {
            Line(file, $"{indent}/** {Whitespace().Replace(text, " ").Trim().Replace("*/", "* /", StringComparison.Ordinal)} */");
        }
    }

    [GeneratedRegex("(?<=[a-z0-9])([A-Z])")]
    private static partial Regex WordStart();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
