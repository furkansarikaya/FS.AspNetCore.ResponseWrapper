using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.Testing;
using FS.AspNetCore.ResponseWrapper.OpenApi.Tests.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Tests;

/// <summary>
/// The runtime is the source of truth: every property a response of the same server contains is documented, and every
/// documented required property is present — for the envelope, its metadata, the pagination block and page data.
/// </summary>
public sealed class RuntimeAgreementTests
{
    [Theory]
    [InlineData("GET", "/api/users/1", null, "/api/users/{id}", 200)]
    [InlineData("GET", "/api/users", null, "/api/users", 200)]
    [InlineData("POST", "/api/users", """{"name":"Grace"}""", "/api/users", 201)]
    [InlineData("GET", "/api/users/paged", null, "/api/users/paged", 200)]
    [InlineData("GET", "/api/users/duck", null, "/api/users/duck", 200)]
    [InlineData("GET", "/api/users/mapped", null, "/api/users/mapped", 200)]
    [InlineData("GET", "/api/users/count", null, "/api/users/count", 200)]
    [InlineData("GET", "/api/users/result", null, "/api/users/result", 200)]
    [InlineData("GET", "/api/users/envelope", null, "/api/users/envelope", 200)]
    [InlineData("GET", "/api/users/envelope-page", null, "/api/users/envelope-page", 200)]
    [InlineData("GET", "/minimal/wrapped/user", null, "/minimal/wrapped/user", 200)]
    [InlineData("GET", "/minimal/wrapped/names", null, "/minimal/wrapped/names", 200)]
    [InlineData("GET", "/minimal/wrapped/paged", null, "/minimal/wrapped/paged", 200)]
    [InlineData("GET", "/minimal/result", null, "/minimal/result", 200)]
    [InlineData("DELETE", "/minimal/result-void", null, "/minimal/result-void", 200)]
    [InlineData("DELETE", "/api/users/result-void", null, "/api/users/result-void", 200)]
    [InlineData("GET", "/api/users/9", null, "/api/users/{id}", 404)]
    [InlineData("POST", "/api/users", "{}", "/api/users", 400)]
    [InlineData("GET", "/minimal/wrapped/fail", null, "/minimal/wrapped/fail", 500)]
    public async Task Response_Body_IsDescribedByTheDocument(string method, string url, string? body, string path, int status)
    {
        await using var app = await OpenApiTestApp.StartAsync();
        var doc = await app.GetDocumentNodeAsync();

        var (actualStatus, response) = await app.SendAsync(new HttpMethod(method), url, body);

        actualStatus.ShouldBe(status);
        var envelope = doc.Resolve(doc.Schema(path, method.ToLowerInvariant(), status.ToString(System.Globalization.CultureInfo.InvariantCulture))!);
        AssertDescribes(envelope, response, "envelope");
        var metadata = doc.Resolve(envelope["properties"]!["metadata"]!);
        if (response["metadata"] is JsonObject actualMetadata)
        {
            // An action that returns its own ApiResponse<T> is written as-is, without metadata (not required).
            AssertDescribes(metadata, actualMetadata, "metadata");
        }

        if (response["data"] is JsonObject data && envelope["properties"]!["data"] is { } dataSchema
            && doc.Resolve(dataSchema)["properties"] is not null)
        {
            AssertDescribes(doc.Resolve(dataSchema), data, "data");
        }

        if (response["metadata"]?["pagination"] is JsonObject pagination)
        {
            AssertDescribes(doc.Resolve(metadata["properties"]!["pagination"]!["oneOf"]![1]!), pagination, "pagination");
            AssertDescribes(envelope["properties"]!["data"]!.AsObject(), response["data"]!.AsObject(), "page data");
        }

        if (response["validationErrors"] is not null)
        {
            envelope["properties"]!["validationErrors"].ShouldNotBeNull();
        }
    }

    [Theory]
    [InlineData("GET", "/api/users/9", null, "/api/users/{id}", 404)]
    [InlineData("POST", "/api/users", "{}", "/api/users", 400)]
    [InlineData("GET", "/minimal/wrapped/fail", null, "/minimal/wrapped/fail", 500)]
    public async Task ProblemDetailsFormat_ErrorBody_IsDescribedByTheDocument(string method, string url, string? body, string path, int status)
    {
        await using var app = await OpenApiTestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);
        var doc = await app.GetDocumentNodeAsync();

        var (actualStatus, response) = await app.SendAsync(new HttpMethod(method), url, body);

        actualStatus.ShouldBe(status);
        var schema = doc.Schema(
            path, method.ToLowerInvariant(), status.ToString(System.Globalization.CultureInfo.InvariantCulture), "application/problem+json")!;
        new DocumentedSchema(doc.Root).Validate(schema, response).ShouldBeEmpty();
    }

    private static void AssertDescribes(JsonObject schema, JsonObject actual, string what)
    {
        var documented = OpenApiDoc.PropertyNames(schema);
        foreach (var (name, _) in actual)
        {
            documented.ShouldContain(name, $"{what}: runtime property '{name}' is not documented");
        }

        foreach (var required in OpenApiDoc.Required(schema))
        {
            actual.ContainsKey(required).ShouldBeTrue($"{what}: required property '{required}' is missing at runtime");
        }
    }
}
