using System.Runtime.CompilerServices;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;

/// <summary>
/// Builds the envelope components. Property names follow the host's naming policy; every component is added once
/// per document and found again by its id.
/// </summary>
internal sealed class EnvelopeSchemas(ISchemaGenerator generator, SchemaRepository repository, JsonNamingPolicy? namingPolicy)
{
    public const string ErrorResponseId = "ApiErrorResponse";

    private static readonly ConditionalWeakTable<SchemaRepository, HashSet<string>> ReplacedIds = [];
    private static readonly ConditionalWeakTable<SchemaRepository, HashSet<string>> DerivedIds = [];

    /// <summary>
    /// Notes that a response schema the generator produced is replaced by an envelope, so the components only it
    /// pulled in can be dropped (<see cref="ComponentPruner"/>) once nothing references them.
    /// </summary>
    public static void Replaced(SchemaRepository repository, IOpenApiSchema? original)
    {
        var id = original switch
        {
            OpenApiSchemaReference { Reference.Id: { } reference } => reference,
            OpenApiSchema { Items: OpenApiSchemaReference { Reference.Id: { } item } } => item,
            _ => null,
        };
        if (id is not null)
        {
            ReplacedIds.GetValue(repository, _ => []).Add(id);
        }
    }

    public static IReadOnlySet<string> ReplacedOf(SchemaRepository repository) =>
        ReplacedIds.TryGetValue(repository, out var ids) ? ids : new HashSet<string>();

    public OpenApiSchemaReference ErrorResponse()
    {
        if (!repository.Schemas.ContainsKey(ErrorResponseId))
        {
            repository.AddDefinition(ErrorResponseId, new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = EnvelopeTexts.ErrorEnvelope,
                Required = new HashSet<string> { Name("Success") },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    [Name("Success")] = new OpenApiSchema { Type = JsonSchemaType.Boolean, Description = EnvelopeTexts.Success },
                    [Name("Data")] = new OpenApiSchema { Description = EnvelopeTexts.ErrorData },
                    [Name("Message")] = Str(EnvelopeTexts.Message, nullable: true),
                    [Name("Errors")] = StrArray(EnvelopeTexts.Errors, nullable: true),
                    [Name("ValidationErrors")] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object | JsonSchemaType.Null,
                        AdditionalProperties = StrArray(),
                        Description = EnvelopeTexts.ValidationErrors,
                    },
                    [Name("Metadata")] = Metadata(),
                    [Name("StatusCode")] = Str(EnvelopeTexts.StatusCode, nullable: true),
                },
            });
        }

        return new OpenApiSchemaReference(ErrorResponseId);
    }

    public IOpenApiSchema Success(string id, IOpenApiSchema data)
    {
        if (!repository.Schemas.ContainsKey(id))
        {
            repository.AddDefinition(id, new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = EnvelopeTexts.SuccessEnvelope,
                Required = new HashSet<string> { Name("Success") },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    [Name("Success")] = new OpenApiSchema { Type = JsonSchemaType.Boolean, Description = EnvelopeTexts.Success },
                    [Name("Data")] = data,
                    [Name("Message")] = Str(EnvelopeTexts.Message, nullable: true),
                    [Name("Metadata")] = Metadata(),
                    [Name("StatusCode")] = Str(EnvelopeTexts.StatusCode, nullable: true),
                },
            });
        }

        return new OpenApiSchemaReference(id);
    }

    /// <summary>
    /// The envelope of an application's own type derived from <c>ApiResponse&lt;T&gt;</c> that adds the members
    /// <paramref name="own"/>: the type's component, rewritten to <c>allOf</c> the envelope and those members
    /// (described as the generator describes them). <paramref name="envelope"/> when the type adds nothing.
    /// </summary>
    public IOpenApiSchema Derived(Type type, IOpenApiSchema envelope, IReadOnlyList<string> own)
    {
        if (own.Count == 0 || generator.GenerateSchema(type, repository) is not OpenApiSchemaReference { Reference.Id: { } id })
        {
            return envelope;
        }

        var rewritten = DerivedIds.GetValue(repository, _ => []);
        if (rewritten.Add(id))
        {
            var generated = repository.Schemas[id];
            var members = new OpenApiSchema { Type = JsonSchemaType.Object, Properties = new Dictionary<string, IOpenApiSchema>() };
            foreach (var member in own)
            {
                if (generated.Properties?.TryGetValue(member, out var property) == true)
                {
                    members.Properties[member] = property;
                }

                if (generated.Required?.Contains(member) == true)
                {
                    (members.Required ??= new HashSet<string>()).Add(member);
                }
            }

            repository.Schemas[id] = new OpenApiSchema { AllOf = [envelope, members] };
        }

        return new OpenApiSchemaReference(id);
    }

    /// <summary>The <c>data</c> of a success envelope that carries no value (<c>Result.Success()</c>).</summary>
    public static IOpenApiSchema NoData() => new OpenApiSchema { Type = JsonSchemaType.Null, Description = EnvelopeTexts.NoData };

    /// <summary>The <c>data</c> of a success envelope whose value type is not declared (an <c>IResult</c>): any value.</summary>
    public static IOpenApiSchema AnyData() => new OpenApiSchema { Description = EnvelopeTexts.AnyData };

    public IOpenApiSchema Page(IOpenApiSchema item) => new OpenApiSchema
    {
        Type = JsonSchemaType.Object,
        Required = new HashSet<string> { Name("Items") },
        Properties = new Dictionary<string, IOpenApiSchema>
        {
            [Name("Items")] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = item, Description = EnvelopeTexts.Items },
        },
    };

    /// <summary>
    /// Generated from the real <see cref="ResponseMetadata"/> type, so the component is the one Swashbuckle itself
    /// produces for it (an action that returns <c>ApiResponse&lt;T&gt;</c> directly would otherwise collide), then
    /// rewritten in place to the shape the other OpenAPI add-ons document: what the runtime always writes is
    /// required and non-null, what it omits when empty (<c>query</c>, <c>pagination</c>) is nullable.
    /// </summary>
    public IOpenApiSchema Metadata()
    {
        var reference = generator.GenerateSchema(typeof(ResponseMetadata), repository);
        if (reference is OpenApiSchemaReference { Reference.Id: { } id } && repository.Schemas.TryGetValue(id, out var schema)
            && schema is OpenApiSchema metadata)
        {
            var pagination = Rewrite(typeof(PaginationMetadata), EnvelopeTexts.PaginationMetadata,
                [
                    nameof(PaginationMetadata.Page), nameof(PaginationMetadata.PageSize), nameof(PaginationMetadata.TotalPages),
                    nameof(PaginationMetadata.TotalItems), nameof(PaginationMetadata.HasNextPage), nameof(PaginationMetadata.HasPreviousPage),
                ],
                (nameof(PaginationMetadata.Page), Int("int32", EnvelopeTexts.Page)),
                (nameof(PaginationMetadata.PageSize), Int("int32", EnvelopeTexts.PageSize)),
                (nameof(PaginationMetadata.TotalPages), Int("int32", EnvelopeTexts.TotalPages)),
                (nameof(PaginationMetadata.TotalItems), Int("int64", EnvelopeTexts.TotalItems)),
                (nameof(PaginationMetadata.HasNextPage), new OpenApiSchema { Type = JsonSchemaType.Boolean, Description = EnvelopeTexts.HasNextPage }),
                (nameof(PaginationMetadata.HasPreviousPage), new OpenApiSchema { Type = JsonSchemaType.Boolean, Description = EnvelopeTexts.HasPreviousPage }));
            var query = Rewrite(typeof(QueryMetadata), EnvelopeTexts.QueryMetadata,
                [
                    nameof(QueryMetadata.DatabaseQueriesCount), nameof(QueryMetadata.DatabaseExecutionTimeMs),
                    nameof(QueryMetadata.CacheHits), nameof(QueryMetadata.CacheMisses),
                ],
                (nameof(QueryMetadata.DatabaseQueriesCount), Int("int32", EnvelopeTexts.DatabaseQueriesCount)),
                (nameof(QueryMetadata.DatabaseExecutionTimeMs), Int("int64", EnvelopeTexts.DatabaseExecutionTimeMs)),
                (nameof(QueryMetadata.CacheHits), Int("int32", EnvelopeTexts.CacheHits)),
                (nameof(QueryMetadata.CacheMisses), Int("int32", EnvelopeTexts.CacheMisses)),
                (nameof(QueryMetadata.ExecutedQueries), StrArray(EnvelopeTexts.ExecutedQueries, nullable: true)));

            Rewrite(
                metadata,
                EnvelopeTexts.ResponseMetadata,
                [nameof(ResponseMetadata.Timestamp), nameof(ResponseMetadata.Version), nameof(ResponseMetadata.Path), nameof(ResponseMetadata.Method)],
                (nameof(ResponseMetadata.RequestId), Str(EnvelopeTexts.RequestId, nullable: true)),
                (nameof(ResponseMetadata.Timestamp), new OpenApiSchema { Type = JsonSchemaType.String, Format = "date-time", Description = EnvelopeTexts.Timestamp }),
                (nameof(ResponseMetadata.ExecutionTimeMs), Int("int64", EnvelopeTexts.ExecutionTimeMs, nullable: true)),
                (nameof(ResponseMetadata.Version), Str(EnvelopeTexts.Version)),
                (nameof(ResponseMetadata.CorrelationId), Str(EnvelopeTexts.CorrelationId, nullable: true)),
                (nameof(ResponseMetadata.Path), Str(EnvelopeTexts.Path)),
                (nameof(ResponseMetadata.Method), Str(EnvelopeTexts.Method)),
                (nameof(ResponseMetadata.Pagination), NullableReference(pagination, EnvelopeTexts.Pagination)),
                (nameof(ResponseMetadata.Query), NullableReference(query, EnvelopeTexts.Query)),
                (nameof(ResponseMetadata.Additional), new OpenApiSchema { Type = JsonSchemaType.Object | JsonSchemaType.Null, Description = EnvelopeTexts.Additional }));
        }

        return reference;
    }

    private OpenApiSchemaReference Rewrite(Type type, string description, string[] required, params (string ClrName, IOpenApiSchema Schema)[] properties)
    {
        var reference = generator.GenerateSchema(type, repository);
        if (reference is OpenApiSchemaReference { Reference.Id: { } id }
            && repository.Schemas.TryGetValue(id, out var schema) && schema is OpenApiSchema concrete)
        {
            Rewrite(concrete, description, required, properties);
        }

        return (OpenApiSchemaReference)reference;
    }

    private void Rewrite(OpenApiSchema schema, string description, string[] required, params (string ClrName, IOpenApiSchema Schema)[] properties)
    {
        schema.AdditionalPropertiesAllowed = true;
        schema.Description = description;
        schema.Required = new HashSet<string>(required.Select(Name));
        schema.Properties = new Dictionary<string, IOpenApiSchema>();
        foreach (var (clrName, property) in properties)
        {
            schema.Properties[Name(clrName)] = property;
        }
    }

    /// <summary>
    /// Adds the extensions the ProblemDetails error format writes to the framework's ProblemDetails component:
    /// <c>code</c>, <c>requestId</c>, <c>correlationId</c>, <c>errors</c> and the framework writer's <c>traceId</c>.
    /// The runtime writes them verbatim (not through the naming policy), so they are documented verbatim.
    /// Idempotent; an <c>errors</c> the component already declares (validation problems) is kept.
    /// </summary>
    public void AddProblemExtensions(IOpenApiSchema problem)
    {
        if (problem is not OpenApiSchemaReference { Reference.Id: { } id }
            || !repository.Schemas.TryGetValue(id, out var schema)
            || schema is not OpenApiSchema concrete)
        {
            return;
        }

        concrete.Properties ??= new Dictionary<string, IOpenApiSchema>();
        concrete.Properties.TryAdd("code", Str(EnvelopeTexts.ProblemCode, nullable: true));
        concrete.Properties.TryAdd("requestId", Str(EnvelopeTexts.RequestId, nullable: true));
        concrete.Properties.TryAdd("correlationId", Str(EnvelopeTexts.CorrelationId, nullable: true));
        concrete.Properties.TryAdd("errors", StrArray(EnvelopeTexts.ProblemErrors, nullable: true));
        concrete.Properties.TryAdd("traceId", Str(EnvelopeTexts.ProblemTraceId, nullable: true));
    }

    private string Name(string pascal) => namingPolicy?.ConvertName(pascal) ?? pascal;

    private static OpenApiSchema NullableReference(OpenApiSchemaReference component, string description) =>
        new() { AllOf = [component], Type = JsonSchemaType.Null, Description = description };

    private static OpenApiSchema Int(string format, string description, bool nullable = false) => new()
    {
        Type = nullable ? JsonSchemaType.Integer | JsonSchemaType.Null : JsonSchemaType.Integer,
        Format = format,
        Description = description,
    };

    private static OpenApiSchema Str(string? description = null, bool nullable = false) => new()
    {
        Type = nullable ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String,
        Description = description,
    };

    private static OpenApiSchema StrArray(string? description = null, bool nullable = false) => new()
    {
        Type = nullable ? JsonSchemaType.Array | JsonSchemaType.Null : JsonSchemaType.Array,
        Items = Str(),
        Description = description,
    };
}
