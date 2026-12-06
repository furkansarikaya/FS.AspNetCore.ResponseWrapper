using System.Net;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

public sealed class ErrorHandlingTests
{
    [Theory]
    [InlineData("/api/errors/not-found", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("/api/errors/validation", HttpStatusCode.BadRequest, "VALIDATION_ERROR")]
    [InlineData("/api/errors/conflict", HttpStatusCode.Conflict, "CONFLICT")]
    [InlineData("/api/errors/unauthorized", HttpStatusCode.Unauthorized, "UNAUTHORIZED")]
    [InlineData("/api/errors/forbidden", HttpStatusCode.Forbidden, "FORBIDDEN")]
    [InlineData("/api/errors/bad-request", HttpStatusCode.BadRequest, "BAD_REQUEST")]
    [InlineData("/api/errors/business", HttpStatusCode.BadRequest, "INSUFFICIENT_FUNDS")]
    [InlineData("/api/errors/timeout", HttpStatusCode.RequestTimeout, "TIMEOUT")]
    [InlineData("/api/errors/too-many", HttpStatusCode.TooManyRequests, "TOO_MANY_REQUESTS")]
    [InlineData("/api/errors/unavailable", HttpStatusCode.ServiceUnavailable, "SERVICE_UNAVAILABLE")]
    [InlineData("/api/errors/custom-status", HttpStatusCode.Gone, "RESOURCE_GONE")]
    public async Task BuiltInException_MapsToHttpStatusAndErrorCode(string url, HttpStatusCode status, string code)
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync(url);

        response.StatusCode.ShouldBe(status);
        response.MediaType.ShouldBe("application/json");
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("statusCode").GetString().ShouldBe(code);
        json.GetProperty("errors").GetArrayLength().ShouldBeGreaterThan(0);
        json.GetProperty("metadata").GetProperty("requestId").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task NotFoundException_UsesConfiguredMessageAndExceptionDetail()
    {
        await using var app = await TestApp.StartAsync(configureErrors: e => e.NotFoundErrorMessage = "Kayıt bulunamadı");

        var response = await app.GetAsync("/api/errors/not-found");

        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("Kayıt bulunamadı");
        json.GetProperty("errors")[0].GetString().ShouldBe("User (42) was not found.");
    }

    [Fact]
    public async Task ValidationException_ReturnsEachFailureMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/errors/validation");

        response.Json.GetProperty("errors")[0].GetString().ShouldBe("Email is required");
    }

    [Fact]
    public async Task UnhandledException_Returns500WithoutLeakingExceptionMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/errors/unhandled");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Body.ShouldNotContain("secret");
        response.Body.ShouldNotContain("connection string");
    }

    [Fact]
    public async Task UnhandledException_UsesConfiguredUnexpectedErrorMessage()
    {
        await using var app = await TestApp.StartAsync(configureErrors: e => e.UnexpectedErrorMessage = "Beklenmeyen hata");

        var response = await app.GetAsync("/api/errors/unhandled");

        response.Json.GetProperty("message").GetString().ShouldBe("Beklenmeyen hata");
    }

    [Fact]
    public async Task ErrorCodeInExceptionData_IsUsedAsStatusCode()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/errors/error-code-in-data");

        response.Json.GetProperty("statusCode").GetString().ShouldBe("CUSTOM_CODE");
    }

    [Fact]
    public async Task WrapErrorResponsesDisabled_LeavesExceptionToFrameworkHandler()
    {
        await using var app = await TestApp.StartAsync(o => o.WrapErrorResponses = false);

        var response = await app.GetAsync("/api/errors/not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Body.ShouldNotContain("success");
    }

    [Fact]
    public async Task NoExceptionHandling_LetsExceptionPropagate()
    {
        await using var app = await TestApp.StartAsync(errorPipeline: ErrorPipeline.None);

        await Should.ThrowAsync<Exception>(() => app.GetAsync("/api/errors/not-found"));
    }
}
