using NJsonSchema;
using NSwag;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;

/// <summary>
/// Names a payload schema for envelope component names (<c>ApiResponseOf{name}</c>): the document's own component name
/// when the schema is one, <c>ListOf{Item}</c> / <c>DictionaryOf{Value}</c> for collections, and the CLR type name
/// (<c>Int32</c>, <c>String</c>, <c>DateTime</c>) for everything else, like the other OpenAPI add-ons.
/// </summary>
internal static class SchemaNames
{
    public static string Of(JsonSchema schema, OpenApiDocument document, Type? clrType = null)
    {
        clrType = clrType is null ? null : Nullable.GetUnderlyingType(clrType) ?? clrType;
        var actual = schema.Reference ?? schema;
        foreach (var (name, definition) in document.Definitions)
        {
            if (ReferenceEquals(definition, actual))
            {
                return name;
            }
        }

        if (schema.OneOf.Count == 1 && schema.Reference is null)
        {
            return Of(schema.OneOf.First(), document, clrType);
        }

        var type = schema.Type & ~JsonObjectType.Null;
        if (type.HasFlag(JsonObjectType.Array) && schema.Item is not null)
        {
            return "ListOf" + Of(schema.Item, document, ElementType(clrType));
        }

        if (schema.AdditionalPropertiesSchema is { } values)
        {
            return "DictionaryOf" + Of(values, document, ValueType(clrType));
        }

        if (clrType is { IsArray: true } && clrType.GetElementType() is { } element)
        {
            return "ListOf" + element.Name; // byte[] is a base64 string, named like the other add-ons name arrays.
        }

        if (clrType is not null && type is JsonObjectType.String or JsonObjectType.Integer or JsonObjectType.Number or JsonObjectType.Boolean)
        {
            return clrType.Name;
        }

        return type switch
        {
            JsonObjectType.String => schema.Format == JsonFormatStrings.DateTime ? "DateTime" : "String",
            JsonObjectType.Integer => schema.Format == JsonFormatStrings.Long ? "Int64" : "Int32",
            JsonObjectType.Number => "Double",
            JsonObjectType.Boolean => "Boolean",
            _ => "Object",
        };
    }

    private static Type? ElementType(Type? type)
    {
        if (type is null)
        {
            return null;
        }

        if (type.IsArray)
        {
            return type.GetElementType();
        }

        return type.GetInterfaces().Append(type)
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            ?.GetGenericArguments()[0];
    }

    private static Type? ValueType(Type? type) =>
        type?.GetInterfaces().Append(type)
            .FirstOrDefault(i => i.IsGenericType
                && (i.GetGenericTypeDefinition() == typeof(IDictionary<,>) || i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)))
            ?.GetGenericArguments()[1];
}
