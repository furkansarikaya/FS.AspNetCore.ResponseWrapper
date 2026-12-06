using System.Text.Json.Nodes;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Tests.Infrastructure;

/// <summary>Read access to a served OpenAPI document as JSON, the way a client sees it.</summary>
public sealed class OpenApiDoc(JsonNode root)
{
    public JsonNode Root { get; } = root;

    public JsonObject Schemas => Root["components"]!["schemas"]!.AsObject();

    public JsonObject Responses(string path, string method) =>
        Root["paths"]![path]![method]!["responses"]!.AsObject();

    /// <summary>The response schema of one operation and status; <see langword="null"/> when it has no body.</summary>
    public JsonNode? Schema(string path, string method, string status, string mediaType = "application/json") =>
        Responses(path, method)[status]!["content"]?[mediaType]?["schema"];

    /// <summary>The component id a response refers to.</summary>
    public string? Ref(string path, string method, string status, string mediaType = "application/json") =>
        RefOf(Schema(path, method, status, mediaType));

    public static string? RefOf(JsonNode? schema) =>
        schema?["$ref"]?.GetValue<string>().Split('/')[^1];

    /// <summary>Follows a <c>$ref</c> to its component; returns inline schemas unchanged.</summary>
    public JsonObject Resolve(JsonNode schema) =>
        (RefOf(schema) is { } id ? Schemas[id]! : schema).AsObject();

    public JsonObject Component(string id) => Schemas[id]!.AsObject();

    public static IReadOnlyList<string> PropertyNames(JsonObject schema) =>
        [.. schema["properties"]!.AsObject().Select(p => p.Key)];

    public static IReadOnlyList<string> Required(JsonObject schema) =>
        [.. schema["required"]?.AsArray().Select(n => n!.GetValue<string>()) ?? []];
}
