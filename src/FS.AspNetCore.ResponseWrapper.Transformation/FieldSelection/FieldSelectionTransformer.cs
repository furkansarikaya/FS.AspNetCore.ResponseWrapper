using System.Text.Json;
using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Extensibility;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.Extensions.Options;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.Transformation.FieldSelection;

/// <summary>
/// Applies <c>?fields=</c> to the envelope data. It runs after pagination resolution, so a page keeps its
/// <c>metadata.pagination</c> and the selection applies to each item. The data is serialized with the JSON options the
/// host would use for this endpoint (MVC or Minimal API), so names, converters and masking match the normal response.
/// </summary>
internal sealed class FieldSelectionTransformer(
    IOptions<TransformationOptions> options,
    IOptions<MvcJsonOptions> mvcJsonOptions,
    IOptions<HttpJsonOptions> httpJsonOptions) : IResponseTransformer
{
    public ResponseTransformerStage Stage => ResponseTransformerStage.AfterPagination;

    public bool CanTransform(Type responseType) => options.Value.EnableFieldSelection;

    public object Transform(object data, HttpContext context) => Transform(data, data.GetType(), context);

    public object Transform(object data, Type dataType, HttpContext context)
    {
        var settings = options.Value;
        if (!context.Request.Query.TryGetValue(settings.FieldSelectionParameterName, out var values)
            || values.All(string.IsNullOrEmpty))
        {
            return data;
        }

        var fields = FieldTree.Parse(
            values.OfType<string>().Where(v => v.Length > 0),
            settings.FieldSelectionParameterName,
            settings.MaxSelectedFields,
            settings.MaxFieldDepth);

        // The declared type when ResponseWrapper keeps it (polymorphic contract), so the discriminator is written.
        var serializedType = dataType.IsInstanceOfType(data) ? dataType : data.GetType();
        var node = JsonSerializer.SerializeToNode(data, serializedType, JsonOptionsFor(context));
        if (node is not (JsonObject or JsonArray))
        {
            return data;
        }

        if (IsPage(data.GetType()))
        {
            // CleanPagedResult has a single property (the items); the selection applies to each item.
            foreach (var property in node.AsObject())
            {
                fields.Apply(property.Value);
            }
        }
        else
        {
            fields.Apply(node);
        }

        return node;
    }

    private static bool IsPage(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(CleanPagedResult<>);

    private JsonSerializerOptions JsonOptionsFor(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<ActionDescriptor>() is not null
            ? mvcJsonOptions.Value.JsonSerializerOptions
            : httpJsonOptions.Value.SerializerOptions;
}
