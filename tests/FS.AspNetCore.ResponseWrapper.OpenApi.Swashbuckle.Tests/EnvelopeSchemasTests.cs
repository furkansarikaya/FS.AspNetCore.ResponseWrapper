using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;
using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests.Fixtures;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests;

public sealed class EnvelopeSchemasTests
{
    [Theory]
    [InlineData(typeof(string), null)]
    [InlineData(typeof(int), null)]
    [InlineData(typeof(UserDto[]), typeof(UserDto))]
    [InlineData(typeof(IEnumerable<UserDto>), typeof(UserDto))]
    [InlineData(typeof(HashSet<int>), typeof(int))]
    public void EnumerableItemType_Type_ReturnsElementType(Type type, Type? expected)
    {
        ResponseWrapperOperationFilter.EnumerableItemType(type).ShouldBe(expected);
    }

    [Fact]
    public void AddProblemExtensions_NotAReference_DoesNothing()
    {
        var repository = new SchemaRepository();
        var schemas = new EnvelopeSchemas(null!, repository, null);

        Should.NotThrow(() => schemas.AddProblemExtensions(new OpenApiSchema()));
        Should.NotThrow(() => schemas.AddProblemExtensions(new OpenApiSchemaReference("Missing")));
    }

    [Fact]
    public void AddProblemExtensions_SchemaWithoutProperties_GetsTheExtensionsVerbatim()
    {
        var repository = new SchemaRepository();
        repository.AddDefinition("Problem", new OpenApiSchema { Type = JsonSchemaType.Object });
        var schemas = new EnvelopeSchemas(null!, repository, System.Text.Json.JsonNamingPolicy.SnakeCaseLower);

        schemas.AddProblemExtensions(new OpenApiSchemaReference("Problem"));

        ((OpenApiSchema)repository.Schemas["Problem"]).Properties!.Keys
            .ShouldBe(["code", "requestId", "correlationId", "errors", "traceId"], ignoreOrder: true);
    }
}
