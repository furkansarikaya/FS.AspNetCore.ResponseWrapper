using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Internal;

/// <summary>
/// Writes the envelope components collected by <see cref="EnvelopeOperationTransformer"/>. Document transformers run
/// after every operation transformer, so each component is added once per document and overrides the generator's own
/// CLR-shaped <c>ApiResponseOf{T}</c> / <c>ResponseMetadata</c>.
/// </summary>
internal sealed class EnvelopeDocumentTransformer : IOpenApiDocumentTransformer
{
    public static readonly EnvelopeDocumentTransformer Instance = new();

    private EnvelopeDocumentTransformer()
    {
    }

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        DocumentComponents.WriteTo(document);
        return Task.CompletedTask;
    }
}
