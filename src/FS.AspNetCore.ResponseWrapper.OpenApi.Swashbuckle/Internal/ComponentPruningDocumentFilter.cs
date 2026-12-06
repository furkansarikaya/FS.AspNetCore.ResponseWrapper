using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;

/// <summary>Drops the generator components that only a replaced response schema referenced, once every operation is done.</summary>
internal sealed class ComponentPruningDocumentFilter : IDocumentFilter
{
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context) =>
        ComponentPruner.Prune(swaggerDoc, EnvelopeSchemas.ReplacedOf(context.SchemaRepository));
}
