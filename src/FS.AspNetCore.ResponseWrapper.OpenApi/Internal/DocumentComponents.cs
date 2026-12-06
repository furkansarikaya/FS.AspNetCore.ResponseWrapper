using System.Runtime.CompilerServices;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.OpenApi;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Internal;

/// <summary>
/// The schema components one document needs, collected while its operations are transformed and written into
/// <c>components.schemas</c> by <see cref="EnvelopeDocumentTransformer"/> once every operation is done.
/// </summary>
/// <remarks>
/// Envelope components are written last on purpose: an action that returns <c>ApiResponse&lt;T&gt;</c> makes the
/// generator emit its own <c>ApiResponseOfT</c> and <c>ResponseMetadata</c> components from the CLR shape, and the
/// envelope documented here (which matches the serialized output) must win. Property names follow the host's
/// <see cref="JsonSerializerOptions.PropertyNamingPolicy"/>; the extension members of problem details are written
/// verbatim by the runtime and are documented verbatim.
/// </remarks>
internal sealed class DocumentComponents
{
    public const string ErrorResponseName = "ApiErrorResponse";
    public const string EnvelopePrefix = "ApiResponseOf";

    private static readonly ConditionalWeakTable<OpenApiDocument, DocumentComponents> Pending = [];

    private readonly OpenApiDocument _document;
    private readonly JsonNamingPolicy? _naming;
    private readonly Dictionary<string, IOpenApiSchema> _owned = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IOpenApiSchema> _referenced = new(StringComparer.Ordinal);
    private readonly HashSet<string> _problems = new(StringComparer.Ordinal);

    private DocumentComponents(OpenApiDocument document, JsonSerializerOptions json)
    {
        _document = document;
        _naming = json.PropertyNamingPolicy;
    }

    public static DocumentComponents For(OpenApiDocument document, JsonSerializerOptions json) =>
        Pending.GetValue(document, d => new DocumentComponents(d, json));

    /// <summary>Writes the collected components into <paramref name="document"/>, once.</summary>
    public static void WriteTo(OpenApiDocument document)
    {
        if (!Pending.TryGetValue(document, out var components))
        {
            return;
        }

        Pending.Remove(document);
        document.Components ??= new OpenApiComponents();
        var schemas = document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);
        foreach (var (name, schema) in components._referenced)
        {
            schemas.TryAdd(name, schema);
        }

        foreach (var (name, schema) in components._owned)
        {
            schemas[name] = schema;
        }

        foreach (var id in components._problems)
        {
            if (schemas.TryGetValue(id, out var schema) && schema is OpenApiSchema problem)
            {
                AddProblemExtensions(problem);
            }
        }
    }

    // The runtime writes these extension members verbatim (not through the naming policy); traceId comes from the
    // framework's problem details writer. HttpValidationProblemDetails already declares errors as field -> messages,
    // which is what the runtime writes for validation failures.
    private static void AddProblemExtensions(OpenApiSchema problem)
    {
        problem.Properties ??= new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);
        problem.Properties.TryAdd("code", String(nullable: true));
        problem.Properties.TryAdd("requestId", String(nullable: true));
        problem.Properties.TryAdd("correlationId", String(nullable: true));
        problem.Properties.TryAdd("errors", StringArray(nullable: true));
        problem.Properties.TryAdd("traceId", String(nullable: true));
    }

    public bool Has(string id) =>
        _referenced.ContainsKey(id) || _owned.ContainsKey(id) || _document.Components?.Schemas?.ContainsKey(id) == true;

    public OpenApiSchemaReference Reference(string id) => new(id, _document);

    /// <summary>Registers a schema the generator describes (a page item, ProblemDetails) unless the document has it.</summary>
    public void AddReferenced(string id, IOpenApiSchema schema) => _referenced.TryAdd(id, schema);

    /// <summary><c>ApiResponseOf{name}</c>: <c>success</c>, <c>data</c>, <c>message</c>, <c>statusCode</c>, <c>metadata</c>.</summary>
    public OpenApiSchemaReference SuccessEnvelope(string dataName, IOpenApiSchema data)
    {
        var name = EnvelopePrefix + dataName;
        if (!_owned.ContainsKey(name))
        {
            _owned[name] = Object(
                [nameof(ApiResponse<object>.Success)],
                (nameof(ApiResponse<object>.Success), Boolean()),
                (nameof(ApiResponse<object>.Data), data),
                (nameof(ApiResponse<object>.Message), String(nullable: true)),
                (nameof(ApiResponse<object>.StatusCode), String(nullable: true)),
                (nameof(ApiResponse<object>.Metadata), Metadata()));
        }

        return Reference(name);
    }

    /// <summary>The <c>data</c> of a page: <c>{ items: TItem[] }</c>.</summary>
    public OpenApiSchema PageData(IOpenApiSchema item) =>
        Object([nameof(Models.Paging.CleanPagedResult<object>.Items)],
            (nameof(Models.Paging.CleanPagedResult<object>.Items), new OpenApiSchema { Type = JsonSchemaType.Array, Items = item }));

    /// <summary>The shared error envelope.</summary>
    public OpenApiSchemaReference ErrorEnvelope()
    {
        if (!_owned.ContainsKey(ErrorResponseName))
        {
            _owned[ErrorResponseName] = Object(
                [nameof(ApiResponse<object>.Success)],
                (nameof(ApiResponse<object>.Success), Boolean()),
                (nameof(ApiResponse<object>.Data), new OpenApiSchema { Type = JsonSchemaType.Null }),
                (nameof(ApiResponse<object>.Message), String(nullable: true)),
                (nameof(ApiResponse<object>.StatusCode), String(nullable: true)),
                (nameof(ApiResponse<object>.Errors), StringArray(nullable: true)),
                (nameof(ApiResponse<object>.ValidationErrors), new OpenApiSchema
                {
                    Type = JsonSchemaType.Object | JsonSchemaType.Null,
                    AdditionalProperties = StringArray(),
                }),
                (nameof(ApiResponse<object>.Metadata), Metadata()));
        }

        return Reference(ErrorResponseName);
    }

    /// <summary>
    /// Marks a framework problem details component (<c>ProblemDetails</c>, <c>HttpValidationProblemDetails</c>) to be
    /// extended with the members the runtime adds: <c>code</c>, <c>requestId</c>, <c>correlationId</c> and <c>errors</c>.
    /// </summary>
    public void ExtendProblem(OpenApiSchemaReference problem) => _problems.Add(problem.Reference.Id!);

    private OpenApiSchemaReference Metadata()
    {
        const string pagination = nameof(PaginationMetadata);
        const string query = nameof(QueryMetadata);
        const string metadata = nameof(ResponseMetadata);

        if (!_owned.ContainsKey(metadata))
        {
            _owned[metadata] = Object(
                [nameof(ResponseMetadata.Timestamp), nameof(ResponseMetadata.Version), nameof(ResponseMetadata.Path), nameof(ResponseMetadata.Method)],
                (nameof(ResponseMetadata.RequestId), String(nullable: true)),
                (nameof(ResponseMetadata.Timestamp), new OpenApiSchema { Type = JsonSchemaType.String, Format = "date-time" }),
                (nameof(ResponseMetadata.CorrelationId), String(nullable: true)),
                (nameof(ResponseMetadata.Path), String()),
                (nameof(ResponseMetadata.Method), String()),
                (nameof(ResponseMetadata.Version), String()),
                (nameof(ResponseMetadata.ExecutionTimeMs), Integer("int64", nullable: true)),
                (nameof(ResponseMetadata.Query), OrNull(Reference(query))),
                (nameof(ResponseMetadata.Pagination), OrNull(Reference(pagination))),
                (nameof(ResponseMetadata.Additional), new OpenApiSchema { Type = JsonSchemaType.Object | JsonSchemaType.Null }));

            _owned[pagination] = Object(
                [
                    nameof(PaginationMetadata.Page), nameof(PaginationMetadata.PageSize), nameof(PaginationMetadata.TotalPages),
                    nameof(PaginationMetadata.TotalItems), nameof(PaginationMetadata.HasNextPage), nameof(PaginationMetadata.HasPreviousPage),
                ],
                (nameof(PaginationMetadata.Page), Integer("int32")),
                (nameof(PaginationMetadata.PageSize), Integer("int32")),
                (nameof(PaginationMetadata.TotalPages), Integer("int32")),
                (nameof(PaginationMetadata.TotalItems), Integer("int64")),
                (nameof(PaginationMetadata.HasNextPage), Boolean()),
                (nameof(PaginationMetadata.HasPreviousPage), Boolean()));

            _owned[query] = Object(
                [
                    nameof(QueryMetadata.DatabaseQueriesCount), nameof(QueryMetadata.DatabaseExecutionTimeMs),
                    nameof(QueryMetadata.CacheHits), nameof(QueryMetadata.CacheMisses),
                ],
                (nameof(QueryMetadata.DatabaseQueriesCount), Integer("int32")),
                (nameof(QueryMetadata.DatabaseExecutionTimeMs), Integer("int64")),
                (nameof(QueryMetadata.CacheHits), Integer("int32")),
                (nameof(QueryMetadata.CacheMisses), Integer("int32")),
                (nameof(QueryMetadata.ExecutedQueries), StringArray(nullable: true)));
        }

        return Reference(metadata);
    }

    private OpenApiSchema Object(string[] required, params (string ClrName, IOpenApiSchema Schema)[] properties)
    {
        var schema = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal),
            Required = new HashSet<string>(required.Select(Name), StringComparer.Ordinal),
        };
        foreach (var (clrName, propertySchema) in properties)
        {
            schema.Properties[Name(clrName)] = propertySchema;
        }

        return schema;
    }

    private string Name(string clrName) => _naming?.ConvertName(clrName) ?? clrName;

    private static OpenApiSchema OrNull(IOpenApiSchema schema) =>
        new() { OneOf = [new OpenApiSchema { Type = JsonSchemaType.Null }, schema] };

    private static OpenApiSchema Boolean() => new() { Type = JsonSchemaType.Boolean };

    private static OpenApiSchema String(bool nullable = false) =>
        new() { Type = nullable ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String };

    private static OpenApiSchema Integer(string format, bool nullable = false) =>
        new() { Type = nullable ? JsonSchemaType.Integer | JsonSchemaType.Null : JsonSchemaType.Integer, Format = format };

    private static OpenApiSchema StringArray(bool nullable = false) => new()
    {
        Type = nullable ? JsonSchemaType.Array | JsonSchemaType.Null : JsonSchemaType.Array,
        Items = String(),
    };
}
