using System.Runtime.CompilerServices;
using System.Text.Json;
using NJsonSchema;
using NJsonSchema.Generation;
using NSwag;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;

/// <summary>
/// Builds the envelope components of one document with NJsonSchema and registers them through the generator's
/// schema resolver, so every operation references the same component instead of inlining it. A component that already
/// exists in the document is reused, which is what deduplicates <c>ApiResponseOf{T}</c> across operations.
/// </summary>
internal sealed class EnvelopeSchemas(OpenApiDocument document, JsonSchemaResolver resolver, JsonNamingPolicy? naming)
{
    public const string MetadataName = "ResponseMetadata";
    public const string PaginationName = "PaginationMetadata";
    public const string QueryName = "QueryMetadata";
    public const string ErrorName = "ApiErrorResponse";
    public const string EnvelopePrefix = "ApiResponseOf";

    private static readonly ConditionalWeakTable<OpenApiDocument, Dictionary<string, JsonSchema>> Owned = [];

    /// <summary>The shared <c>ApiErrorResponse</c> component.</summary>
    public JsonSchema Error() => Component(ErrorName, () =>
    {
        var schema = new JsonSchema { Type = JsonObjectType.Object, Description = "Error envelope returned for every failed request." };
        schema.Properties[Name("Success")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Boolean,
            IsRequired = true,
            Description = "Always false.",
        };
        schema.Properties[Name("Data")] = new JsonSchemaProperty { IsNullableRaw = true, Description = "Always null." };
        schema.Properties[Name("Message")] = Nullable(JsonObjectType.String, "Human readable summary.");
        schema.Properties[Name("StatusCode")] = Nullable(JsonObjectType.String, "Application error code, not the HTTP status.");
        schema.Properties[Name("Errors")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Array,
            Item = new JsonSchema { Type = JsonObjectType.String },
            IsNullableRaw = true,
            Description = "Error details.",
        };
        schema.Properties[Name("ValidationErrors")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Object,
            IsNullableRaw = true,
            AdditionalPropertiesSchema = new JsonSchema
            {
                Type = JsonObjectType.Array,
                Item = new JsonSchema { Type = JsonObjectType.String },
            },
            Description = "Field errors, present for validation failures.",
        };
        schema.Properties[Name("Metadata")] = Reference(Metadata());
        return schema;
    });

    /// <summary>
    /// Extends the framework's <c>ProblemDetails</c> / <c>HttpValidationProblemDetails</c> component, which the generator
    /// already described, with the members the ProblemDetails error format writes: <c>code</c>, <c>requestId</c>,
    /// <c>correlationId</c>, <c>errors</c> and the framework writer's <c>traceId</c>. The runtime writes them verbatim
    /// (not through the naming policy), so they are documented verbatim. Idempotent. The validation component is
    /// flattened (its base members copied in) so its field-to-messages <c>errors</c> map does not contradict the
    /// <c>errors</c> array of the base component under <c>allOf</c>.
    /// </summary>
    /// <returns>A reference to the extended component.</returns>
    public static JsonSchema ExtendProblem(JsonSchema generated, bool validation)
    {
        var component = generated.ActualSchema;
        if (validation && component.AllOf.Count > 0)
        {
            foreach (var part in component.AllOf.ToList())
            {
                foreach (var (key, value) in part.ActualSchema.Properties)
                {
                    component.Properties[key] = value;
                }
            }

            component.AllOf.Clear();
            component.Type = JsonObjectType.Object;
        }

        TryAdd(component, "code", Nullable(JsonObjectType.String, null));
        TryAdd(component, "requestId", Nullable(JsonObjectType.String, null));
        TryAdd(component, "correlationId", Nullable(JsonObjectType.String, null));
        TryAdd(component, "traceId", Nullable(JsonObjectType.String, null));
        TryAdd(component, "errors", new JsonSchemaProperty
        {
            Type = JsonObjectType.Array,
            Item = new JsonSchema { Type = JsonObjectType.String },
            IsNullableRaw = true,
        });
        return ReferenceTo(component);

        static void TryAdd(JsonSchema schema, string name, JsonSchemaProperty property) =>
            schema.Properties.TryAdd(name, property);
    }

    /// <summary>
    /// The success envelope for a response whose payload schema is <paramref name="payload"/>; <paramref name="dataName"/>
    /// names it (<c>ApiResponseOf{dataName}</c>). For a page, <paramref name="payload"/> is the <c>{ items }</c> object.
    /// </summary>
    public JsonSchema Success(JsonSchema payload, string dataName) => Component(EnvelopePrefix + dataName, () =>
    {
        var schema = new JsonSchema { Type = JsonObjectType.Object, Description = "Success envelope." };
        schema.Properties[Name("Success")] = new JsonSchemaProperty { Type = JsonObjectType.Boolean, IsRequired = true };
        schema.Properties[Name("Data")] = Data(payload);
        schema.Properties[Name("Message")] = Nullable(JsonObjectType.String, null);
        schema.Properties[Name("StatusCode")] = Nullable(JsonObjectType.String, "Application code, not the HTTP status.");
        schema.Properties[Name("Metadata")] = Reference(Metadata());
        return schema;
    });

    /// <summary>The payload of a page: <c>{ items: TItem[] }</c>.</summary>
    public JsonSchema Page(JsonSchema item)
    {
        var page = new JsonSchema { Type = JsonObjectType.Object };
        page.Properties[Name("Items")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Array,
            Item = item,
            IsRequired = true,
        };
        return page;
    }

    /// <summary>A reference to a component, as a schema usable in a response.</summary>
    public static JsonSchema ReferenceTo(JsonSchema component) => new() { Reference = component };

    private JsonSchema Metadata() => Component(MetadataName, () =>
    {
        var schema = new JsonSchema { Type = JsonObjectType.Object, Description = "Request details attached to every envelope." };
        schema.Properties[Name("RequestId")] = Nullable(JsonObjectType.String, null);
        schema.Properties[Name("Timestamp")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.String,
            Format = JsonFormatStrings.DateTime,
            IsRequired = true,
        };
        schema.Properties[Name("CorrelationId")] = Nullable(JsonObjectType.String, null);
        schema.Properties[Name("Version")] = new JsonSchemaProperty { Type = JsonObjectType.String, IsRequired = true };
        schema.Properties[Name("Path")] = new JsonSchemaProperty { Type = JsonObjectType.String, IsRequired = true };
        schema.Properties[Name("Method")] = new JsonSchemaProperty { Type = JsonObjectType.String, IsRequired = true };
        schema.Properties[Name("ExecutionTimeMs")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Integer,
            Format = JsonFormatStrings.Long,
            IsNullableRaw = true,
        };
        schema.Properties[Name("Query")] = NullableReference(Query());
        schema.Properties[Name("Pagination")] = NullableReference(Pagination());
        schema.Properties[Name("Additional")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Object,
            IsNullableRaw = true,
            AllowAdditionalProperties = true,
            Description = "Values added by metadata providers.",
        };
        return schema;
    });

    private JsonSchema Pagination() => Component(PaginationName, () =>
    {
        var schema = new JsonSchema { Type = JsonObjectType.Object };
        schema.Properties[Name("Page")] = Integer(JsonFormatStrings.Integer);
        schema.Properties[Name("PageSize")] = Integer(JsonFormatStrings.Integer);
        schema.Properties[Name("TotalPages")] = Integer(JsonFormatStrings.Integer);
        schema.Properties[Name("TotalItems")] = Integer(JsonFormatStrings.Long);
        schema.Properties[Name("HasNextPage")] = new JsonSchemaProperty { Type = JsonObjectType.Boolean, IsRequired = true };
        schema.Properties[Name("HasPreviousPage")] = new JsonSchemaProperty { Type = JsonObjectType.Boolean, IsRequired = true };
        return schema;
    });

    private JsonSchema Query() => Component(QueryName, () =>
    {
        var schema = new JsonSchema { Type = JsonObjectType.Object };
        schema.Properties[Name("DatabaseQueriesCount")] = Integer(JsonFormatStrings.Integer);
        schema.Properties[Name("DatabaseExecutionTimeMs")] = Integer(JsonFormatStrings.Long);
        schema.Properties[Name("CacheHits")] = Integer(JsonFormatStrings.Integer);
        schema.Properties[Name("CacheMisses")] = Integer(JsonFormatStrings.Integer);
        schema.Properties[Name("ExecutedQueries")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Array,
            Item = new JsonSchema { Type = JsonObjectType.String },
            IsNullableRaw = true,
        };
        return schema;
    });

    private string Name(string property) => naming?.ConvertName(property) ?? property;

    private static JsonSchemaProperty Integer(string format) =>
        new() { Type = JsonObjectType.Integer, Format = format, IsRequired = true };

    private static JsonSchemaProperty Nullable(JsonObjectType type, string? description) =>
        new() { Type = type, IsNullableRaw = true, Description = description };

    private static JsonSchemaProperty Reference(JsonSchema component) => new() { Reference = component };

    private static JsonSchemaProperty NullableReference(JsonSchema component) =>
        new() { IsNullableRaw = true, OneOf = { ReferenceTo(component) } };

    /// <summary>
    /// The <c>data</c> property for <paramref name="payload"/> (a component reference or an inline schema): exactly the
    /// payload type, not nullable, like the other OpenAPI add-ons.
    /// </summary>
    private static JsonSchemaProperty Data(JsonSchema payload)
    {
        while (payload.Reference is null && payload.OneOf.Count == 1 && payload.Type == JsonObjectType.None)
        {
            payload = payload.OneOf.First();
        }

        if (payload.Reference is not null)
        {
            return new JsonSchemaProperty { Reference = payload.Reference };
        }

        return new JsonSchemaProperty
        {
            Type = payload.Type & ~JsonObjectType.Null,
            Format = payload.Format,
            Item = payload.Item,
            AdditionalPropertiesSchema = payload.AdditionalPropertiesSchema,
            AllowAdditionalProperties = payload.AllowAdditionalProperties,
        }.CopyPropertiesFrom(payload);
    }

    /// <summary>Returns the document's component named <paramref name="name"/>, creating it on first use.</summary>
    private JsonSchema Component(string name, Func<JsonSchema> create)
    {
        // A user type can have the same name (an action returning ApiResponse<T> gets "ApiResponseOfT"), so the
        // document's own definitions are not consulted: only components this class created count as ours.
        var owned = Owned.GetValue(document, _ => []);
        if (!owned.TryGetValue(name, out var schema))
        {
            schema = create();
            resolver.AppendSchema(schema, name);
            owned[name] = schema;
        }

        return schema;
    }
}

internal static class JsonSchemaPropertyExtensions
{
    public static JsonSchemaProperty CopyPropertiesFrom(this JsonSchemaProperty target, JsonSchema source)
    {
        foreach (var (key, value) in source.Properties)
        {
            target.Properties[key] = value;
        }

        foreach (var required in source.RequiredProperties.Where(r => !target.RequiredProperties.Contains(r)))
        {
            target.RequiredProperties.Add(required);
        }

        return target;
    }
}
