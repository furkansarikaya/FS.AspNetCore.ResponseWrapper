using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;
using NJsonSchema;
using NJsonSchema.Generation;
using NSwag;
using NSwag.Generation;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests;

public sealed class EnvelopeSchemasTests
{
    [Fact]
    public void Error_GeneratedNameAndItsAsideNameTaken_MovesTheGeneratedComponentToTheNextFreeName()
    {
        var document = new OpenApiDocument();
        var generated = new JsonSchema { Type = JsonObjectType.Object };
        var earlierAside = new JsonSchema { Type = JsonObjectType.Object };
        document.Definitions["ApiErrorResponse"] = generated;
        document.Definitions["ApiErrorResponseGenerated"] = earlierAside;
        var resolver = new OpenApiSchemaResolver(document, new SystemTextJsonSchemaGeneratorSettings());

        var error = new EnvelopeSchemas(document, resolver, null).Error();

        document.Definitions["ApiErrorResponse"].ShouldBeSameAs(error);
        document.Definitions["ApiErrorResponseGenerated"].ShouldBeSameAs(earlierAside);
        document.Definitions["ApiErrorResponseGenerated2"].ShouldBeSameAs(generated);
    }
}
