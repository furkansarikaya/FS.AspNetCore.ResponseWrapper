using System.Net;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

public sealed class OptionsTests
{
    [Fact]
    public async Task ExcludedPath_SuccessResponse_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedPaths = ["/health"]);

        var response = await app.GetAsync("/health");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("id").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task ExcludedPath_TrailingSlash_ExcludesPathsBelowIt()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedPaths = ["/api/users/"]);

        var response = await app.GetAsync("/api/users/5");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("id").GetInt32().ShouldBe(5);
    }

    [Fact]
    public async Task ExcludedPath_TrailingSlash_ErrorResponseIsNotWrapped()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedPaths = ["/health/"]);

        var response = await app.GetAsync("/health/boom");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Body.ShouldNotContain("success");
    }

    [Fact]
    public async Task ExcludedPath_IsCaseInsensitive()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedPaths = ["/HEALTH"]);

        var response = await app.GetAsync("/health");

        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task ExcludedPath_ErrorResponse_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedPaths = ["/health"]);

        var response = await app.GetAsync("/health/boom");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Body.ShouldNotContain("success");
    }

    [Fact]
    public async Task WrapSuccessResponsesDisabled_ReturnsRawObject()
    {
        await using var app = await TestApp.StartAsync(o => o.WrapSuccessResponses = false);

        var response = await app.GetAsync("/api/users/5");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("id").GetInt32().ShouldBe(5);
    }

    [Fact]
    public async Task ExecutionTimeTrackingEnabled_IncludesExecutionTime()
    {
        await using var app = await TestApp.StartAsync(o => o.EnableExecutionTimeTracking = true);

        var response = await app.GetAsync("/api/users/5");

        response.Json.GetProperty("metadata").TryGetProperty("executionTimeMs", out _).ShouldBeTrue();
    }

    [Fact]
    public async Task ExecutionTimeTrackingDisabled_OmitsExecutionTime()
    {
        await using var app = await TestApp.StartAsync(o => o.EnableExecutionTimeTracking = false);

        var response = await app.GetAsync("/api/users/5");

        var present = response.Json.GetProperty("metadata").TryGetProperty("executionTimeMs", out var value);

        (!present || value.ValueKind == System.Text.Json.JsonValueKind.Null).ShouldBeTrue();
    }

    [Fact]
    public async Task CorrelationIdHeader_IsEchoedInMetadata()
    {
        await using var app = await TestApp.StartAsync(o => o.EnableCorrelationId = true);

        var response = await app.GetAsync("/api/users/5", r => r.Headers.Add("X-Correlation-ID", "corr-123"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Json.GetProperty("metadata").GetProperty("correlationId").GetString().ShouldBe("corr-123");
    }
}
