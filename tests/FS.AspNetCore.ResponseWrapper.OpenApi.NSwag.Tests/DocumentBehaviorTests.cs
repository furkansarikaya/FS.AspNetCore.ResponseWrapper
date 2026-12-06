using System.Text.Json;
using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;
using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NJsonSchema.Generation;
using NSwag.Generation.AspNetCore;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests;

public sealed class DocumentBehaviorTests
{
    private const string EnvelopeUser = "#/components/schemas/ApiResponseOfUserDto";
    private const string ErrorRef = "#/components/schemas/ApiErrorResponse";
    private const string UserRef = "#/components/schemas/UserDto";

    [Theory]
    [InlineData("/legacy")]
    [InlineData("/min/plain")]
    [InlineData("/min/skipped")]
    [InlineData("/api/internal/ping")]
    [InlineData("/api/users/skipped")]
    public async Task Document_OperationNotWrapped_KeepsOriginalResponse(string path)
    {
        await using var app = await NSwagTestApp.StartAsync(NSwagTestApp.ConfigureSnapshotOptions);

        var document = await app.GetDocumentAsync();

        var responses = Responses(document, path);
        SchemaRef(responses["200"]).ShouldBe(UserRef);
        responses.ContainsKey("500").ShouldBeFalse();
    }

    [Theory]
    [InlineData("/api/users/{id}")]
    [InlineData("/min/wrapped")]
    [InlineData("/min/group")]
    [InlineData("/min/result")]
    [InlineData("/api/users/result")]
    public async Task Document_WrappedOperation_DocumentsEnvelope(string path)
    {
        await using var app = await NSwagTestApp.StartAsync();

        var document = await app.GetDocumentAsync();

        SchemaRef(Responses(document, path)["200"]).ShouldBe(EnvelopeUser);
    }

    [Fact]
    public async Task Document_EnvelopeComponents_EverythingTheAddOnWrites_IsDescribedWithTheTextsTheOtherAddOnsUse()
    {
        await using var app = await NSwagTestApp.StartAsync(NSwagTestApp.ConfigureSnapshotOptions);

        var document = await app.GetDocumentAsync();

        var schemas = document["components"]!["schemas"]!.AsObject();
        schemas["ApiResponseOfUserDto"]!["description"]!.GetValue<string>()
            .ShouldBe("Envelope of a successful response: success is true and data holds the payload.");
        schemas["ApiErrorResponse"]!["description"]!.GetValue<string>()
            .ShouldBe("Envelope of a failed response: success is false and errors describe what went wrong.");
        schemas["ResponseMetadata"]!["description"]!.GetValue<string>().ShouldBe("Details about the request that produced the response.");
        schemas["ApiResponseOfUserDto"]!["properties"]!["statusCode"]!["description"]!.GetValue<string>().ShouldBe(
            "Application-specific status code, for example an error code or a workflow state. Not the HTTP status. Omitted when none applies.");
        foreach (var id in new[] { "ApiResponseOfUserDto", "ApiErrorResponse", "ResponseMetadata", "PaginationMetadata", "QueryMetadata" })
        {
            schemas[id]!["description"].ShouldNotBeNull(id);
            foreach (var (name, property) in schemas[id]!["properties"]!.AsObject().Where(p => p.Value!["$ref"] is null))
            {
                property!["description"].ShouldNotBeNull($"{id}.{name}");
            }
        }
    }

    [Fact]
    public async Task Document_ActionReturningTheEnvelopeFirstUsedType_EnvelopeComponentKeepsItsName()
    {
        await using var app = await NSwagTestApp.StartAsync(NSwagTestApp.ConfigureSnapshotOptions);

        var document = await app.GetDocumentAsync();

        // NSwag describes ApiResponse<PagedResult<UserDto>> itself, as ApiResponseOfPagedResultOfUserDto, before the processor
        // runs; the add-on's envelope must take that name (not "...2") and the generator's CLR copy must be gone.
        SchemaRef(Responses(document, "/api/users/envelope-page")["200"]).ShouldBe("#/components/schemas/ApiResponseOfPagedResultOfUserDto");
        var names = document["components"]!["schemas"]!.AsObject().Select(p => p.Key).ToList();
        names.ShouldNotContain("ApiResponseOfPagedResultOfUserDto2");
        names.Where(n => n.StartsWith("ApiResponseOfPagedResultOfUserDto", StringComparison.Ordinal)).ShouldBe(["ApiResponseOfPagedResultOfUserDto"]);
        document["components"]!["schemas"]!["ApiResponseOfPagedResultOfUserDto"]!["description"]!.GetValue<string>()
            .ShouldStartWith("Envelope of a successful response");
    }

    [Fact]
    public async Task Document_DerivedEnvelopeType_IsDocumentedLikeItsData()
    {
        await using var app = await NSwagTestApp.StartAsync(NSwagTestApp.ConfigureSnapshotOptions);

        var document = await app.GetDocumentAsync();

        SchemaRef(Responses(document, "/api/users/derived-envelope")["200"]).ShouldBe(EnvelopeUser);
    }

    [Fact]
    public async Task Document_WrapOnlyApiControllersOff_NonApiControllerIsWrapped()
    {
        await using var app = await NSwagTestApp.StartAsync(o => o.WrapOnlyApiControllers = false);

        var document = await app.GetDocumentAsync();

        SchemaRef(Responses(document, "/legacy")["200"]).ShouldBe(EnvelopeUser);
    }

    [Fact]
    public async Task Document_ExcludedTypeSubclass_KeepsOriginalResponse()
    {
        await using var app = await NSwagTestApp.StartAsync(NSwagTestApp.ConfigureSnapshotOptions);

        var document = await app.GetDocumentAsync();

        SchemaRef(Responses(document, "/api/users/derived-excluded-type")["200"])
            .ShouldBe("#/components/schemas/DerivedExcludedPayload");
    }

    [Fact]
    public async Task Document_ExplicitEnvelopeReturn_IsDocumentedLikeItsData()
    {
        await using var app = await NSwagTestApp.StartAsync();

        var document = await app.GetDocumentAsync();

        SchemaRef(Responses(document, "/api/users/envelope")["200"]).ShouldBe(EnvelopeUser);
    }

    [Theory]
    [InlineData("/min/result-void")]
    [InlineData("/api/users/result-void")]
    public async Task Document_ResultWithoutValue_SuccessIsTheEnvelopeWithNullData(string path)
    {
        await using var app = await NSwagTestApp.StartAsync(NSwagTestApp.ConfigureSnapshotOptions);

        var document = await app.GetDocumentAsync();

        document["paths"]![path]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]!
            .GetValue<string>().ShouldBe("#/components/schemas/ApiResponseOfVoid");
        var data = document["components"]!["schemas"]!["ApiResponseOfVoid"]!["properties"]!["data"]!;
        data["enum"]!.AsArray().Count.ShouldBe(1);
        data["enum"]![0].ShouldBeNull();
        data["nullable"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task Document_ResponseWithoutDeclaredType_KeepsNSwagDefault()
    {
        await using var app = await NSwagTestApp.StartAsync();

        var document = await app.GetDocumentAsync();

        Responses(document, "/api/users/{id}", "delete")["200"]!["content"]!.AsObject().ContainsKey("application/json").ShouldBeFalse();
    }

    [Fact]
    public async Task Document_WrapSuccessResponsesOff_KeepsSuccessSchemaButDocumentsErrors()
    {
        await using var app = await NSwagTestApp.StartAsync(o => o.WrapSuccessResponses = false);

        var document = await app.GetDocumentAsync();

        var responses = Responses(document, "/api/users/{id}");
        SchemaRef(responses["200"]).ShouldBe(UserRef);
        SchemaRef(responses["404"]).ShouldBe(ErrorRef);
    }

    [Fact]
    public async Task Document_WrapErrorResponsesOff_KeepsErrorsAndAddsNoServerError()
    {
        await using var app = await NSwagTestApp.StartAsync(o => o.WrapErrorResponses = false);

        var document = await app.GetDocumentAsync();

        var responses = Responses(document, "/api/users/{id}");
        SchemaRef(responses["200"]).ShouldBe(EnvelopeUser);
        responses.ContainsKey("500").ShouldBeFalse();
        responses["404"]!.ToJsonString().ShouldNotContain("ApiErrorResponse");
    }

    [Fact]
    public async Task Document_DocumentServerErrorOff_AddsNoServerError()
    {
        await using var app = await NSwagTestApp.StartAsync(configureOpenApi: o => o.DocumentServerError = false);

        var document = await app.GetDocumentAsync();

        Responses(document, "/api/users/{id}").ContainsKey("500").ShouldBeFalse();
    }

    [Fact]
    public async Task Document_DeclaredServerError_UsesErrorSchemaWithoutDuplicate()
    {
        await using var app = await NSwagTestApp.StartAsync();

        var document = await app.GetDocumentAsync();

        SchemaRef(Responses(document, "/api/users/declared-server-error")["500"]).ShouldBe(ErrorRef);
    }

    [Theory]
    [InlineData("/api/users/{id}", "get", "404", "ProblemDetails")]
    [InlineData("/api/users/boom", "get", "500", "ProblemDetails")]
    [InlineData("/api/users", "post", "400", "HttpValidationProblemDetails|ProblemDetails")]
    public async Task Document_ProblemDetailsMode_DocumentsFrameworkProblemJsonForEveryError(string path, string method, string status, string components)
    {
        await using var app = await NSwagTestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        var document = await app.GetDocumentAsync();

        var content = document["paths"]![path]![method]!["responses"]![status]!["content"]!.AsObject();
        content.Select(c => c.Key).ShouldBe(["application/problem+json"]);
        var schema = content["application/problem+json"]!["schema"]!;
        var references = schema["oneOf"] is JsonArray alternatives ? alternatives.Select(a => a!["$ref"]!.GetValue<string>()) : [schema["$ref"]!.GetValue<string>()];
        references.ShouldBe(components.Split('|').Select(c => $"#/components/schemas/{c}"));
        document["components"]!["schemas"]!.AsObject().ContainsKey("ApiProblemDetails").ShouldBeFalse();
    }

    [Theory]
    [InlineData("ProblemDetails")]
    [InlineData("HttpValidationProblemDetails")]
    public async Task Document_ProblemDetailsMode_ExtendsTheFrameworkComponentVerbatim(string component)
    {
        await using var app = await NSwagTestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        var document = await app.GetDocumentAsync();

        var schema = document["components"]!["schemas"]![component]!.AsObject();
        schema["allOf"].ShouldBeNull("the component is flattened so errors has a single definition");
        string[] expected = ["type", "title", "status", "detail", "instance", "code", "requestId", "correlationId", "errors", "traceId"];
        expected.ShouldBeSubsetOf(schema["properties"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public async Task Document_ProblemDetailsModeWithNamingPolicy_DocumentsExtensionsVerbatim()
    {
        await using var app = await NSwagTestApp.StartAsync(
            o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails,
            configureServices: services =>
                services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower));

        var document = await app.GetDocumentAsync();

        string[] expected = ["requestId", "correlationId", "traceId"];
        expected.ShouldBeSubsetOf(document["components"]!["schemas"]!["ProblemDetails"]!["properties"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public async Task Document_DuckTypingOff_DuckPageIsAnOrdinaryObject()
    {
        await using var app = await NSwagTestApp.StartAsync(o => o.EnableDuckTypedPagination = false);

        var document = await app.GetDocumentAsync();

        SchemaRef(Responses(document, "/api/users/duck")["200"]).ShouldBe("#/components/schemas/ApiResponseOfDuckPage");
    }

    [Fact]
    public async Task Document_PaginationMetadataOff_PagedResultIsAnOrdinaryObject()
    {
        await using var app = await NSwagTestApp.StartAsync(o => o.EnablePaginationMetadata = false);

        var document = await app.GetDocumentAsync();

        SchemaRef(Responses(document, "/api/users/paged")["200"]).ShouldBe("#/components/schemas/ApiResponseOfPagedResultOfUserDto");
    }

    [Theory]
    [InlineData("/api/users/paged")]
    [InlineData("/api/users/duck")]
    [InlineData("/api/users/custom")]
    [InlineData("/min/paged")]
    public async Task Document_PageTypes_ShareOnePageEnvelopeWithItemsOnlyData(string path)
    {
        await using var app = await NSwagTestApp.StartAsync(NSwagTestApp.ConfigureSnapshotOptions);

        var document = await app.GetDocumentAsync();

        SchemaRef(Responses(document, path)["200"]).ShouldBe("#/components/schemas/ApiResponseOfPageOfUserDto");
        var data = document["components"]!["schemas"]!["ApiResponseOfPageOfUserDto"]!["properties"]!["data"]!;
        data["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["items"]);
        data["nullable"].ShouldBeNull();
    }

    [Fact]
    public async Task Document_PascalCaseNaming_FollowsHostPolicy()
    {
        await using var app = await NSwagTestApp.StartAsync(configureServices: services =>
        {
            services.Configure<JsonOptions>(o => o.JsonSerializerOptions.PropertyNamingPolicy = null);
            services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o => o.SerializerOptions.PropertyNamingPolicy = null);
        });

        var document = await app.GetDocumentAsync();

        var envelope = document["components"]!["schemas"]!["ApiResponseOfUserDto"]!["properties"]!.AsObject();
        envelope.Select(p => p.Key).ShouldBe(["Success", "Data", "Message", "Metadata", "StatusCode"]);
    }

    [Fact]
    public async Task Document_MinimalEndpointNaming_FollowsHttpJsonOptions()
    {
        await using var app = await NSwagTestApp.StartAsync(configureServices: services =>
            services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(
                o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower));

        var document = await app.GetDocumentAsync();

        // Components are shared per document: the first operation that needs one decides the naming (minimal endpoints
        // are listed first here).
        document["components"]!["schemas"]!["ApiResponseOfListOfUserDto"]!["properties"]!.AsObject()
            .ContainsKey("status_code").ShouldBeTrue();
    }

    [Fact]
    public async Task Document_SharedComponents_AreDeclaredOnce()
    {
        await using var app = await NSwagTestApp.StartAsync();

        var document = await app.GetDocumentAsync();

        var names = document["components"]!["schemas"]!.AsObject().Select(s => s.Key).ToList();
        names.Count(n => n == "ApiErrorResponse").ShouldBe(1);
        names.Count(n => n == "ApiResponseOfUserDto").ShouldBe(1);
        names.Count(n => n == "ApiResponseOfListOfUserDto").ShouldBe(1);
    }

    [Fact]
    public async Task Document_WithoutProcessorInSettings_LeavesDocumentUntouched()
    {
        await using var app = await NSwagTestApp.StartAsync(addWrapperToDocument: false);

        var document = await app.GetDocumentAsync();

        SchemaRef(Responses(document, "/api/users/{id}")["200"]).ShouldBe(UserRef);
    }

    [Fact]
    public async Task Document_ResponseWrapperNotRegistered_ThrowsClearError()
    {
        await using var app = await NSwagTestApp.StartAsync(registerResponseWrapper: false);

        var failure = await Should.ThrowAsync<InvalidOperationException>(app.GetDocumentAsync());

        failure.Message.ShouldContain("AddResponseWrapper");
    }

    [Fact]
    public void AddResponseWrapper_CalledTwiceOnSettings_AddsOneProcessor()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var settings = new AspNetCoreOpenApiDocumentGeneratorSettings();

        settings.AddResponseWrapper(services).AddResponseWrapper(services);

        settings.OperationProcessors.OfType<ResponseWrapperOperationProcessor>().Count().ShouldBe(1);
    }

    [Fact]
    public void AddResponseWrapperNSwag_CalledTwice_AppliesBothConfigurations()
    {
        var services = new ServiceCollection();

        services.AddResponseWrapperNSwag().AddResponseWrapperNSwag(o => o.DocumentServerError = false);

        var options = services.BuildServiceProvider().GetRequiredService<IOptions<ResponseWrapperOpenApiOptions>>().Value;
        options.DocumentServerError.ShouldBeFalse();
    }

    // 10.x shipped two AddResponseWrapper overloads whose optional parameters made a bare call ambiguous (CS0121).
    // This test compiles only while each call form below resolves to exactly one overload.
    [Fact]
    public void AddResponseWrapper_OverloadsAreUnambiguous_CompileTimeRegression()
    {
        var services = new ServiceCollection();
        var settings = new AspNetCoreOpenApiDocumentGeneratorSettings();

        services.AddResponseWrapper();
        services.AddResponseWrapper(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);
        services.AddResponseWrapperNSwag();
        services.AddResponseWrapperNSwag(o => o.DocumentServerError = true);
        settings.AddResponseWrapper(services.BuildServiceProvider());

        settings.OperationProcessors.OfType<ResponseWrapperOperationProcessor>().ShouldHaveSingleItem();
    }

    [Fact]
    public void AddResponseWrapper_NullArguments_Throw()
    {
        var provider = new ServiceCollection().BuildServiceProvider();

        Should.Throw<ArgumentNullException>(() => ((IServiceCollection)null!).AddResponseWrapperNSwag());
        Should.Throw<ArgumentNullException>(() => ((AspNetCoreOpenApiDocumentGeneratorSettings)null!).AddResponseWrapper(provider));
        Should.Throw<ArgumentNullException>(() => new AspNetCoreOpenApiDocumentGeneratorSettings().AddResponseWrapper(null!));
    }

    // Bug: with nullable responses NSwag wraps each response schema in oneOf; the pruner did not see through the wrapper,
    // kept the generator's CLR envelope and removed the metadata components it still referenced, so ToJson threw and the
    // document endpoint answered 500.
    [Fact]
    public async Task Document_NullableResponseSchemas_PrunesWithoutDanglingReferences()
    {
        await using var app = await NSwagTestApp.StartAsync(
            NSwagTestApp.ConfigureSnapshotOptions,
            configureDocument: settings => settings.DefaultResponseReferenceTypeNullHandling = ReferenceTypeNullHandling.Null);

        var document = await app.GetDocumentAsync();

        var schemas = document["components"]!["schemas"]!.AsObject();
        foreach (var reference in References(document))
        {
            schemas.ContainsKey(reference).ShouldBeTrue(reference);
        }

        SchemaRef(Responses(document, "/api/users/{id}")["200"]).ShouldBe(EnvelopeUser);
        schemas["ApiResponseOfUserDto"]!["properties"]!["data"]!["$ref"]!.GetValue<string>().ShouldBe(UserRef);
        schemas.ContainsKey("ApiResponseOfUserDto2").ShouldBeFalse();
        schemas.ContainsKey("ResponseMetadata2").ShouldBeFalse();
    }

    [Fact]
    public async Task Document_NothingWrapped_KeepsTheGeneratorsComponents()
    {
        await using var app = await NSwagTestApp.StartAsync(o =>
        {
            o.WrapSuccessResponses = false;
            o.WrapErrorResponses = false;
        });

        var document = await app.GetDocumentAsync();

        var schemas = document["components"]!["schemas"]!.AsObject();
        schemas.ContainsKey("UserDto").ShouldBeTrue();
        schemas.ContainsKey("PagedResultOfUserDto").ShouldBeTrue();
        schemas.ContainsKey("ApiErrorResponse").ShouldBeFalse();
        SchemaRef(Responses(document, "/api/users/{id}")["200"]).ShouldBe(UserRef);
    }

    [Fact]
    public async Task Document_OnlyUnwrappedOperations_KeepsTheGeneratorsDocument()
    {
        await using var app = await NSwagTestApp.StartAsync(configureDocument: settings =>
            settings.OperationProcessors.Insert(0, new global::NSwag.Generation.Processors.OperationProcessor(
                context => context.OperationDescription.Path == "/legacy")));

        var document = await app.GetDocumentAsync();

        document["paths"]!.AsObject().Select(p => p.Key).ShouldBe(["/legacy"]);
        SchemaRef(Responses(document, "/legacy")["200"]).ShouldBe(UserRef);
        document["components"]!["schemas"]!.AsObject().Select(s => s.Key).ShouldBe(["UserDto"]);
    }

    [Fact]
    public async Task Document_Swagger2_DocumentsEnvelopeWithoutPruning()
    {
        await using var app = await NSwagTestApp.StartAsync(configureServices: services =>
            services.AddSwaggerDocument((settings, provider) =>
            {
                settings.DocumentName = "v2";
                settings.SchemaSettings.UseXmlDocumentation = false;
                settings.AddResponseWrapper(provider);
            }));

        var document = JsonNode.Parse(await app.Client.GetStringAsync("/swagger/v2/swagger.json"))!.AsObject();

        document["swagger"]!.GetValue<string>().ShouldBe("2.0");
        document["paths"]!["/api/users/{id}"]!["get"]!["responses"]!["200"]!["schema"]!["$ref"]!.GetValue<string>()
            .ShouldBe("#/definitions/ApiResponseOfUserDto");
        document["definitions"]!["ApiErrorResponse"].ShouldNotBeNull();
    }

    private static IEnumerable<string> References(JsonNode? node) => node switch
    {
        JsonObject obj => obj.SelectMany(p => p.Key == "$ref" && p.Value is JsonValue value
            ? [value.GetValue<string>()["#/components/schemas/".Length..]]
            : References(p.Value)),
        JsonArray array => array.SelectMany(References),
        _ => [],
    };

    private static JsonObject Responses(JsonObject document, string path, string method = "get") =>
        document["paths"]![path]![method]!["responses"]!.AsObject();

    private static string SchemaRef(JsonNode? response) =>
        response!["content"]!.AsObject().First().Value!["schema"]!["$ref"]!.GetValue<string>();
}
