using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests;

public sealed class OperationBehaviorTests
{
    private const string User = "/api/users/{id}";

    [Fact]
    public async Task Document_WrappedAction_SuccessIsEnvelopeOfResponseType()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema(User, "get", "200").RefId().ShouldBe("ApiResponseOfUserDto");
        doc.Schema("/api/users", "get", "200").RefId().ShouldBe("ApiResponseOfListOfUserDto");
        doc.Schema("/api/users/count", "get", "200").RefId().ShouldBe("ApiResponseOfInt32");
        doc.Schema("/api/users/map", "get", "200").RefId().ShouldBe("ApiResponseOfDictionaryOfInt32");
        doc.Schema("/api/users", "post", "201").RefId().ShouldBe("ApiResponseOfUserDto");
    }

    [Fact]
    public async Task Document_SuccessEnvelope_HasDocumentedShape()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var envelope = (await app.GetDocumentAsync()).Component("ApiResponseOfUserDto");

        envelope["required"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(["success"]);
        envelope["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["success", "data", "message", "metadata", "statusCode"]);
        envelope["properties"]!["data"]!["$ref"]!.GetValue<string>().ShouldBe("#/components/schemas/UserDto");
        envelope["properties"]!["metadata"]!["$ref"]!.GetValue<string>().ShouldBe("#/components/schemas/ResponseMetadata");
    }

    [Fact]
    public async Task Document_EnvelopeComponents_EverythingTheAddOnWrites_IsDescribedWithTheTextsTheOtherAddOnsUse()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Component("ApiResponseOfUserDto")["description"]!.GetValue<string>()
            .ShouldBe("Envelope of a successful response: success is true and data holds the payload.");
        doc.Component("ApiErrorResponse")["description"]!.GetValue<string>()
            .ShouldBe("Envelope of a failed response: success is false and errors describe what went wrong.");
        doc.Component("ResponseMetadata")["description"]!.GetValue<string>().ShouldBe("Details about the request that produced the response.");
        doc.Component("ApiResponseOfUserDto")["properties"]!["statusCode"]!["description"]!.GetValue<string>().ShouldBe(
            "Application-specific status code, for example an error code or a workflow state. Not the HTTP status. Omitted when none applies.");
        foreach (var id in new[] { "ApiResponseOfUserDto", "ApiErrorResponse", "ResponseMetadata", "PaginationMetadata", "QueryMetadata" })
        {
            doc.Component(id)["description"].ShouldNotBeNull(id);
            foreach (var (name, property) in doc.Component(id)["properties"]!.AsObject().Where(p => p.Value!["$ref"] is null))
            {
                property!["description"].ShouldNotBeNull($"{id}.{name}");
            }
        }
    }

    [Fact]
    public async Task Document_Metadata_DocumentsEveryRuntimeField()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Component("ResponseMetadata")["properties"]!.AsObject().Select(p => p.Key).ShouldBe(
            ["requestId", "timestamp", "executionTimeMs", "version", "correlationId", "path", "method", "pagination", "query", "additional"]);
        doc.Component("ResponseMetadata")["properties"]!["timestamp"]!["format"]!.GetValue<string>().ShouldBe("date-time");
        doc.Component("PaginationMetadata")["properties"]!["totalItems"]!["format"]!.GetValue<string>().ShouldBe("int64");
    }

    [Fact]
    public async Task Document_DeclaredErrors_AreTheSharedErrorEnvelope()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema(User, "get", "404").RefId().ShouldBe("ApiErrorResponse");
        doc.Schema("/api/users", "post", "400").RefId().ShouldBe("ApiErrorResponse");
        doc.Schema("/min/validated", "post", "400").RefId().ShouldBe("ApiErrorResponse");
        doc.Schema("/min/validated", "post", "409").RefId().ShouldBe("ApiErrorResponse");
        doc.Component("ApiErrorResponse")["properties"]!.AsObject().Select(p => p.Key).ShouldBe(
            ["success", "data", "message", "errors", "validationErrors", "metadata", "statusCode"]);
    }

    [Fact]
    public async Task Document_SameResponseType_SharesOneEnvelopeComponent()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc["components"]!["schemas"]!.AsObject().Count(s => s.Key == "ApiResponseOfUserDto").ShouldBe(1);
        doc.Schema("/min/wrapped", "get", "200").RefId().ShouldBe("ApiResponseOfUserDto");
        doc.Schema("/min/result/{id}", "get", "200").RefId().ShouldBe("ApiResponseOfUserDto");
        doc.Schema("/api/users/result/{id}", "get", "200").RefId().ShouldBe("ApiResponseOfUserDto");
    }

    [Theory]
    [InlineData("/api/users/result-void")]
    [InlineData("/min/result-void")]
    public async Task Document_ResultWithoutValue_SuccessIsTheEnvelopeWithNullData(string path)
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema(path, "get", "200").RefId().ShouldBe("ApiResponseOfVoid");
        var data = doc.Component("ApiResponseOfVoid")["properties"]!["data"]!;
        data["enum"]!.AsArray().Count.ShouldBe(1);
        data["enum"]![0].ShouldBeNull();
        data["nullable"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task Document_ServerErrorNotDeclared_IsAdded()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema(User, "get", "500").RefId().ShouldBe("ApiErrorResponse");
        doc.Schema("/min/plain", "get", "500").ShouldBeNull();
    }

    [Fact]
    public async Task Document_ServerErrorDisabled_IsNotAddedButDeclaredOnesStayWrapped()
    {
        await using var app = await SwaggerTestApp.StartAsync(configureOpenApi: o => o.DocumentServerError = false);

        var doc = await app.GetDocumentAsync();

        doc.Schema(User, "get", "500").ShouldBeNull();
        doc.Schema("/api/users/fail", "get", "500").RefId().ShouldBe("ApiErrorResponse");
    }

    [Fact]
    public async Task Document_SkippedAndUnwrappedOperations_KeepTheirSchema()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema("/api/users/skipped", "get", "200").RefId().ShouldBe("UserDto");
        doc.Schema("/min/skipped", "get", "200").RefId().ShouldBe("UserDto");
        doc.Schema("/min/plain", "get", "200").RefId().ShouldBe("UserDto");
        doc.Schema("/web/plain", "get", "200").RefId().ShouldBe("UserDto");
    }

    [Fact]
    public async Task Document_NonApiControllerWithAllControllersWrapped_IsWrapped()
    {
        await using var app = await SwaggerTestApp.StartAsync(o => o.WrapOnlyApiControllers = false);

        var doc = await app.GetDocumentAsync();

        doc.Schema("/web/plain", "get", "200").RefId().ShouldBe("ApiResponseOfUserDto");
    }

    [Fact]
    public async Task Document_ExcludedPath_IsNotTouched()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema("/api/legacy/ping", "get", "200").RefId().ShouldBe("UserDto");
        doc.Schema("/api/legacy/ping", "get", "500").ShouldBeNull();
    }

    [Fact]
    public async Task Document_ExcludedType_IsDocumentedUnwrappedWhileErrorsStayWrapped()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema("/api/users/internal", "get", "200").RefId().ShouldBe("InternalDto");
        doc.Schema("/api/users/internal", "get", "500").RefId().ShouldBe("ApiErrorResponse");
    }

    [Fact]
    public async Task Document_ResponseAlreadyAnEnvelope_IsDocumentedLikeItsData()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema("/api/users/envelope", "get", "200").RefId().ShouldBe("ApiResponseOfUserDto");
    }

    [Fact]
    public async Task Document_DerivedEnvelopeType_IsDocumentedLikeItsData()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema("/api/users/derived-envelope", "get", "200").RefId().ShouldBe("ApiResponseOfUserDto");
    }

    [Fact]
    public async Task Document_NoBodyResponse_StaysWithoutContent()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc["paths"]![$"/api/users/{{id}}"]!["delete"]!["responses"]!["200"]!["content"].ShouldBeNull();
    }

    [Fact]
    public async Task Document_SuccessWrappingOff_OnlyErrorsAreWrapped()
    {
        await using var app = await SwaggerTestApp.StartAsync(o => o.WrapSuccessResponses = false);

        var doc = await app.GetDocumentAsync();

        doc.Schema(User, "get", "200").RefId().ShouldBe("UserDto");
        doc.Schema(User, "get", "404").RefId().ShouldBe("ApiErrorResponse");
    }

    [Fact]
    public async Task Document_ErrorWrappingOff_OnlySuccessIsWrappedAndNoServerErrorIsAdded()
    {
        await using var app = await SwaggerTestApp.StartAsync(o => o.WrapErrorResponses = false);

        var doc = await app.GetDocumentAsync();

        doc.Schema(User, "get", "200").RefId().ShouldBe("ApiResponseOfUserDto");
        doc.Schema(User, "get", "404").RefId().ShouldNotBe("ApiErrorResponse");
        doc.Schema(User, "get", "500").ShouldBeNull();
        doc["components"]!["schemas"]!["ApiErrorResponse"].ShouldBeNull();
    }

    [Theory]
    [InlineData("/api/users/page")]
    [InlineData("/api/users/duck")]
    [InlineData("/api/users/custom")]
    public async Task Document_PageTypes_AreItemsOnlyData(string path)
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema(path, "get", "200").RefId().ShouldBe("ApiResponseOfPageOfUserDto");
        var data = doc.Component("ApiResponseOfPageOfUserDto")["properties"]!["data"]!;
        data["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["items"]);
        data["properties"]!["items"]!["items"]!["$ref"]!.GetValue<string>().ShouldBe("#/components/schemas/UserDto");
    }

    [Fact]
    public async Task Document_DuckShapeWithExtraProperty_IsNotAPage()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var doc = await app.GetDocumentAsync();

        doc.Schema("/api/users/almost", "get", "200").RefId().ShouldBe("ApiResponseOfAlmostPage");
    }

    [Fact]
    public async Task Document_DuckTypingOff_DuckPageIsAnObject()
    {
        await using var app = await SwaggerTestApp.StartAsync(o => o.EnableDuckTypedPagination = false);

        var doc = await app.GetDocumentAsync();

        doc.Schema("/api/users/duck", "get", "200").RefId().ShouldBe("ApiResponseOfUserDtoDuckPage");
        doc.Schema("/api/users/page", "get", "200").RefId().ShouldBe("ApiResponseOfPageOfUserDto");
    }

    [Fact]
    public async Task Document_PaginationOff_PagedResultIsAnObject()
    {
        await using var app = await SwaggerTestApp.StartAsync(o => o.EnablePaginationMetadata = false);

        var doc = await app.GetDocumentAsync();

        doc.Schema("/api/users/page", "get", "200").RefId().ShouldBe("ApiResponseOfUserDtoPagedResult");
    }

    [Fact]
    public async Task Document_ProblemDetailsFormat_ErrorsAreProblemJson()
    {
        await using var app = await SwaggerTestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        var doc = await app.GetDocumentAsync();

        const string problem = "application/problem+json";
        doc.Schema(User, "get", "404", problem).RefId().ShouldBe("ProblemDetails");
        doc.Schema(User, "get", "500", problem).RefId().ShouldBe("ProblemDetails");
        doc.Schema("/api/users", "post", "400", problem)!["oneOf"]!.AsArray().Select(s => s.RefId())
            .ShouldBe(["HttpValidationProblemDetails", "ProblemDetails"]);
        doc.Schema(User, "get", "404").ShouldBeNull();
        foreach (var id in new[] { "ProblemDetails", "HttpValidationProblemDetails" })
        {
            var properties = doc.Component(id)["properties"]!.AsObject().Select(p => p.Key).ToArray();
            properties.ShouldContain("code");
            properties.ShouldContain("requestId");
            properties.ShouldContain("correlationId");
            properties.ShouldContain("errors");
            properties.ShouldContain("traceId");
        }
    }

    [Fact]
    public async Task Document_ProblemDetailsFormatWithNamingPolicy_DocumentsExtensionsVerbatim()
    {
        await using var app = await SwaggerTestApp.StartAsync(
            o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails,
            configureServices: services =>
                services.Configure<MvcJsonOptions>(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower));

        var doc = await app.GetDocumentAsync();

        var properties = doc.Component("ProblemDetails")["properties"]!.AsObject().Select(p => p.Key).ToArray();
        properties.ShouldContain("requestId");
        properties.ShouldContain("correlationId");
        properties.ShouldContain("traceId");
    }

    [Fact]
    public async Task Document_ProblemDetailsFormat_SuccessIsStillTheEnvelope()
    {
        await using var app = await SwaggerTestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        var doc = await app.GetDocumentAsync();

        doc.Schema(User, "get", "200").RefId().ShouldBe("ApiResponseOfUserDto");
    }

    [Fact]
    public async Task Document_CustomNamingPolicy_AppliesToEnvelopeAndMetadata()
    {
        await using var app = await SwaggerTestApp.StartAsync(configureServices: services =>
        {
            services.Configure<MvcJsonOptions>(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
        });

        var doc = await app.GetDocumentAsync();

        doc.Component("ApiResponseOfUserDto")["properties"]!.AsObject().Select(p => p.Key).ShouldContain("status_code");
        doc.Component("ResponseMetadata")["properties"]!.AsObject().Select(p => p.Key).ShouldContain("execution_time_ms");
    }

    [Fact]
    public async Task Document_NamingPolicyNull_KeepsPascalCase()
    {
        await using var app = await SwaggerTestApp.StartAsync(configureServices: services =>
        {
            services.Configure<MvcJsonOptions>(o => o.JsonSerializerOptions.PropertyNamingPolicy = null);
        });

        var doc = await app.GetDocumentAsync();

        doc.Component("ApiResponseOfUserDto")["properties"]!.AsObject().Select(p => p.Key).ShouldContain("StatusCode");
    }

    [Fact]
    public async Task Document_MinimalApiOnlyApp_UsesHttpJsonOptionsNamingLikeSwashbuckle()
    {
        // Without MVC, Swashbuckle (and the runtime) use the Minimal API JsonOptions, not MVC's.
        await using var app = await SwaggerTestApp.StartAsync(
            addControllers: false,
            configureServices: services => services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = null));

        var doc = await app.GetDocumentAsync();

        doc.Component("ApiResponseOfUserDto")["properties"]!.AsObject().Select(p => p.Key).ShouldBe(
            ["Success", "Data", "Message", "Metadata", "StatusCode"], ignoreOrder: true);
        doc.Component("ResponseMetadata")["properties"]!.AsObject().Select(p => p.Key).ShouldContain("RequestId");
    }

    [Fact]
    public async Task Document_AddOnNotRegistered_LeavesResponsesUntouched()
    {
        await using var app = await SwaggerTestApp.StartAsync(addAddOn: false);

        var doc = await app.GetDocumentAsync();

        doc.Schema(User, "get", "200").RefId().ShouldBe("UserDto");
    }
}
