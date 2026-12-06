using NJsonSchema;
using NSwag;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;

/// <summary>Names a payload schema the way NSwag names generic types (<c>ListOfUserDto</c>), for envelope component names.</summary>
internal static class SchemaNames
{
    public static string Of(JsonSchema schema, OpenApiDocument document)
    {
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
            return Of(schema.OneOf.First(), document);
        }

        var type = schema.Type & ~JsonObjectType.Null;
        if (type.HasFlag(JsonObjectType.Array) && schema.Item is not null)
        {
            return "ListOf" + Of(schema.Item, document);
        }

        if (schema.AdditionalPropertiesSchema is { } values)
        {
            return "DictionaryOf" + Of(values, document);
        }

        return type switch
        {
            JsonObjectType.String => schema.Format == JsonFormatStrings.DateTime ? "DateTime" : "String",
            JsonObjectType.Integer => schema.Format == JsonFormatStrings.Long ? "Long" : "Integer",
            JsonObjectType.Number => "Number",
            JsonObjectType.Boolean => "Boolean",
            _ => "Object",
        };
    }
}
