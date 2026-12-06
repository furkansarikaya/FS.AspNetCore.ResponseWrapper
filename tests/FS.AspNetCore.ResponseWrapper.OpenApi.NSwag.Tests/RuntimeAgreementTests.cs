using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests;

/// <summary>The documented schema must describe what the core really serializes.</summary>
public sealed class RuntimeAgreementTests
{
    [Theory]
    [InlineData("GET", "/api/users/1", "/api/users/{id}", "200")]
    [InlineData("GET", "/api/users", "/api/users", "200")]
    [InlineData("GET", "/api/users/paged", "/api/users/paged", "200")]
    [InlineData("GET", "/api/users/duck", "/api/users/duck", "200")]
    [InlineData("GET", "/api/users/custom", "/api/users/custom", "200")]
    [InlineData("GET", "/api/users/count", "/api/users/count", "200")]
    [InlineData("GET", "/api/users/result", "/api/users/result", "200")]
    [InlineData("GET", "/api/users/envelope-page", "/api/users/envelope-page", "200")]
    [InlineData("GET", "/min/wrapped", "/min/wrapped", "200")]
    [InlineData("GET", "/min/result", "/min/result", "200")]
    [InlineData("GET", "/min/result-void", "/min/result-void", "200")]
    [InlineData("GET", "/api/users/result-void", "/api/users/result-void", "200")]
    [InlineData("GET", "/min/list", "/min/list", "200")]
    [InlineData("GET", "/min/paged", "/min/paged", "200")]
    [InlineData("GET", "/api/users/2", "/api/users/{id}", "404")]
    [InlineData("GET", "/api/users/boom", "/api/users/boom", "500")]
    [InlineData("GET", "/min/not-found/2", "/min/not-found/{id}", "404")]
    [InlineData("POST", "/api/users", "/api/users", "400")]
    public async Task Response_WrappedOperation_HasOnlyDocumentedProperties(string method, string url, string docPath, string status)
    {
        await using var app = await NSwagTestApp.StartAsync(NSwagTestApp.ConfigureSnapshotOptions);
        var document = await app.GetDocumentAsync();
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { });
        }

        using var response = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();

        response.StatusCode.ShouldBe((System.Net.HttpStatusCode)int.Parse(status, System.Globalization.CultureInfo.InvariantCulture));
        var documented = ResponseSchema(document, docPath, method.ToLowerInvariant(), status);
        AssertAgrees(body, documented, document, "$");
    }

    [Theory]
    [InlineData("GET", "/api/users/2", "/api/users/{id}", "404")]
    [InlineData("POST", "/api/users", "/api/users", "400")]
    [InlineData("GET", "/api/users/boom", "/api/users/boom", "500")]
    public async Task Response_ProblemDetailsMode_ErrorIsDescribedByTheDocument(string method, string url, string docPath, string status)
    {
        await using var app = await NSwagTestApp.StartAsync(o => o.ErrorFormat = Models.ErrorResponseFormat.ProblemDetails);
        var document = await app.GetDocumentAsync();
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { });
        }

        using var response = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();

        response.StatusCode.ShouldBe((System.Net.HttpStatusCode)int.Parse(status, System.Globalization.CultureInfo.InvariantCulture));
        var schema = Resolve(document, document["paths"]![docPath]![method.ToLowerInvariant()]!["responses"]![status]!["content"]!["application/problem+json"]!["schema"]!.AsObject());
        AssertAgrees(body, schema, document, "$");
        body["traceId"].ShouldNotBeNull();
    }

    [Fact]
    public async Task Response_PageEndpoint_DocumentsDataAsItemsOnly()
    {
        await using var app = await NSwagTestApp.StartAsync(NSwagTestApp.ConfigureSnapshotOptions);
        var document = await app.GetDocumentAsync();

        var body = JsonNode.Parse(await app.Client.GetStringAsync("/api/users/paged", TestContext.Current.CancellationToken))!.AsObject();

        var data = ResponseSchema(document, "/api/users/paged", "get", "200")["properties"]!["data"]!.AsObject();
        body["data"]!.AsObject().Select(p => p.Key).ShouldBe(["items"]);
        data["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["items"]);
        body["metadata"]!["pagination"].ShouldNotBeNull();
    }

    private static JsonObject ResponseSchema(JsonObject document, string path, string method, string status) =>
        Resolve(document, document["paths"]![path]![method]!["responses"]![status]!["content"]!["application/json"]!["schema"]!.AsObject());

    private static JsonObject Resolve(JsonObject document, JsonObject schema)
    {
        if (schema["$ref"]?.GetValue<string>() is { } reference)
        {
            return document["components"]!["schemas"]![reference.Split('/')[^1]]!.AsObject();
        }

        return (schema["oneOf"]?[0] ?? schema["allOf"]?[0]) is JsonObject nullableReference ? Resolve(document, nullableReference) : schema;
    }

    /// <summary>Every runtime property is documented; every required documented property is present.</summary>
    private static void AssertAgrees(JsonObject value, JsonObject schema, JsonObject document, string location)
    {
        var properties = schema["properties"]!.AsObject();
        foreach (var (name, child) in value)
        {
            properties.ContainsKey(name).ShouldBeTrue($"{location}.{name} is returned but not documented");
            if (name == "metadata" && child is JsonObject metadata)
            {
                AssertAgrees(metadata, Resolve(document, properties[name]!.AsObject()), document, location + ".metadata");
            }

            if (name == "data" && child is JsonObject data && Resolve(document, properties[name]!.AsObject())["properties"] is not null)
            {
                AssertAgrees(data, Resolve(document, properties[name]!.AsObject()), document, location + ".data");
            }

            if (name == "pagination" && child is JsonObject pagination)
            {
                AssertAgrees(pagination, Resolve(document, properties[name]!.AsObject()), document, location + ".pagination");
            }
        }

        foreach (var required in schema["required"]?.AsArray().Select(r => r!.GetValue<string>()) ?? [])
        {
            value.ContainsKey(required).ShouldBeTrue($"{location}.{required} is documented as required but missing");
        }
    }
}
