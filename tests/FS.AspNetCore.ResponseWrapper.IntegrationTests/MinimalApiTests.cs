using System.Net;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

/// <summary>
/// Minimal API endpoints: <c>.WithResponseWrapper()</c> on a group or route, typed results, <c>Result&lt;T&gt;</c>
/// with and without the filter. Mirrors the MVC coverage in <see cref="EnvelopeTests"/> and <see cref="ErrorPathTests"/>.
/// Each test maps only its own endpoints: building minimal endpoints is the expensive part of starting a host.
/// </summary>
public sealed class MinimalApiTests
{
    private const string Api = "/minimal";

    // ----- Success path -----

    [Fact]
    public async Task WithResponseWrapper_PlainObject_ReturnsSuccessEnvelope()
    {
        await using var app = await StartAsync(api => api.MapGet("/user", () => new UserDto(1, "Ada")));

        var response = await app.GetAsync($"{Api}/user");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.MediaType.ShouldBe("application/json");
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeTrue();
        json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(1);
        json.GetProperty("data").GetProperty("name").GetString().ShouldBe("Ada");
        json.GetProperty("metadata").GetProperty("path").GetString().ShouldBe($"{Api}/user");
    }

    [Fact]
    public async Task WithResponseWrapper_TypedResultOfPolymorphicType_KeepsTypeDiscriminator()
    {
        await using var app = await StartAsync(api => api.MapGet("/shape", () => TypedResults.Ok<Shape>(new Circle(2))));

        var response = await app.GetAsync($"{Api}/shape");

        response.Json.GetProperty("data").GetRawText().ShouldBe("""{"$type":"circle","radius":2}""");
    }

    [Fact]
    public async Task WithResponseWrapper_HandlerReturningPolymorphicType_KeepsTypeDiscriminator()
    {
        await using var app = await StartAsync(api =>
        {
            api.MapGet("/shape-plain", Shape () => new Circle(2));
            api.MapGet("/shape-async", async Task<Shape> () =>
            {
                await Task.Yield();
                return new Circle(3);
            });
        });

        var plain = await app.GetAsync($"{Api}/shape-plain");
        var awaited = await app.GetAsync($"{Api}/shape-async");

        plain.Json.GetProperty("data").GetRawText().ShouldBe("""{"$type":"circle","radius":2}""");
        awaited.Json.GetProperty("data").GetRawText().ShouldBe("""{"$type":"circle","radius":3}""");
    }

    [Fact]
    public async Task Result_PolymorphicValueType_KeepsTypeDiscriminator()
    {
        await using var app = await StartAsync(api => api.MapGet("/shape-result", () => Result<Shape>.Success(new Circle(2))));

        var response = await app.GetAsync($"{Api}/shape-result");

        response.Json.GetProperty("data").GetRawText().ShouldBe("""{"$type":"circle","radius":2}""");
    }

    [Fact]
    public async Task WithResponseWrapper_OnSingleRoute_WrapsThatRoute()
    {
        await using var app = await TestApp.StartAsync(endpoints: e => e.MapGet("/single", () => new UserDto(1, "Ada")).WithResponseWrapper());

        var response = await app.GetAsync("/single");

        response.Json.GetProperty("data").GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task WithoutResponseWrapper_PlainObject_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync(endpoints: e => e.MapGet("/unwrapped", () => new UserDto(1, "Ada")));

        var response = await app.GetAsync("/unwrapped");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task WithResponseWrapper_StringValue_ReturnsEnvelopeWithStringData()
    {
        await using var app = await StartAsync(api => api.MapGet("/string", () => "hello"));

        var response = await app.GetAsync($"{Api}/string");

        response.MediaType.ShouldBe("application/json");
        response.Json.GetProperty("data").GetString().ShouldBe("hello");
    }

    [Fact]
    public async Task WithResponseWrapper_NullValue_Returns204()
    {
        await using var app = await StartAsync(api => api.MapGet("/null", UserDto? () => null));

        var response = await app.GetAsync($"{Api}/null");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task WithResponseWrapper_NullValueAndWrapSuccessResponsesDisabled_KeepsFrameworkBehavior()
    {
        await using var app = await StartAsync(api => api.MapGet("/null", UserDto? () => null), o => o.WrapSuccessResponses = false);

        var response = await app.GetAsync($"{Api}/null");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Body.ShouldBe("null");
    }

    [Fact]
    public async Task WithResponseWrapper_VoidHandler_PassesThroughEmpty()
    {
        await using var app = await StartAsync(api => api.MapGet("/void", () => { }));

        var response = await app.GetAsync($"{Api}/void");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task WithResponseWrapper_TypedOk_ReturnsEnvelopeWith200()
    {
        await using var app = await StartAsync(api => api.MapGet("/ok", () => TypedResults.Ok(new UserDto(1, "Ada"))));

        var response = await app.GetAsync($"{Api}/ok");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Json.GetProperty("success").GetBoolean().ShouldBeTrue();
        response.Json.GetProperty("data").GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task WithResponseWrapper_TypedOkWithNullValue_PassesThrough()
    {
        await using var app = await StartAsync(api => api.MapGet("/ok-null", () => TypedResults.Ok<UserDto?>(null)));

        var response = await app.GetAsync($"{Api}/ok-null");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Body.ShouldNotContain("success");
    }

    [Fact]
    public async Task WithResponseWrapper_TypedCreated_KeepsStatusAndLocation()
    {
        await using var app = await StartAsync(api =>
            api.MapPost("/created", () => TypedResults.Created("/minimal/users/9", new UserDto(9, "Grace"))));

        var response = await app.PostAsync($"{Api}/created");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location!.OriginalString.ShouldBe("/minimal/users/9");
        response.Json.GetProperty("success").GetBoolean().ShouldBeTrue();
        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(9);
    }

    [Fact]
    public async Task WithResponseWrapper_CreatedAtRoute_KeepsStatusAndGeneratedLocation()
    {
        await using var app = await StartAsync(api =>
        {
            api.MapGet("/users/{id:int}", (int id) => new UserDto(id, "Grace")).WithName("GetMinimalUser");
            api.MapPost("/created-at-route", () => TypedResults.CreatedAtRoute(new UserDto(9, "Grace"), "GetMinimalUser", new { id = 9 }));
        });

        var response = await app.PostAsync($"{Api}/created-at-route");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location!.AbsolutePath.ShouldBe("/minimal/users/9");
        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(9);
    }

    [Fact]
    public async Task WithResponseWrapper_TypedAccepted_KeepsStatusAndLocation()
    {
        await using var app = await StartAsync(api =>
            api.MapPost("/accepted", () => TypedResults.Accepted("/minimal/jobs/3", new UserDto(3, "Job"))));

        var response = await app.PostAsync($"{Api}/accepted");

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        response.Headers.Location!.OriginalString.ShouldBe("/minimal/jobs/3");
        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task WithResponseWrapper_AcceptedAtRoute_KeepsStatusAndGeneratedLocation()
    {
        await using var app = await StartAsync(api =>
        {
            api.MapGet("/jobs/{id:int}", (int id) => new UserDto(id, "Job")).WithName("GetMinimalJob");
            api.MapPost("/accepted-at-route", () => TypedResults.AcceptedAtRoute(new UserDto(3, "Job"), "GetMinimalJob", new { id = 3 }));
        });

        var response = await app.PostAsync($"{Api}/accepted-at-route");

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        response.Headers.Location!.AbsolutePath.ShouldBe("/minimal/jobs/3");
        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task WithResponseWrapper_CreatedAtUnknownRoute_FailsLikeTheFramework()
    {
        await using var app = await StartAsync(api =>
            api.MapPost("/created-at-missing", () => TypedResults.CreatedAtRoute(new UserDto(9, "Grace"), "NoSuchRoute")));

        var response = await app.PostAsync($"{Api}/created-at-missing");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
    }

    [Theory]
    [InlineData(1, HttpStatusCode.OK)]
    [InlineData(2, HttpStatusCode.NotFound)]
    public async Task WithResponseWrapper_ResultsUnion_WrapsTheReturnedBranch(int id, HttpStatusCode expected)
    {
        await using var app = await StartAsync(api => api.MapGet("/union/{id:int}", Results<Ok<UserDto>, NotFound> (int id) =>
            id == 1 ? TypedResults.Ok(new UserDto(1, "Ada")) : TypedResults.NotFound()));

        var response = await app.GetAsync($"{Api}/union/{id}");

        response.StatusCode.ShouldBe(expected);
        response.Json.GetProperty("success").GetBoolean().ShouldBe(expected == HttpStatusCode.OK);
    }

    [Fact]
    public async Task WithResponseWrapper_PagedResult_MovesPagingToMetadata()
    {
        await using var app = await StartAsync(api => api.MapGet("/paged", () => new PagedResult<UserDto>
        {
            Items = [new(1, "Ada"), new(2, "Linus")],
            Page = 1,
            PageSize = 2,
            TotalPages = 3,
            TotalItems = 6,
            HasNextPage = true,
        }));

        var response = await app.GetAsync($"{Api}/paged");

        var json = response.Json;
        json.GetProperty("data").GetProperty("items").GetArrayLength().ShouldBe(2);
        json.GetProperty("data").TryGetProperty("totalItems", out _).ShouldBeFalse();
        json.GetProperty("metadata").GetProperty("pagination").GetProperty("totalItems").GetInt64().ShouldBe(6);
    }

    [Fact]
    public async Task WithResponseWrapper_ResponseContext_SetsMessageCodeAndMetadata()
    {
        await using var app = await StartAsync(api => api.MapGet("/context", (IResponseContext context) =>
        {
            context.Message = "Loaded";
            context.StatusCode = "USER_LOADED";
            context.Metadata["source"] = "cache";
            return new UserDto(1, "Ada");
        }));

        var response = await app.GetAsync($"{Api}/context");

        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("Loaded");
        json.GetProperty("statusCode").GetString().ShouldBe("USER_LOADED");
        json.GetProperty("metadata").GetProperty("additional").GetProperty("source").GetString().ShouldBe("cache");
    }

    [Fact]
    public async Task WithResponseWrapper_RootImplementsIHasMessage_CopiesToEnvelopeAndKeepsData()
    {
        await using var app = await StartAsync(api =>
            api.MapGet("/login", () => new LoginResult { Token = "t", StatusCode = "LOGGED_IN", Message = "Welcome" }));

        var response = await app.GetAsync($"{Api}/login");

        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("Welcome");
        json.GetProperty("statusCode").GetString().ShouldBe("LOGGED_IN");
        json.GetProperty("data").GetProperty("message").GetString().ShouldBe("Welcome");
    }

    [Fact]
    public async Task WithResponseWrapper_Transformer_RunsBeforeWrapping()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/user", () => new UserDto(1, "Ada")),
            o => o.ResponseTransformers.Add(new UpperCaseNameTransformer()));

        var response = await app.GetAsync($"{Api}/user");

        response.Json.GetProperty("data").GetProperty("name").GetString().ShouldBe("ADA");
    }

    [Fact]
    public async Task WithResponseWrapper_Enricher_RunsOnEnvelope()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/user", () => new UserDto(1, "Ada")),
            o => o.ResponseEnrichers.Add(new MessageEnricher("enriched")));

        var response = await app.GetAsync($"{Api}/user");

        response.Json.GetProperty("message").GetString().ShouldBe("enriched");
    }

    [Fact]
    public async Task WithResponseWrapper_AlreadyEnvelopedValue_IsNotWrappedTwice()
    {
        await using var app = await StartAsync(api =>
            api.MapGet("/enveloped", () => new ApiResponse<UserDto> { Success = true, Data = new UserDto(1, "Ada"), Message = "manual" }));

        var response = await app.GetAsync($"{Api}/enveloped");

        response.Json.GetProperty("message").GetString().ShouldBe("manual");
        response.Json.GetProperty("data").GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task WithResponseWrapper_TypedOkWithEnvelopeValue_IsNotWrappedTwice()
    {
        await using var app = await StartAsync(api =>
            api.MapGet("/enveloped-ok", () => TypedResults.Ok(new ApiResponse<UserDto> { Success = true, Message = "manual" })));

        var response = await app.GetAsync($"{Api}/enveloped-ok");

        response.Json.GetProperty("message").GetString().ShouldBe("manual");
        response.Json.GetProperty("data").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task WithResponseWrapper_ExcludedValueType_IsNotWrapped()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/user", () => new UserDto(1, "Ada")),
            o => o.ExcludedTypes = [typeof(UserDto)]);

        var response = await app.GetAsync($"{Api}/user");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Theory]
    [InlineData(typeof(UserDto))]
    [InlineData(typeof(Ok<UserDto>))]
    public async Task WithResponseWrapper_TypedResultWithExcludedType_PassesThrough(Type excluded)
    {
        await using var app = await StartAsync(
            api => api.MapGet("/ok", () => TypedResults.Ok(new UserDto(1, "Ada"))),
            o => o.ExcludedTypes = [excluded]);

        var response = await app.GetAsync($"{Api}/ok");

        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task WithResponseWrapper_ResultExcludedValueType_WritesPlainValueWithStatus()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/result", () => Result<UserDto>.Success(new UserDto(9, "Grace")).WithHttpStatus(201)),
            o => o.ExcludedTypes = [typeof(UserDto)]);

        var response = await app.GetAsync($"{Api}/result");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Grace");
    }

    [Fact]
    public async Task WithResponseWrapper_SpecialResult_PassesThrough()
    {
        await using var app = await StartAsync(api => api.MapGet("/special", () => new SpecialJsonResult(new UserDto(1, "Ada"))));

        var response = await app.GetAsync($"{Api}/special");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task WithResponseWrapper_CorrelationIdHeader_IsEchoedInMetadataAndResponse()
    {
        await using var app = await StartAsync(api => api.MapGet("/user", () => new UserDto(1, "Ada")));

        var response = await app.GetAsync($"{Api}/user", r => r.Headers.Add("X-Correlation-ID", "corr-min"));

        response.Headers.GetValues("X-Correlation-ID").ShouldBe(["corr-min"]);
        response.Json.GetProperty("metadata").GetProperty("correlationId").GetString().ShouldBe("corr-min");
    }

    [Fact]
    public async Task WithResponseWrapper_OuterEndpointFilter_SeesEnvelopeStatusAndValue()
    {
        await using var app = await TestApp.StartAsync(endpoints: e => e.MapGroup(Api)
            .AddEndpointFilter(DescribeInnerResult)
            .WithResponseWrapper()
            .MapPost("/created", () => TypedResults.Created("/minimal/users/9", new UserDto(9, "Grace"))));

        var response = await app.PostAsync($"{Api}/created");

        response.Headers.GetValues("X-Inner-Result").ShouldBe(["201 ApiResponse`1"]);
    }

    [Fact]
    public async Task WithResponseWrapper_OuterEndpointFilter_SeesProblemDetailsErrorStatus()
    {
        await using var app = await TestApp.StartAsync(
            ProblemDetailsFormat,
            endpoints: e => e.MapGroup(Api)
                .AddEndpointFilter(DescribeInnerResult)
                .WithResponseWrapper()
                .MapGet("/not-found", () => TypedResults.NotFound()));

        var response = await app.GetAsync($"{Api}/not-found");

        response.Headers.GetValues("X-Inner-Result").ShouldBe(["404 -"]);
    }

    // ----- Pass-through -----

    [Fact]
    public async Task WithResponseWrapper_ContentResults_PassThrough()
    {
        await using var app = await StartAsync(api =>
        {
            api.MapGet("/text", () => TypedResults.Text("plain text"));
            api.MapGet("/bytes", () => TypedResults.Bytes([1, 2, 3], "application/octet-stream"));
            api.MapGet("/stream", () => TypedResults.Stream(new MemoryStream([1, 2, 3]), "application/octet-stream"));
        });

        var text = await app.GetAsync($"{Api}/text");
        var bytes = await app.GetAsync($"{Api}/bytes");
        var stream = await app.GetAsync($"{Api}/stream");

        text.MediaType.ShouldBe("text/plain");
        text.Body.ShouldBe("plain text");
        bytes.MediaType.ShouldBe("application/octet-stream");
        bytes.Body.ShouldBe("\u0001\u0002\u0003");
        stream.MediaType.ShouldBe("application/octet-stream");
        stream.Body.ShouldBe("\u0001\u0002\u0003");
    }

    [Fact]
    public async Task WithResponseWrapper_Redirect_PassesThrough()
    {
        await using var app = await StartAsync(api => api.MapGet("/redirect", () => TypedResults.Redirect("/elsewhere")));

        var response = await app.GetAsync($"{Api}/redirect");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.ShouldBe("/elsewhere");
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task SkipResponseWrapper_InWrappedGroup_IsNotWrapped()
    {
        await using var app = await StartAsync(api => api.MapGet("/skipped", () => new UserDto(1, "Ada")).SkipResponseWrapper());

        var response = await app.GetAsync($"{Api}/skipped");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task SkipApiResponseWrapperAttribute_OnHandler_IsNotWrapped()
    {
        await using var app = await StartAsync(api => api.MapGet("/skip-attribute", [SkipApiResponseWrapper] () => new UserDto(1, "Ada")));

        var response = await app.GetAsync($"{Api}/skip-attribute");

        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task SkipResponseWrapper_ErrorResult_IsNotWrapped()
    {
        await using var app = await StartAsync(api => api.MapGet("/not-found", () => TypedResults.NotFound()).SkipResponseWrapper());

        var response = await app.GetAsync($"{Api}/not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task WithResponseWrapper_ExcludedPath_IsNotWrapped()
    {
        await using var app = await StartAsync(api => api.MapGet("/user", () => new UserDto(1, "Ada")), o => o.ExcludedPaths = [Api]);

        var response = await app.GetAsync($"{Api}/user");

        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task WithResponseWrapper_WrapSuccessResponsesDisabled_ReturnsRawValueWithStatus()
    {
        await using var app = await StartAsync(
            api => api.MapPost("/created", () => TypedResults.Created("/minimal/users/9", new UserDto(9, "Grace"))),
            o => o.WrapSuccessResponses = false);

        var response = await app.PostAsync($"{Api}/created");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("id").GetInt32().ShouldBe(9);
    }

    [Fact]
    public async Task WithResponseWrapper_WrapSuccessResponsesDisabled_PlainObjectIsNotWrapped()
    {
        await using var app = await StartAsync(api => api.MapGet("/user", () => new UserDto(1, "Ada")), o => o.WrapSuccessResponses = false);

        var response = await app.GetAsync($"{Api}/user");

        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task WithResponseWrapper_OnControllerEndpoints_LeavesThemToTheMvcFilter()
    {
        await using var app = await TestApp.StartAsync(endpoints: e => e.MapControllers().WithResponseWrapper());

        var notFound = await app.GetAsync("/api/error-paths/not-found-message");
        var plain = await app.GetAsync("/plain");

        notFound.Json.GetProperty("message").GetString().ShouldBe("User 5 missing");
        notFound.Json.GetProperty("data").ValueKind.ShouldBe(JsonValueKind.Null);
        plain.Has("success").ShouldBeFalse();
    }

    // ----- Error results -----

    [Fact]
    public async Task WithResponseWrapper_Exception_ReturnsErrorEnvelopeThroughExceptionHandler()
    {
        await using var app = await StartAsync(api => api.MapGet("/throw", UserDto () => throw new NotFoundException("User", 7)));

        var response = await app.GetAsync($"{Api}/throw");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("statusCode").GetString().ShouldBe("NOT_FOUND");
        json.GetProperty("metadata").GetProperty("path").GetString().ShouldBe($"{Api}/throw");
    }

    [Fact]
    public async Task WithoutResponseWrapper_Exception_ReturnsProblemDetailsWithMappedStatus()
    {
        await using var app = await TestApp.StartAsync(
            endpoints: e => e.MapGet("/unwrapped-throw", UserDto () => throw new NotFoundException("User", 7)));

        var response = await app.GetAsync("/unwrapped-throw");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/problem+json");
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("status").GetInt32().ShouldBe(404);
        response.Json.GetProperty("code").GetString().ShouldBe("NOT_FOUND");
    }

    [Fact]
    public async Task WithoutResponseWrapper_UnmappedException_ReturnsProblemDetailsWithoutLeakingMessage()
    {
        await using var app = await TestApp.StartAsync(
            endpoints: e => e.MapGet("/unwrapped-boom", UserDto () => throw new InvalidOperationException("db host 10.0.0.5")));

        var response = await app.GetAsync("/unwrapped-boom");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.MediaType.ShouldBe("application/problem+json");
        response.Body.ShouldNotContain("10.0.0.5");
    }

    [Fact]
    public async Task UnmatchedRoute_Exception_ReturnsErrorEnvelope()
    {
        await using var app = await TestApp.StartAsync(
            endpoints: e => ((IApplicationBuilder)e).Use((HttpContext _, RequestDelegate _) => throw new NotFoundException("Tenant", 3)));

        var response = await app.GetAsync("/no-endpoint-here");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task WithResponseWrapper_ProblemResult_ReturnsErrorEnvelopeWithDetail()
    {
        await using var app = await StartAsync(api =>
            api.MapGet("/problem", () => TypedResults.Problem(detail: "Order 5 is locked", statusCode: 409)));

        var response = await app.GetAsync($"{Api}/problem");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.MediaType.ShouldBe("application/json");
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("message").GetString().ShouldBe("Order 5 is locked");
        json.GetProperty("statusCode").GetString().ShouldBe("CONFLICT");
        response.Has("title").ShouldBeFalse();
    }

    [Fact]
    public async Task WithResponseWrapper_ProblemResultWithTitleOnly_UsesTitleAsMessage()
    {
        await using var app = await StartAsync(api => api.MapGet("/locked", () => TypedResults.Problem(title: "Locked", statusCode: 423)));

        var response = await app.GetAsync($"{Api}/locked");

        response.StatusCode.ShouldBe((HttpStatusCode)423);
        response.Json.GetProperty("message").GetString().ShouldBe("Locked");
        response.Json.GetProperty("statusCode").GetString().ShouldBe("HTTP_423");
    }

    [Fact]
    public async Task WithResponseWrapper_ValidationProblem_ReturnsFieldErrors()
    {
        await using var app = await StartAsync(api => api.MapGet("/validation", () =>
            TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["required"] })));

        var response = await app.GetAsync($"{Api}/validation");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var json = response.Json;
        json.GetProperty("statusCode").GetString().ShouldBe("VALIDATION_ERROR");
        json.GetProperty("message").GetString().ShouldBe("Validation errors occurred");
        json.GetProperty("validationErrors").GetProperty("email")[0].GetString().ShouldBe("required");
        json.GetProperty("errors")[0].GetString().ShouldBe("required");
    }

    [Fact]
    public async Task WithResponseWrapper_NotFoundWithoutBody_UsesConfiguredMessage()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/not-found", () => TypedResults.NotFound()),
            configureErrors: e => e.NotFoundErrorMessage = "Kayıt yok");

        var response = await app.GetAsync($"{Api}/not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Json.GetProperty("message").GetString().ShouldBe("Kayıt yok");
        response.Json.GetProperty("statusCode").GetString().ShouldBe("NOT_FOUND");
    }

    [Fact]
    public async Task WithResponseWrapper_BadRequestWithObject_KeepsObjectAsData()
    {
        await using var app = await StartAsync(api => api.MapGet("/bad", () => TypedResults.BadRequest(new { reason = "quota" })));

        var response = await app.GetAsync($"{Api}/bad");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("data").GetProperty("reason").GetString().ShouldBe("quota");
        response.Json.GetProperty("statusCode").GetString().ShouldBe("BAD_REQUEST");
    }

    [Fact]
    public async Task WithResponseWrapper_BadRequestWithMessage_UsesMessage()
    {
        await using var app = await StartAsync(api => api.MapGet("/bad", () => TypedResults.BadRequest("Quota exceeded")));

        var response = await app.GetAsync($"{Api}/bad");

        response.Json.GetProperty("message").GetString().ShouldBe("Quota exceeded");
        response.Json.GetProperty("errors")[0].GetString().ShouldBe("Quota exceeded");
    }

    [Fact]
    public async Task WithResponseWrapper_BareStatusCode503_ReturnsErrorEnvelope()
    {
        await using var app = await StartAsync(api => api.MapGet("/down", () => TypedResults.StatusCode(503)));

        var response = await app.GetAsync($"{Api}/down");

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Json.GetProperty("statusCode").GetString().ShouldBe("SERVICE_UNAVAILABLE");
    }

    [Fact]
    public async Task WithResponseWrapper_ErrorResultWithEnvelopeBody_IsNotWrappedTwice()
    {
        await using var app = await StartAsync(api => api.MapGet("/bad", () =>
            TypedResults.BadRequest(new ApiResponse<UserDto> { Success = false, Message = "manual error" })));

        var response = await app.GetAsync($"{Api}/bad");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("message").GetString().ShouldBe("manual error");
        response.Json.GetProperty("data").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task WithResponseWrapper_WrapErrorResponsesDisabled_ErrorResultPassesThrough()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/problem", () => TypedResults.Problem(detail: "Order 5 is locked", statusCode: 409)),
            o => o.WrapErrorResponses = false);

        var response = await app.GetAsync($"{Api}/problem");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.MediaType.ShouldBe("application/problem+json");
        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task WithoutResponseWrapper_ErrorResult_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync(endpoints: e => e.MapGet("/not-found", () => TypedResults.NotFound()));

        var response = await app.GetAsync("/not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Body.ShouldBeEmpty();
    }

    // ----- Result<T> through the filter -----

    [Fact]
    public async Task WithResponseWrapper_ResultSuccess_ReturnsEnvelopeWithValue()
    {
        await using var app = await StartAsync(api => api.MapGet("/result", Result<UserDto> () => new UserDto(1, "Ada")));

        var response = await app.GetAsync($"{Api}/result");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Json.GetProperty("data").GetProperty("name").GetString().ShouldBe("Ada");
        response.Json.GetProperty("data").TryGetProperty("isSuccess", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task WithResponseWrapper_ResultWithHttpStatus_UsesStatusAndMessage()
    {
        await using var app = await StartAsync(api => api.MapGet("/result", () =>
            Result<UserDto>.Success(new UserDto(9, "Grace")).WithHttpStatus(201).WithMessage("Created")));

        var response = await app.GetAsync($"{Api}/result");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Json.GetProperty("message").GetString().ShouldBe("Created");
    }

    [Fact]
    public async Task WithResponseWrapper_ResultFailure_ReturnsErrorEnvelope()
    {
        await using var app = await StartAsync(api =>
            api.MapGet("/result", Result<UserDto> () => Error.NotFound("User 7 was not found", "USER_NOT_FOUND")));

        var response = await app.GetAsync($"{Api}/result");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("message").GetString().ShouldBe("User 7 was not found");
        json.GetProperty("statusCode").GetString().ShouldBe("USER_NOT_FOUND");
    }

    // ----- Result<T> without the filter -----

    [Fact]
    public async Task ResultWithoutFilter_Success_ReturnsEnvelope()
    {
        await using var app = await StartPlainAsync(e => e.MapGet("/result", Result<UserDto> () => new UserDto(1, "Ada")));

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.MediaType.ShouldBe("application/json");
        response.Json.GetProperty("success").GetBoolean().ShouldBeTrue();
        response.Json.GetProperty("data").GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task ResultWithoutFilter_ExcludedValueType_WritesPlainValue()
    {
        await using var app = await StartPlainAsync(
            e => e.MapGet("/result", Result<UserDto> () => new UserDto(1, "Ada")),
            o => o.ExcludedTypes = [typeof(UserDto)]);

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.MediaType.ShouldBe("application/json");
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task ResultWithoutFilter_EnvelopeFields_SetsMessageStatusCodeAndMetadata()
    {
        await using var app = await StartPlainAsync(e => e.MapGet("/result", () =>
            Result<UserDto>.Success(new UserDto(1, "Ada")).WithMessage("Loaded").WithStatusCode("USER_LOADED").WithMetadata("cache", "miss")));

        var response = await app.GetAsync("/result");

        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("Loaded");
        json.GetProperty("statusCode").GetString().ShouldBe("USER_LOADED");
        json.GetProperty("metadata").GetProperty("additional").GetProperty("cache").GetString().ShouldBe("miss");
    }

    [Fact]
    public async Task ResultWithoutFilter_HttpStatus201_ReturnsCreated()
    {
        await using var app = await StartPlainAsync(e =>
            e.MapGet("/result", () => Result<UserDto>.Success(new UserDto(9, "Grace")).WithHttpStatus(201)));

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(9);
    }

    [Fact]
    public async Task ResultWithoutFilter_Failure_ReturnsErrorEnvelopeInsteadOfThrowing()
    {
        await using var app = await StartPlainAsync(e =>
            e.MapGet("/result", Result<UserDto> () => Error.NotFound("User 7 was not found", "USER_NOT_FOUND")));

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("message").GetString().ShouldBe("User 7 was not found");
        json.GetProperty("statusCode").GetString().ShouldBe("USER_NOT_FOUND");
    }

    [Fact]
    public async Task ResultWithoutFilter_ValidationFailure_ReturnsFieldErrors()
    {
        await using var app = await StartPlainAsync(e => e.MapGet("/result", Result<UserDto> () =>
            Error.Validation(new Dictionary<string, string[]> { ["email"] = ["invalid"] })));

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("validationErrors").GetProperty("email")[0].GetString().ShouldBe("invalid");
    }

    [Fact]
    public async Task ResultWithoutFilter_NoValue_ReturnsEnvelopeWithNullData()
    {
        await using var app = await StartPlainAsync(e => e.MapGet("/result", () => Result.Success().WithMessage("Deleted")));

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Json.GetProperty("data").ValueKind.ShouldBe(JsonValueKind.Null);
        response.Json.GetProperty("message").GetString().ShouldBe("Deleted");
    }

    [Fact]
    public async Task ResultWithoutFilter_NonGenericFailure_ReturnsErrorEnvelope()
    {
        await using var app = await StartPlainAsync(e => e.MapGet("/result", Result () => Error.Conflict("Already deleted")));

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Json.GetProperty("message").GetString().ShouldBe("Already deleted");
    }

    [Fact]
    public async Task ResultWithoutFilter_ResultMessage_TakesPrecedenceOverResponseContext()
    {
        await using var app = await StartPlainAsync(e => e.MapGet("/result", (IResponseContext context) =>
        {
            context.Message = "from context";
            context.StatusCode = "CONTEXT";
            return Result<UserDto>.Success(new UserDto(1, "Ada")).WithMessage("from result");
        }));

        var response = await app.GetAsync("/result");

        response.Json.GetProperty("message").GetString().ShouldBe("from result");
        response.Json.GetProperty("statusCode").GetString().ShouldBe("CONTEXT");
    }

    [Fact]
    public async Task ResultWithoutFilter_EnvelopeValue_IsNotWrappedTwice()
    {
        await using var app = await StartPlainAsync(e => e.MapGet("/result", () =>
            Result<ApiResponse<UserDto>>.Success(new ApiResponse<UserDto> { Success = true, Message = "manual" })));

        var response = await app.GetAsync("/result");

        response.Json.GetProperty("message").GetString().ShouldBe("manual");
        response.Json.GetProperty("data").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task ResultWithoutFilter_Skipped_ReturnsRawValue()
    {
        await using var app = await StartPlainAsync(e => e.MapGet("/result", Result<UserDto> () => new UserDto(1, "Ada")).SkipResponseWrapper());

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task ResultWithoutFilter_SkippedFailure_FallsBackToProblemDetails()
    {
        await using var app = await StartPlainAsync(e => e.MapGet("/result", Result<UserDto> () => Error.NotFound("gone")).SkipResponseWrapper());

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("title").GetString().ShouldBe("gone");
        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task ResultWithoutFilter_ExcludedPath_ReturnsRawValue()
    {
        await using var app = await StartPlainAsync(
            e => e.MapGet("/raw/result", Result<UserDto> () => new UserDto(1, "Ada")),
            o => o.ExcludedPaths = ["/raw"]);

        var response = await app.GetAsync("/raw/result");

        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task ResultWithoutFilter_WrapSuccessResponsesDisabled_ReturnsRawValueWithStatus()
    {
        await using var app = await StartPlainAsync(
            e => e.MapGet("/result", () => Result<UserDto>.Success(new UserDto(9, "Grace")).WithHttpStatus(201)),
            o => o.WrapSuccessResponses = false);

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("id").GetInt32().ShouldBe(9);
    }

    [Fact]
    public async Task ResultOfEnvelopeType_NullValue_Returns204InsteadOf500()
    {
        await using var app = await StartPlainAsync(e => e.MapGet("/null-envelope", () => Result<ApiResponse<UserDto>?>.Success(null)));

        var response = await app.GetAsync("/null-envelope");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task ResultWithoutFilter_WrapSuccessResponsesDisabledAndNoValue_Returns204()
    {
        await using var app = await StartPlainAsync(
            e =>
            {
                e.MapGet("/no-value", () => Result.Success());
                e.MapGet("/null-value", () => Result<UserDto?>.Success(null));
            },
            o => o.WrapSuccessResponses = false);

        var noValue = await app.GetAsync("/no-value");
        var nullValue = await app.GetAsync("/null-value");

        noValue.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        noValue.Body.ShouldBeEmpty();
        nullValue.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        nullValue.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task ResultWithoutFilter_WrapSuccessResponsesDisabledNoValueWithHttpStatus_KeepsStatus()
    {
        await using var app = await StartPlainAsync(
            e => e.MapGet("/result", () => Result.Success().WithHttpStatus(202)),
            o => o.WrapSuccessResponses = false);

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task ResultWithoutFilter_WrapErrorResponsesDisabled_FallsBackToProblemDetails()
    {
        await using var app = await StartPlainAsync(
            e => e.MapGet("/result", Result<UserDto> () => Error.NotFound("User 7 was not found", "USER_NOT_FOUND")),
            o => o.WrapErrorResponses = false);

        var response = await app.GetAsync("/result");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("code").GetString().ShouldBe("USER_NOT_FOUND");
    }

    // ----- ProblemDetails format -----

    [Fact]
    public async Task ProblemDetailsFormat_ProblemResult_WritesRfc9457WithCode()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/problem", () => TypedResults.Problem(detail: "Order 5 is locked", statusCode: 409)),
            ProblemDetailsFormat);

        var response = await app.GetAsync($"{Api}/problem");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("title").GetString().ShouldBe("Order 5 is locked");
        response.Json.GetProperty("code").GetString().ShouldBe("CONFLICT");
        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task ProblemDetailsFormat_ValidationProblem_WritesFieldErrors()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/validation", () =>
                TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["required"] })),
            ProblemDetailsFormat);

        var response = await app.GetAsync($"{Api}/validation");

        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("errors").GetProperty("email")[0].GetString().ShouldBe("required");
        response.Json.GetProperty("code").GetString().ShouldBe("VALIDATION_ERROR");
    }

    [Fact]
    public async Task ProblemDetailsFormat_WithResponseWrapperOnGroupAndRoute_KeepsFieldErrors()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/validation-twice", () =>
                    TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["required"] }))
                .WithResponseWrapper(),
            ProblemDetailsFormat);

        var response = await app.GetAsync($"{Api}/validation-twice");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("errors").GetProperty("email")[0].GetString().ShouldBe("required");
        response.Json.GetProperty("code").GetString().ShouldBe("VALIDATION_ERROR");
    }

    [Fact]
    public async Task ProblemDetailsFormat_BadRequestWithObject_KeepsApplicationBody()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/bad", () => TypedResults.BadRequest(new { reason = "quota" })),
            ProblemDetailsFormat);

        var response = await app.GetAsync($"{Api}/bad");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("reason").GetString().ShouldBe("quota");
        response.Has("code").ShouldBeFalse();
    }

    [Fact]
    public async Task ProblemDetailsFormat_ResultFailureWithFilter_WritesProblemDetails()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/result", Result<UserDto> () => Error.NotFound("User 7 was not found", "USER_NOT_FOUND")),
            ProblemDetailsFormat);

        var response = await app.GetAsync($"{Api}/result");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("code").GetString().ShouldBe("USER_NOT_FOUND");
    }

    [Fact]
    public async Task ProblemDetailsFormat_ResultFailureWithoutFilter_WritesProblemDetails()
    {
        await using var app = await StartPlainAsync(
            e => e.MapGet("/result", Result<UserDto> () => Error.NotFound("User 7 was not found", "USER_NOT_FOUND")),
            ProblemDetailsFormat);

        var response = await app.GetAsync("/result");

        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("title").GetString().ShouldBe("User 7 was not found");
    }

    [Fact]
    public async Task ProblemDetailsFormat_Exception_WritesProblemDetails()
    {
        await using var app = await StartAsync(
            api => api.MapGet("/throw", UserDto () => throw new NotFoundException("User", 7)),
            ProblemDetailsFormat);

        var response = await app.GetAsync($"{Api}/throw");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("code").GetString().ShouldBe("NOT_FOUND");
    }

    /// <summary>A typed-looking result that opts out of wrapping through <see cref="ISpecialResult"/>.</summary>
    private sealed class SpecialJsonResult(UserDto value) : IResult, IValueHttpResult, IStatusCodeHttpResult, ISpecialResult
    {
        public object Value => value;

        public int? StatusCode => StatusCodes.Status200OK;

        public Task ExecuteAsync(HttpContext httpContext) => httpContext.Response.WriteAsJsonAsync(value);
    }

    /// <summary>An endpoint filter outside ResponseWrapper's, reporting the status and value type it receives.</summary>
    private static async ValueTask<object?> DescribeInnerResult(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var result = await next(context);
        var status = (result as IStatusCodeHttpResult)?.StatusCode;
        var valueType = (result as IValueHttpResult)?.Value?.GetType().Name ?? "-";
        context.HttpContext.Response.Headers["X-Inner-Result"] = $"{status} {valueType}";
        return result;
    }

    private static void ProblemDetailsFormat(ResponseWrapperOptions options) => options.ErrorFormat = ErrorResponseFormat.ProblemDetails;

    /// <summary>Starts a host whose <c>/minimal</c> group uses <c>.WithResponseWrapper()</c>.</summary>
    private static Task<TestApp> StartAsync(
        Action<RouteGroupBuilder> map,
        Action<ResponseWrapperOptions>? configure = null,
        Action<ErrorMessageConfiguration>? configureErrors = null) =>
        TestApp.StartAsync(configure, configureErrors, endpoints: e => map(e.MapGroup(Api).WithResponseWrapper()));

    /// <summary>Starts a host whose endpoints have no ResponseWrapper filter.</summary>
    private static Task<TestApp> StartPlainAsync(Action<IEndpointRouteBuilder> map, Action<ResponseWrapperOptions>? configure = null) =>
        TestApp.StartAsync(configure, endpoints: map);
}
