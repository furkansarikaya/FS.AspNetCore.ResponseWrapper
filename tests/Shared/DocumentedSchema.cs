using System.Text.Json;
using System.Text.Json.Nodes;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Testing;

/// <summary>
/// Checks a response body against the schema an OpenAPI document gives for it, the way a client generated from the
/// document would read it: types (OpenAPI 3.1 <c>type</c> arrays and 3.0 <c>nullable</c> / <c>enum: [null]</c>),
/// <c>$ref</c>, <c>allOf</c> / <c>oneOf</c> / <c>anyOf</c>, <c>required</c>, <c>properties</c>, <c>items</c> and
/// <c>additionalProperties</c>. Linked into each OpenAPI test project so the three add-ons are held to the same rule.
/// </summary>
internal sealed class DocumentedSchema(JsonNode document)
{
    /// <summary>The response object of an operation, or <see langword="null"/> when the status is not documented.</summary>
    public JsonObject? Response(string path, string method, int status) =>
        document["paths"]?[path]?[method]?["responses"]?[status.ToString(System.Globalization.CultureInfo.InvariantCulture)]?.AsObject();

    /// <summary>The media types documented for a response.</summary>
    public IReadOnlyList<string> MediaTypes(string path, string method, int status) =>
        [.. Response(path, method, status)?["content"]?.AsObject().Select(c => c.Key) ?? []];

    /// <summary>The schema of one media type of a response.</summary>
    public JsonNode? Schema(string path, string method, int status, string mediaType) =>
        Response(path, method, status)?["content"]?[mediaType]?["schema"];

    /// <summary>The component id a schema refers to, if any.</summary>
    public static string? RefOf(JsonNode? schema) => schema?["$ref"]?.GetValue<string>().Split('/')[^1];

    /// <summary>Every way <paramref name="value"/> disagrees with <paramref name="schema"/>; empty when it is described.</summary>
    public IReadOnlyList<string> Validate(JsonNode schema, JsonNode? value)
    {
        var errors = new List<string>();
        Check(schema, value, "$", errors);
        return errors;
    }

    private JsonObject Resolve(JsonNode schema)
    {
        while (RefOf(schema) is { } id)
        {
            schema = document["components"]!["schemas"]![id]!;
        }

        return schema.AsObject();
    }

    /// <param name="composed">
    /// Property names documented by the other parts of an enclosing <c>allOf</c>: a part does not report them as
    /// undocumented (<c>allOf: [ApiResponseOfUser, { properties: { tag } }]</c> documents success, data and tag).
    /// </param>
    private void Check(JsonNode schemaNode, JsonNode? value, string at, List<string> errors, IReadOnlySet<string>? composed = null)
    {
        var schema = Resolve(schemaNode);
        var types = Types(schema, out var nullable);

        if (schema["allOf"] is JsonArray parts)
        {
            var names = new HashSet<string>(composed ?? new HashSet<string>(), StringComparer.Ordinal);
            CollectProperties(schema, names);
            foreach (var part in parts)
            {
                if (value is not null || !nullable)
                {
                    Check(part!, value, at, errors, names);
                }
            }
        }

        foreach (var keyword in new[] { "oneOf", "anyOf" })
        {
            if (schema[keyword] is not JsonArray alternatives)
            {
                continue;
            }

            var matching = alternatives.Count(a => Validate(a!, value).Count == 0);
            if (matching == 0 || (keyword == "oneOf" && matching > 1))
            {
                errors.Add($"{at}: matches {matching} of the {keyword} alternatives");
            }
        }

        if (value is null)
        {
            if (!nullable && (types.Count > 0 || schema["properties"] is not null))
            {
                errors.Add($"{at}: is null, the schema is not nullable");
            }

            return;
        }

        var kind = value switch
        {
            JsonObject => "object",
            JsonArray => "array",
            _ => value.GetValueKind() switch
            {
                JsonValueKind.String => "string",
                JsonValueKind.True or JsonValueKind.False => "boolean",
                JsonValueKind.Number => value.ToJsonString().Contains('.', StringComparison.Ordinal) ? "number" : "integer",
                _ => "null",
            },
        };
        if (types.Count > 0 && !types.Contains(kind) && !(kind == "integer" && types.Contains("number")))
        {
            errors.Add($"{at}: is {kind}, documented as {string.Join("|", types)}");
            return;
        }

        if (schema["enum"] is JsonArray values && values.Any(v => v is not null)
            && !values.Any(v => v?.ToJsonString() == value.ToJsonString()))
        {
            errors.Add($"{at}: {value.ToJsonString()} is not one of the documented values");
        }

        if (value is JsonObject obj)
        {
            CheckObject(schema, obj, at, errors, composed);
        }
        else if (value is JsonArray array && schema["items"] is { } items)
        {
            for (var i = 0; i < array.Count; i++)
            {
                Check(items, array[i], $"{at}[{i}]", errors);
            }
        }
    }

    /// <summary>The property names <paramref name="schema"/> documents, its <c>allOf</c> parts included.</summary>
    private void CollectProperties(JsonObject schema, HashSet<string> names)
    {
        foreach (var (name, _) in schema["properties"]?.AsObject() ?? [])
        {
            names.Add(name);
        }

        foreach (var part in schema["allOf"]?.AsArray() ?? [])
        {
            CollectProperties(Resolve(part!), names);
        }
    }

    private void CheckObject(JsonObject schema, JsonObject value, string at, List<string> errors, IReadOnlySet<string>? composed)
    {
        foreach (var required in schema["required"]?.AsArray() ?? [])
        {
            if (!value.ContainsKey(required!.GetValue<string>()))
            {
                errors.Add($"{at}: required '{required}' is missing");
            }
        }

        var properties = schema["properties"]?.AsObject();
        var additional = schema["additionalProperties"];
        foreach (var (name, child) in value)
        {
            if (properties?[name] is { } property)
            {
                Check(property, child, $"{at}.{name}", errors);
            }
            else if (additional is JsonValue allowed && allowed.GetValueKind() == JsonValueKind.False)
            {
                errors.Add($"{at}: '{name}' is not documented and additional properties are not allowed");
            }
            else if (additional is JsonObject additionalSchema)
            {
                Check(additionalSchema, child, $"{at}.{name}", errors);
            }
            else if (properties is not null && composed?.Contains(name) != true
                && schema["allOf"] is null && schema["oneOf"] is null && schema["anyOf"] is null)
            {
                errors.Add($"{at}: '{name}' is not documented");
            }
        }
    }

    /// <summary>The JSON types a schema allows, without <c>null</c>; <paramref name="nullable"/> says whether null is allowed.</summary>
    private static List<string> Types(JsonObject schema, out bool nullable)
    {
        var declared = schema["type"] switch
        {
            JsonArray array => array.Select(t => t!.GetValue<string>()).ToList(),
            JsonValue single => [single.GetValue<string>()],
            _ => [],
        };
        var values = schema["enum"] as JsonArray;
        nullable = declared.Contains("null")
            || schema["nullable"]?.GetValue<bool>() == true
            || values?.Any(v => v is null) == true;

        // "type": "null" (3.1) or "enum": [null] (3.0): null and nothing else.
        var onlyNull = declared is ["null"] || (declared.Count == 0 && values is { Count: > 0 } && values.All(v => v is null));
        return onlyNull ? ["null"] : [.. declared.Where(t => t != "null")];
    }
}
