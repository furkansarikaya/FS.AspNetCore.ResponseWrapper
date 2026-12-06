using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.OpenApi.Testing;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests;

/// <summary>The documented schema must match what the same server actually serializes.</summary>
public sealed class RuntimeAgreementTests
{
    [Theory]
    [InlineData("/api/users/1", "/api/users/{id}", "get", "200")]
    [InlineData("/api/users", "/api/users", "get", "200")]
    [InlineData("/api/users/page", "/api/users/page", "get", "200")]
    [InlineData("/api/users/duck", "/api/users/duck", "get", "200")]
    [InlineData("/api/users/custom", "/api/users/custom", "get", "200")]
    [InlineData("/api/users/count", "/api/users/count", "get", "200")]
    [InlineData("/api/users/result/1", "/api/users/result/{id}", "get", "200")]
    [InlineData("/api/users/result-void", "/api/users/result-void", "get", "200")]
    [InlineData("/min/result-void", "/min/result-void", "get", "200")]
    [InlineData("/min/wrapped", "/min/wrapped", "get", "200")]
    [InlineData("/min/list", "/min/list", "get", "200")]
    [InlineData("/min/result/1", "/min/result/{id}", "get", "200")]
    [InlineData("/api/users/404", "/api/users/{id}", "get", "404")]
    [InlineData("/api/users/fail", "/api/users/fail", "get", "500")]
    [InlineData("/min/typed/404", "/min/typed/{id}", "get", "404")]
    public async Task Response_Body_IsDescribedByTheDocument(string url, string path, string method, string status)
    {
        await using var app = await SwaggerTestApp.StartAsync();
        var doc = await app.GetDocumentAsync();

        var body = await app.GetJsonAsync(url);

        var envelope = Resolve(doc, doc.Schema(path, method, status)!);
        AssertDescribes(envelope, body.AsObject(), "envelope");
        AssertDescribes(Resolve(doc, envelope["properties"]!["metadata"]!), body["metadata"]!.AsObject(), "metadata");
        if (body["metadata"]!["pagination"] is JsonObject pagination)
        {
            var metadata = Resolve(doc, envelope["properties"]!["metadata"]!);
            AssertDescribes(Resolve(doc, metadata["properties"]!["pagination"]!), pagination, "pagination");
        }
    }

    [Theory]
    [InlineData("/api/users/page", "/api/users/page")]
    [InlineData("/api/users/duck", "/api/users/duck")]
    [InlineData("/api/users/custom", "/api/users/custom")]
    public async Task PageResponse_Data_IsItemsOnlyAsDocumented(string url, string path)
    {
        await using var app = await SwaggerTestApp.StartAsync();
        var doc = await app.GetDocumentAsync();

        var body = await app.GetJsonAsync(url);

        var data = Resolve(doc, doc.Schema(path, "get", "200")!)["properties"]!["data"]!;
        AssertDescribes(data, body["data"]!.AsObject(), "page data");
        body["metadata"]!["pagination"].ShouldNotBeNull();
    }

    [Fact]
    public async Task EnvelopeOfAPage_Data_IsTheFullPageObjectBecauseTheRuntimeWritesItAsIs()
    {
        await using var app = await SwaggerTestApp.StartAsync();
        var doc = await app.GetDocumentAsync();

        var body = await app.GetJsonAsync("/api/users/envelope-page");

        var data = Resolve(doc, Resolve(doc, doc.Schema("/api/users/envelope-page", "get", "200")!)["properties"]!["data"]!);
        AssertDescribes(data, body["data"]!.AsObject(), "as-is page data");
    }

    [Theory]
    [InlineData("GET", "/api/users/404", null, "/api/users/{id}", "404")]
    [InlineData("POST", "/api/users", "{}", "/api/users", "400")]
    [InlineData("GET", "/api/users/fail", null, "/api/users/fail", "500")]
    public async Task ProblemDetailsFormat_ErrorBody_IsDescribedByTheDocument(string method, string url, string? body, string path, string status)
    {
        await using var app = await SwaggerTestApp.StartAsync(o => o.ErrorFormat = Models.ErrorResponseFormat.ProblemDetails);
        var doc = await app.GetDocumentAsync();

        var (actualStatus, response) = await app.SendAsync(new HttpMethod(method), url, body);

        ((int)actualStatus).ToString(System.Globalization.CultureInfo.InvariantCulture).ShouldBe(status);
        var schema = doc.Schema(path, method.ToLowerInvariant(), status, "application/problem+json")!;
        new DocumentedSchema(doc).Validate(schema, response).ShouldBeEmpty();
        response["traceId"].ShouldNotBeNull();
    }

    private static JsonNode Resolve(JsonNode doc, JsonNode schema) =>
        schema["$ref"]?.GetValue<string>() is { } reference
            ? doc["components"]!["schemas"]![reference.Split('/')[^1]]!
            : schema["allOf"]?[0] is { } wrapped ? Resolve(doc, wrapped) : schema;

    private static void AssertDescribes(JsonNode schema, JsonObject actual, string what)
    {
        var documented = schema["properties"]!.AsObject().Select(p => p.Key).ToHashSet();
        foreach (var name in actual.Select(p => p.Key))
        {
            documented.ShouldContain(name, $"{what}: runtime property '{name}' is not documented");
        }

        foreach (var required in schema["required"]?.AsArray().Select(n => n!.GetValue<string>()) ?? [])
        {
            actual.ContainsKey(required).ShouldBeTrue($"{what}: required property '{required}' is missing at runtime");
        }
    }
}
