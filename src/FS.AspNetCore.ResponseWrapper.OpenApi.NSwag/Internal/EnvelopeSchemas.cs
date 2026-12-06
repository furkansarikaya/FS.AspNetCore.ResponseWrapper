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
    private static readonly ConditionalWeakTable<OpenApiDocument, HashSet<JsonSchema>> Rewritten = [];

    /// <summary>The shared <c>ApiErrorResponse</c> component.</summary>
    public JsonSchema Error() => Component(ErrorName, () =>
    {
        var schema = new JsonSchema { Type = JsonObjectType.Object, Description = EnvelopeTexts.ErrorEnvelope };
        schema.Properties[Name("Success")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Boolean,
            IsRequired = true,
            Description = EnvelopeTexts.Success,
        };

        // Any value: null, or the body of an error result such as Conflict(body), which the runtime keeps as data.
        schema.Properties[Name("Data")] = new JsonSchemaProperty { Description = EnvelopeTexts.ErrorData };
        schema.Properties[Name("Message")] = Nullable(JsonObjectType.String, EnvelopeTexts.Message);
        schema.Properties[Name("Errors")] = StringArray(EnvelopeTexts.Errors);
        schema.Properties[Name("ValidationErrors")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Object,
            IsNullableRaw = true,
            AdditionalPropertiesSchema = new JsonSchema
            {
                Type = JsonObjectType.Array,
                Item = new JsonSchema { Type = JsonObjectType.String },
            },
            Description = EnvelopeTexts.ValidationErrors,
        };
        schema.Properties[Name("Metadata")] = Reference(Metadata());
        schema.Properties[Name("StatusCode")] = Nullable(JsonObjectType.String, EnvelopeTexts.StatusCode);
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

            foreach (var part in component.AllOf)
            {
                component.AdditionalPropertiesSchema ??= part.ActualSchema.AdditionalPropertiesSchema;
            }

            component.AllOf.Clear();
            component.Type = JsonObjectType.Object;
        }

        TryAdd(component, "code", Nullable(JsonObjectType.String, EnvelopeTexts.ProblemCode));
        TryAdd(component, "requestId", Nullable(JsonObjectType.String, EnvelopeTexts.RequestId));
        TryAdd(component, "correlationId", Nullable(JsonObjectType.String, EnvelopeTexts.CorrelationId));
        TryAdd(component, "errors", StringArray(EnvelopeTexts.ProblemErrors));
        TryAdd(component, "traceId", Nullable(JsonObjectType.String, EnvelopeTexts.ProblemTraceId));
        return ReferenceTo(component);

        static void TryAdd(JsonSchema schema, string name, JsonSchemaProperty property) =>
            schema.Properties.TryAdd(name, property);
    }

    /// <summary>
    /// The success envelope for a response whose payload schema is <paramref name="payload"/>; <paramref name="dataName"/>
    /// names it (<c>ApiResponseOf{dataName}</c>). For a page, <paramref name="payload"/> is the <c>{ items }</c> object.
    /// </summary>
    public JsonSchema Success(JsonSchema payload, string dataName) =>
        SuccessComponent(dataName, () => Data(payload));

    /// <summary>The success envelope of a <c>Result.Success()</c>: <c>data</c> is always null.</summary>
    public JsonSchema SuccessWithoutData() => SuccessComponent("Void", () =>
    {
        var data = new JsonSchemaProperty { IsNullableRaw = true, Description = EnvelopeTexts.NoData };
        data.Enumeration.Add(null);
        return data;
    });

    /// <summary>The success envelope of an <c>IResult</c>, which declares no value type: <c>data</c> is any value.</summary>
    public JsonSchema SuccessWithAnyData() =>
        SuccessComponent("Object", () => new JsonSchemaProperty { Description = EnvelopeTexts.AnyData });

    /// <summary>
    /// The envelope of an application's own type derived from <c>ApiResponse&lt;T&gt;</c> that adds the members
    /// <paramref name="own"/>: the type's component (<paramref name="generated"/>), rewritten in place to <c>allOf</c>
    /// the envelope and those members (described as the generator describes them). <paramref name="envelope"/> when the
    /// type adds nothing.
    /// </summary>
    public JsonSchema Derived(JsonSchema generated, JsonSchema envelope, IReadOnlyList<string> own)
    {
        if (own.Count == 0)
        {
            return envelope;
        }

        if (Rewritten.GetValue(document, _ => []).Add(generated))
        {
            var members = new JsonSchema { Type = JsonObjectType.Object };
            var properties = generated.ActualProperties.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            generated.Properties.Clear();
            generated.AllOf.Clear();
            generated.Type = JsonObjectType.None;
            generated.AllowAdditionalProperties = true;
            foreach (var member in own.Where(properties.ContainsKey))
            {
                members.Properties[member] = properties[member];
            }

            generated.AllOf.Add(ReferenceTo(envelope));
            generated.AllOf.Add(members);
        }

        return generated;
    }

    private JsonSchema SuccessComponent(string dataName, Func<JsonSchemaProperty> data) => Component(EnvelopePrefix + dataName, () =>
    {
        var schema = new JsonSchema { Type = JsonObjectType.Object, Description = EnvelopeTexts.SuccessEnvelope };
        schema.Properties[Name("Success")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Boolean,
            IsRequired = true,
            Description = EnvelopeTexts.Success,
        };
        schema.Properties[Name("Data")] = data();
        schema.Properties[Name("Message")] = Nullable(JsonObjectType.String, EnvelopeTexts.Message);
        schema.Properties[Name("Metadata")] = Reference(Metadata());
        schema.Properties[Name("StatusCode")] = Nullable(JsonObjectType.String, EnvelopeTexts.StatusCode);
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
            Description = EnvelopeTexts.Items,
        };
        return page;
    }

    /// <summary>A reference to a component, as a schema usable in a response.</summary>
    public static JsonSchema ReferenceTo(JsonSchema component) => new() { Reference = component };

    private JsonSchema Metadata() => Component(MetadataName, () =>
    {
        var schema = new JsonSchema { Type = JsonObjectType.Object, Description = EnvelopeTexts.ResponseMetadata };
        schema.Properties[Name("RequestId")] = Nullable(JsonObjectType.String, EnvelopeTexts.RequestId);
        schema.Properties[Name("Timestamp")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.String,
            Format = JsonFormatStrings.DateTime,
            IsRequired = true,
            Description = EnvelopeTexts.Timestamp,
        };
        schema.Properties[Name("ExecutionTimeMs")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Integer,
            Format = JsonFormatStrings.Long,
            IsNullableRaw = true,
            Description = EnvelopeTexts.ExecutionTimeMs,
        };
        schema.Properties[Name("Version")] = Required(JsonObjectType.String, EnvelopeTexts.Version);
        schema.Properties[Name("CorrelationId")] = Nullable(JsonObjectType.String, EnvelopeTexts.CorrelationId);
        schema.Properties[Name("Path")] = Required(JsonObjectType.String, EnvelopeTexts.Path);
        schema.Properties[Name("Method")] = Required(JsonObjectType.String, EnvelopeTexts.Method);
        schema.Properties[Name("Pagination")] = NullableReference(Pagination(), EnvelopeTexts.Pagination);
        schema.Properties[Name("Query")] = NullableReference(Query(), EnvelopeTexts.Query);
        schema.Properties[Name("Additional")] = new JsonSchemaProperty
        {
            Type = JsonObjectType.Object,
            IsNullableRaw = true,
            AllowAdditionalProperties = true,
            Description = EnvelopeTexts.Additional,
        };
        return schema;
    });

    private JsonSchema Pagination() => Component(PaginationName, () =>
    {
        var schema = new JsonSchema { Type = JsonObjectType.Object, Description = EnvelopeTexts.PaginationMetadata };
        schema.Properties[Name("Page")] = Integer(JsonFormatStrings.Integer, EnvelopeTexts.Page);
        schema.Properties[Name("PageSize")] = Integer(JsonFormatStrings.Integer, EnvelopeTexts.PageSize);
        schema.Properties[Name("TotalPages")] = Integer(JsonFormatStrings.Integer, EnvelopeTexts.TotalPages);
        schema.Properties[Name("TotalItems")] = Integer(JsonFormatStrings.Long, EnvelopeTexts.TotalItems);
        schema.Properties[Name("HasNextPage")] = Required(JsonObjectType.Boolean, EnvelopeTexts.HasNextPage);
        schema.Properties[Name("HasPreviousPage")] = Required(JsonObjectType.Boolean, EnvelopeTexts.HasPreviousPage);
        return schema;
    });

    private JsonSchema Query() => Component(QueryName, () =>
    {
        var schema = new JsonSchema { Type = JsonObjectType.Object, Description = EnvelopeTexts.QueryMetadata };
        schema.Properties[Name("DatabaseQueriesCount")] = Integer(JsonFormatStrings.Integer, EnvelopeTexts.DatabaseQueriesCount);
        schema.Properties[Name("DatabaseExecutionTimeMs")] = Integer(JsonFormatStrings.Long, EnvelopeTexts.DatabaseExecutionTimeMs);
        schema.Properties[Name("CacheHits")] = Integer(JsonFormatStrings.Integer, EnvelopeTexts.CacheHits);
        schema.Properties[Name("CacheMisses")] = Integer(JsonFormatStrings.Integer, EnvelopeTexts.CacheMisses);
        schema.Properties[Name("ExecutedQueries")] = StringArray(EnvelopeTexts.ExecutedQueries);
        return schema;
    });

    private string Name(string property) => naming?.ConvertName(property) ?? property;

    private static JsonSchemaProperty Integer(string format, string description) =>
        new() { Type = JsonObjectType.Integer, Format = format, IsRequired = true, Description = description };

    private static JsonSchemaProperty Required(JsonObjectType type, string description) =>
        new() { Type = type, IsRequired = true, Description = description };

    private static JsonSchemaProperty Nullable(JsonObjectType type, string description) =>
        new() { Type = type, IsNullableRaw = true, Description = description };

    private static JsonSchemaProperty StringArray(string description) => new()
    {
        Type = JsonObjectType.Array,
        Item = new JsonSchema { Type = JsonObjectType.String },
        IsNullableRaw = true,
        Description = description,
    };

    private static JsonSchemaProperty Reference(JsonSchema component) => new() { Reference = component };

    // nullable + allOf: the OpenAPI 3.0 spelling Swashbuckle writes for an optional reference.
    private static JsonSchemaProperty NullableReference(JsonSchema component, string description) =>
        new() { IsNullableRaw = true, AllOf = { ReferenceTo(component) }, Description = description };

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
            // The generator may already hold a component of that name (an action returning ApiResponse<T> makes it describe
            // ApiResponseOfT, ResponseMetadata, ...). Ours must get the name whatever the order of the operations, so the
            // generator's copy moves aside; it is dropped once nothing references it (ComponentPruner).
            if (document.Definitions.TryGetValue(name, out var generated))
            {
                var aside = name + "Generated";
                for (var i = 2; document.Definitions.ContainsKey(aside); i++)
                {
                    aside = name + "Generated" + i;
                }

                document.Definitions.Remove(name);
                document.Definitions[aside] = generated;
                ComponentPruner.Replaced(document, generated);
            }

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
