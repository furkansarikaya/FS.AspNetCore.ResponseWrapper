using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Formatters;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Masking;

/// <summary>
/// Wraps an MVC output formatter that does not write through the masked System.Text.Json options (XML, Newtonsoft.Json,
/// a JSON formatter with its own options...). It declines objects whose type graph has <see cref="MaskAttribute"/>
/// members, so content negotiation picks the masked JSON formatter instead, or answers 406 when
/// <c>ReturnHttpNotAcceptable</c> is set; a client can never get unmasked values by asking for another media type.
/// It also declines <c>?fields=</c> output (a <c>JsonNode</c> as <c>data</c>), which only System.Text.Json can write.
/// Every other object is written by the wrapped formatter as before.
/// </summary>
internal sealed class MaskingOutputFormatter(IOutputFormatter inner) : IOutputFormatter, IApiResponseTypeMetadataProvider
{
    public IOutputFormatter Inner => inner;

    public bool CanWriteResult(OutputFormatterCanWriteContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return !IsMasked(context.ObjectType, context.Object) && inner.CanWriteResult(context);
    }

    public Task WriteAsync(OutputFormatterWriteContext context) => inner.WriteAsync(context);

    public IReadOnlyList<string>? GetSupportedContentTypes(string? contentType, Type objectType) =>
        inner is IApiResponseTypeMetadataProvider provider && !MaskedTypes.Contains(objectType)
            ? provider.GetSupportedContentTypes(contentType, objectType)
            : null;

    private static bool IsMasked(Type? objectType, object? value) =>
        (objectType is not null && MaskedTypes.Contains(objectType))
        || (value is not null && value.GetType() != objectType && MaskedTypes.Contains(value.GetType()));
}
