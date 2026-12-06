using System.Net;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

/// <summary>
/// <c>[ApiController]</c> actions that return Minimal API results (<c>TypedResults</c>, <c>Results&lt;...&gt;</c>,
/// <c>IResult</c>) follow the same rules as object results and as the Minimal API filter.
/// </summary>
public sealed class MvcHttpResultTests
{
    private const string Base = "/api/http-results";

    [Fact]
    public async Task ApiController_TypedOk_IsWrappedInSuccessEnvelope()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/ok");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Json.GetProperty("success").GetBoolean().ShouldBeTrue();
        response.Json.GetProperty("data").GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task ApiController_TypedCreated_KeepsStatusAndLocation()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.PostAsync($"{Base}/created");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location!.OriginalString.ShouldBe("/api/users/7");
        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(7);
    }

    [Fact]
    public async Task ApiController_ResultsUnionNotFound_IsErrorEnvelope()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/union/2");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("statusCode").GetString().ShouldBe("NOT_FOUND");
    }

    [Fact]
    public async Task ApiController_ResultsUnionOk_IsWrapped()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/union/1");

        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task ApiController_TaskOfIResultNotFound_IsErrorEnvelope()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/iresult-not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Json.GetProperty("message").GetString().ShouldBe("Resource not found");
    }

    [Fact]
    public async Task ApiController_TypedProblem_UsesDetailAsMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/problem");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("message").GetString().ShouldBe("Quota exceeded");
    }

    [Fact]
    public async Task ApiController_TypedBadRequestWithObject_KeepsObjectAsData()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/bad-request-object");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("data").GetProperty("name").GetString().ShouldBe("Invalid");
    }

    [Fact]
    public async Task ApiController_TypedBadRequestWithObjectInProblemDetailsMode_KeepsApplicationResponse()
    {
        await using var app = await TestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        var response = await app.GetAsync($"{Base}/bad-request-object");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Invalid");
    }

    [Fact]
    public async Task ApiController_TypedProblemInProblemDetailsMode_WritesRfc9457WithCode()
    {
        await using var app = await TestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        var response = await app.GetAsync($"{Base}/problem");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("code").GetString().ShouldBe("CONFLICT");
        response.Json.GetProperty("title").GetString().ShouldBe("Quota exceeded");
    }

    [Fact]
    public async Task ApiController_TypedOkOfExcludedType_IsWrittenUnchanged()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedTypes = [typeof(UserDto)]);

        var response = await app.GetAsync($"{Base}/ok");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task ApiController_TypedOkOnExcludedPath_IsWrittenUnchanged()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedPaths = [Base]);

        var response = await app.GetAsync($"{Base}/ok");

        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task ApiController_TypedOkOfPolymorphicType_KeepsDiscriminator()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/polymorphic");

        response.Json.GetProperty("data").GetProperty("$type").GetString().ShouldBe("circle");
    }

    [Fact]
    public async Task ApiController_TypedText_IsWrittenUnchanged()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/text");

        response.Body.ShouldBe("plain text");
    }

    [Fact]
    public async Task ApiController_TypedNoContent_IsWrittenUnchanged()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/no-content");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task ApiController_TypedOkWithSkipAttribute_IsWrittenUnchanged()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/skipped");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Linus");
    }

    [Fact]
    public async Task ApiController_TypedOkWithSuccessWrappingDisabled_IsWrittenUnchanged()
    {
        await using var app = await TestApp.StartAsync(o => o.WrapSuccessResponses = false);

        var response = await app.GetAsync($"{Base}/ok");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task ApiController_TypedNotFoundWithErrorWrappingDisabled_IsWrittenUnchanged()
    {
        await using var app = await TestApp.StartAsync(o => o.WrapErrorResponses = false);

        var response = await app.GetAsync($"{Base}/iresult-not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task NonApiController_TypedOk_IsWrittenUnchanged()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/plain-http-results/ok");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Plain");
    }
}
