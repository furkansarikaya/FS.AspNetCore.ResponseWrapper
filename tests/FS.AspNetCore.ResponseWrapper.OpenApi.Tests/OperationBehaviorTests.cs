using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Tests;

/// <summary>How each kind of operation is documented, one rule per test, asserted on the served JSON document.</summary>
public sealed class OperationBehaviorTests
{
    [Theory]
    [InlineData("/api/users/{id}", "get", "200", "ApiResponseOfUserDto")]
    [InlineData("/api/users", "get", "200", "ApiResponseOfListOfUserDto")]
    [InlineData("/api/users", "post", "201", "ApiResponseOfUserDto")]
    [InlineData("/api/users/count", "get", "200", "ApiResponseOfInt32")]
    [InlineData("/api/users/result", "get", "200", "ApiResponseOfUserDto")]
    [InlineData("/api/users/envelope", "get", "200", "ApiResponseOfUserDto")]
    [InlineData("/minimal/wrapped/user", "get", "200", "ApiResponseOfUserDto")]
    [InlineData("/minimal/wrapped/names", "get", "200", "ApiResponseOfListOfString")]
    [InlineData("/minimal/result", "get", "200", "ApiResponseOfUserDto")]
    public async Task WrappedOperation_SuccessResponse_ReferencesEnvelopeOfData(string path, string method, string status, string envelope)
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref(path, method, status).ShouldBe(envelope);
        OpenApiDoc.PropertyNames(doc.Component(envelope)).ShouldBe(["success", "data", "message", "metadata", "statusCode"]);
        OpenApiDoc.Required(doc.Component(envelope)).ShouldBe(["success"]);
    }

    [Theory]
    [InlineData("/minimal/plain", "UserDto")]
    [InlineData("/minimal/wrapped/skipped", "UserDto")]
    [InlineData("/api/users/skipped", "UserDto")]
    [InlineData("/api/legacy/user", "UserDto")]
    [InlineData("/pages/user", "UserDto")]
    public async Task UnwrappedOperation_SuccessResponse_KeepsDataSchemaAndHasNoServerError(string path, string schema)
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref(path, "get", "200").ShouldBe(schema);
        doc.Responses(path, "get").ContainsKey("500").ShouldBeFalse();
    }

    [Fact]
    public async Task ExcludedType_SuccessResponse_StaysUnwrappedWhileErrorsAreWrapped()
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/api/users/export", "get", "200").ShouldBe("ExportFile");
        doc.Ref("/api/users/export", "get", "500").ShouldBe("ApiErrorResponse");
    }

    [Theory]
    [InlineData("/api/users/paged")]
    [InlineData("/api/users/duck")]
    [InlineData("/api/users/mapped")]
    [InlineData("/minimal/wrapped/paged")]
    public async Task PageResponse_Data_IsItemsArrayOfItemSchema(string path)
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref(path, "get", "200").ShouldBe("ApiResponseOfPageOfUserDto");
        var data = doc.Component("ApiResponseOfPageOfUserDto")["properties"]!["data"]!.AsObject();
        OpenApiDoc.PropertyNames(data).ShouldBe(["items"]);
        OpenApiDoc.Required(data).ShouldBe(["items"]);
        OpenApiDoc.RefOf(data["properties"]!["items"]!["items"]).ShouldBe("UserDto");
    }

    [Fact]
    public async Task PageResponse_PaginationMetadataDisabled_DocumentsPageTypeAsData()
    {
        await using var app = await OpenApiTestApp.StartAsync(o => o.EnablePaginationMetadata = false);

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/api/users/paged", "get", "200").ShouldBe("ApiResponseOfPagedResultOfUserDto");
        OpenApiDoc.RefOf(doc.Component("ApiResponseOfPagedResultOfUserDto")["properties"]!["data"]).ShouldBe("PagedResultOfUserDto");
    }

    [Fact]
    public async Task PageResponse_ItemTypeUsedNowhereElse_RegistersItemComponent()
    {
        await using var app = await OpenApiTestApp.StartAsync(
            o => o.MapPagination<OrderBook, OrderLine>(b => b.Lines, b => new PaginationMetadata { TotalItems = b.Lines.Count }),
            mapEndpoints: e => e.MapGet("/orders", () => new OrderBook()).WithResponseWrapper());

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/orders", "get", "200").ShouldBe("ApiResponseOfPageOfOrderLine");
        OpenApiDoc.PropertyNames(doc.Component("OrderLine")).ShouldBe(["sku", "quantity"]);
    }

    [Fact]
    public async Task ApiResponseAction_GeneratorEnvelope_IsReplacedByRuntimeShape()
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        // The generator documents ApiResponse<UserDto> from the CLR type (with errors / validationErrors); the
        // runtime omits those on success, so the envelope component must not list them.
        OpenApiDoc.PropertyNames(doc.Component("ApiResponseOfUserDto")).ShouldNotContain("errors");
        OpenApiDoc.RefOf(doc.Component("ApiResponseOfUserDto")["properties"]!["data"]).ShouldBe("UserDto");
    }

    [Fact]
    public async Task ResponseWithoutBody_Delete204_StaysWithoutContent()
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        doc.Responses("/api/users/{id}", "delete")["204"]!["content"].ShouldBeNull();
    }

    [Fact]
    public async Task DerivedEnvelopeType_SuccessResponse_IsDocumentedLikeItsData()
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/api/users/derived-envelope", "get", "200").ShouldBe("ApiResponseOfUserDto");
    }

    [Theory]
    [InlineData("/api/users/result-void")]
    [InlineData("/minimal/result-void")]
    public async Task ResultWithoutValue_SuccessResponse_IsTheEnvelopeWithNullData(string path)
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref(path, "delete", "200").ShouldBe("ApiResponseOfVoid");
        doc.Component("ApiResponseOfVoid")["properties"]!["data"]!["type"]!.GetValue<string>().ShouldBe("null");
    }

    [Theory]
    [InlineData("/api/users/{id}", "get", "404")]
    [InlineData("/api/users", "post", "400")]
    [InlineData("/minimal/wrapped/user", "get", "404")]
    [InlineData("/minimal/wrapped/validate", "post", "400")]
    [InlineData("/api/users/count", "get", "500")]
    public async Task WrappedOperation_ErrorResponse_ReferencesApiErrorResponseOnly(string path, string method, string status)
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        var content = doc.Responses(path, method)[status]!["content"]!.AsObject();
        content.Select(c => c.Key).ShouldBe(["application/json"]);
        doc.Ref(path, method, status).ShouldBe("ApiErrorResponse");
    }

    [Fact]
    public async Task EnvelopeComponents_EverythingTheAddOnWrites_IsDescribedWithTheTextsTheOtherAddOnsUse()
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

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
    public async Task ApiErrorResponse_Component_DocumentsErrorEnvelope()
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        var error = doc.Component("ApiErrorResponse");
        OpenApiDoc.PropertyNames(error).ShouldBe(["success", "data", "message", "errors", "validationErrors", "metadata", "statusCode"]);
        // Any value: null, or the body of an error result such as Conflict(body), which the runtime keeps as data.
        error["properties"]!["data"]!["type"].ShouldBeNull();
        error["properties"]!["validationErrors"]!["additionalProperties"]!["type"]!.GetValue<string>().ShouldBe("array");
    }

    [Fact]
    public async Task ResponseMetadata_Components_DocumentMetadataPaginationAndQuery()
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var doc = await app.GetDocumentNodeAsync();

        OpenApiDoc.PropertyNames(doc.Component("ResponseMetadata")).ShouldBe(
            ["requestId", "timestamp", "executionTimeMs", "version", "correlationId", "path", "method", "pagination", "query", "additional"]);
        doc.Component("ResponseMetadata")["properties"]!["timestamp"]!["format"]!.GetValue<string>().ShouldBe("date-time");
        OpenApiDoc.Required(doc.Component("PaginationMetadata")).ShouldBe(
            ["page", "pageSize", "totalPages", "totalItems", "hasNextPage", "hasPreviousPage"]);
        doc.Component("PaginationMetadata")["properties"]!["totalItems"]!["format"]!.GetValue<string>().ShouldBe("int64");
        OpenApiDoc.PropertyNames(doc.Component("QueryMetadata")).ShouldContain("executedQueries");
    }

    [Fact]
    public async Task DocumentServerError_Disabled_AddsNo500()
    {
        await using var app = await OpenApiTestApp.StartAsync(configureServices: services =>
        {
            services.AddOpenApi();
            services.AddResponseWrapperOpenApi(o => o.DocumentServerError = false);
        });

        var doc = await app.GetDocumentNodeAsync();

        doc.Responses("/api/users/{id}", "get").ContainsKey("500").ShouldBeFalse();
        doc.Ref("/api/users/{id}", "get", "404").ShouldBe("ApiErrorResponse");
    }

    [Fact]
    public async Task WrapSuccessResponsesOff_SuccessResponse_KeepsDataSchema()
    {
        await using var app = await OpenApiTestApp.StartAsync(o => o.WrapSuccessResponses = false);

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/api/users/{id}", "get", "200").ShouldBe("UserDto");
        doc.Ref("/api/users/{id}", "get", "404").ShouldBe("ApiErrorResponse");
    }

    [Fact]
    public async Task WrapErrorResponsesOff_ErrorResponse_KeepsGeneratorSchemaAndAddsNo500()
    {
        await using var app = await OpenApiTestApp.StartAsync(o => o.WrapErrorResponses = false);

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/api/users/{id}", "get", "404").ShouldBe("ProblemDetails");
        doc.Responses("/api/users/{id}", "get").ContainsKey("500").ShouldBeFalse();
        doc.Ref("/api/users/{id}", "get", "200").ShouldBe("ApiResponseOfUserDto");
    }

    [Fact]
    public async Task WrapOnlyApiControllersOff_NonApiController_IsWrapped()
    {
        await using var app = await OpenApiTestApp.StartAsync(o => o.WrapOnlyApiControllers = false);

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/pages/user", "get", "200").ShouldBe("ApiResponseOfUserDto");
    }

    [Fact]
    public async Task ProblemDetailsFormat_ErrorResponses_UseExtendedFrameworkSchemas()
    {
        await using var app = await OpenApiTestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/api/users/{id}", "get", "404", "application/problem+json").ShouldBe("ProblemDetails");
        doc.Schema("/api/users", "post", "400", "application/problem+json")!["oneOf"]!.AsArray().Select(OpenApiDoc.RefOf)
            .ShouldBe(["HttpValidationProblemDetails", "ProblemDetails"]);
        doc.Ref("/api/users/{id}", "get", "500", "application/problem+json").ShouldBe("ProblemDetails");
        OpenApiDoc.PropertyNames(doc.Component("ProblemDetails")).ShouldBe(
            ["type", "title", "status", "detail", "instance", "code", "requestId", "correlationId", "errors", "traceId"]);
        doc.Component("HttpValidationProblemDetails")["properties"]!["errors"]!["type"]!.GetValue<string>().ShouldBe("object");
        doc.Schemas.ContainsKey("ApiErrorResponse").ShouldBeFalse();
    }

    [Fact]
    public async Task ProblemDetailsFormat_NoProblemDeclared_RegistersProblemDetailsComponent()
    {
        await using var app = await OpenApiTestApp.StartAsync(
            o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails,
            mapTestEndpoints: false,
            mapEndpoints: e => e.MapGet("/only", () => Users.Ada).WithResponseWrapper());

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/only", "get", "500", "application/problem+json").ShouldBe("ProblemDetails");
        OpenApiDoc.PropertyNames(doc.Component("ProblemDetails")).ShouldContain("requestId");
    }

    [Fact]
    public async Task NamingPolicyNull_EnvelopeProperties_UseClrNames()
    {
        await using var app = await OpenApiTestApp.StartAsync(configureServices: services =>
        {
            services.Configure<HttpJsonOptions>(o => o.SerializerOptions.PropertyNamingPolicy = null);
            services.AddOpenApi();
            services.AddResponseWrapperOpenApi();
        });

        var doc = await app.GetDocumentNodeAsync();

        OpenApiDoc.PropertyNames(doc.Component("ApiResponseOfUserDto")).ShouldBe(["Success", "Data", "Message", "Metadata", "StatusCode"]);
        OpenApiDoc.Required(doc.Component("ResponseMetadata")).ShouldBe(["Timestamp", "Version", "Path", "Method"]);
        OpenApiDoc.PropertyNames(doc.Component("ApiResponseOfPageOfUserDto")["properties"]!["Data"]!.AsObject()).ShouldBe(["Items"]);
    }

    [Fact]
    public async Task CollectionAndGenericData_EnvelopeNames_SpellOutTheType()
    {
        await using var app = await OpenApiTestApp.StartAsync(mapTestEndpoints: false, mapEndpoints: e =>
        {
            var wrapped = e.MapGroup("/types").WithResponseWrapper();
            wrapped.MapGet("/dictionary", () => new Dictionary<string, int> { ["a"] = 1 });
            wrapped.MapGet("/enumerable", IEnumerable<UserDto> () => [Users.Ada]);
            wrapped.MapGet("/array", () => new[] { Users.Ada });
            wrapped.MapGet("/box", () => new Box<UserDto>(Users.Ada));
            wrapped.MapGet("/nullable", int? () => 1);
        });

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/types/dictionary", "get", "200").ShouldBe("ApiResponseOfDictionaryOfInt32");
        doc.Ref("/types/enumerable", "get", "200").ShouldBe("ApiResponseOfListOfUserDto");
        doc.Ref("/types/array", "get", "200").ShouldBe("ApiResponseOfListOfUserDto");
        doc.Ref("/types/box", "get", "200").ShouldBe("ApiResponseOfBoxOfUserDto");
        doc.Ref("/types/nullable", "get", "200").ShouldBe("ApiResponseOfInt32");
    }

    [Fact]
    public async Task InlineSchemaReferenceIds_EnvelopeNames_FallBackToClrTypes()
    {
        await using var app = await OpenApiTestApp.StartAsync(
            mapTestEndpoints: false,
            mapEndpoints: e =>
            {
                var wrapped = e.MapGroup("/inline").WithResponseWrapper();
                wrapped.MapGet("/user", () => Users.Ada);
                wrapped.MapGet("/box", () => new Box<UserDto>(Users.Ada));
                wrapped.MapGet("/paged", () => Users.Paged());
            },
            configureServices: services =>
            {
                services.AddOpenApi(o => o.CreateSchemaReferenceId = _ => null);
                services.AddResponseWrapperOpenApi();
            });

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/inline/user", "get", "200").ShouldBe("ApiResponseOfUserDto");
        doc.Ref("/inline/box", "get", "200").ShouldBe("ApiResponseOfBoxOfUserDto");
        var page = doc.Component("ApiResponseOfPageOfUserDto")["properties"]!["data"]!["properties"]!["items"]!["items"]!.AsObject();
        OpenApiDoc.PropertyNames(page).ShouldBe(["id", "name", "email"]);
        doc.Schemas.ContainsKey("UserDto").ShouldBeFalse();
    }

    [Fact]
    public async Task GetDocument_Twice_ReturnsSameDocument()
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var first = await app.GetDocumentAsync();
        var second = await app.GetDocumentAsync();

        second.ShouldBe(first);
    }
    [Fact]
    public async Task NoWrappedOperation_Document_GetsNoEnvelopeComponents()
    {
        await using var app = await OpenApiTestApp.StartAsync(
            mapEndpoints: e => e.MapGet("/plain", () => Users.Ada),
            configureServices: services =>
            {
                services.AddOpenApi("plain", o => o.ShouldInclude = d => d.RelativePath == "plain");
                services.AddResponseWrapperOpenApi();
            });

        var doc = await app.GetDocumentNodeAsync("plain");

        doc.Ref("/plain", "get", "200").ShouldBe("UserDto");
        doc.Schemas.Select(s => s.Key).ShouldBe(["UserDto"]);
    }

    [Fact]
    public async Task EarlierTransformerRemovedTheResponseSchema_Operation_IsLeftAlone()
    {
        await using var app = await OpenApiTestApp.StartAsync(
            mapTestEndpoints: false,
            mapEndpoints: e => e.MapGet("/user", () => Users.Ada).WithResponseWrapper(),
            configureServices: services =>
            {
                services.AddOpenApi(o => o.AddOperationTransformer((operation, context, _) =>
                {
                    if (context.Description.RelativePath == "user")
                    {
                        foreach (var media in operation.Responses!["200"].Content!.Values.OfType<Microsoft.OpenApi.OpenApiMediaType>())
                        {
                            media.Schema = null;
                        }
                    }

                    return Task.CompletedTask;
                }));
                services.AddResponseWrapperOpenApi();
            });

        var doc = await app.GetDocumentNodeAsync();

        doc.Schema("/user", "get", "200").ShouldBeNull();
        doc.Responses("/user", "get")["200"]!["content"]!["application/json"].ShouldNotBeNull();
    }

    [Fact]
    public async Task EarlierTransformerRemovedTheResponses_Operation_IsLeftAlone()
    {
        await using var app = await OpenApiTestApp.StartAsync(
            mapTestEndpoints: false,
            mapEndpoints: e => e.MapGet("/user", () => Users.Ada).WithResponseWrapper(),
            configureServices: services =>
            {
                services.AddOpenApi(o => o.AddOperationTransformer((operation, context, _) =>
                {
                    if (context.Description.RelativePath == "user")
                    {
                        operation.Responses = null;
                    }

                    return Task.CompletedTask;
                }));
                services.AddResponseWrapperOpenApi();
            });

        var doc = await app.GetDocumentNodeAsync();

        doc.Responses("/user", "get").ShouldBeEmpty();
    }
}
