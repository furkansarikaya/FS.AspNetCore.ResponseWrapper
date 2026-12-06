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
/// verbatim by the runtime and are documented verbatim. Components the generator described for a response schema that
/// was replaced (page types, the CLR envelope, framework problem details in envelope mode) are removed when nothing
/// references them any more.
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
    private readonly HashSet<string> _replaced = new(StringComparer.Ordinal);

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

        ComponentPruner.Prune(document, components._replaced);
    }

    // The runtime writes these extension members verbatim (not through the naming policy); traceId comes from the
    // framework's problem details writer. HttpValidationProblemDetails already declares errors as field -> messages,
    // which is what the runtime writes for validation failures.
    private static void AddProblemExtensions(OpenApiSchema problem)
    {
        problem.Properties ??= new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);
        problem.Properties.TryAdd("code", String(EnvelopeTexts.ProblemCode, nullable: true));
        problem.Properties.TryAdd("requestId", String(EnvelopeTexts.RequestId, nullable: true));
        problem.Properties.TryAdd("correlationId", String(EnvelopeTexts.CorrelationId, nullable: true));
        problem.Properties.TryAdd("errors", StringArray(EnvelopeTexts.ProblemErrors, nullable: true));
        problem.Properties.TryAdd("traceId", String(EnvelopeTexts.ProblemTraceId, nullable: true));
    }

    public bool Has(string id) =>
        _referenced.ContainsKey(id) || _owned.ContainsKey(id) || _document.Components?.Schemas?.ContainsKey(id) == true;

    public OpenApiSchemaReference Reference(string id) => new(id, _document);

    /// <summary>Registers a schema the generator describes (a page item, ProblemDetails) unless the document has it.</summary>
    public void AddReferenced(string id, IOpenApiSchema schema) => _referenced.TryAdd(id, schema);

    /// <summary>Whether this add-on already wrote the component <paramref name="id"/>.</summary>
    public bool IsOwned(string id) => _owned.ContainsKey(id);

    /// <summary>Writes the component <paramref name="id"/>, replacing the one the generator described under that id.</summary>
    public void Own(string id, IOpenApiSchema schema) => _owned[id] = schema;

    /// <summary>
    /// Notes that a response schema the generator produced is replaced by an envelope, so the components only it
    /// pulled in can be dropped once nothing references them.
    /// </summary>
    public void Replaced(IOpenApiSchema? original)
    {
        if (original is OpenApiSchemaReference { Reference.Id: { } id })
        {
            _replaced.Add(id);
        }
        else if (original is OpenApiSchema { Items: OpenApiSchemaReference { Reference.Id: { } itemId } })
        {
            _replaced.Add(itemId);
        }
    }

    /// <summary><c>ApiResponseOf{name}</c>: <c>success</c>, <c>data</c>, <c>message</c>, <c>metadata</c>, <c>statusCode</c>.</summary>
    public OpenApiSchemaReference SuccessEnvelope(string dataName, IOpenApiSchema data)
    {
        var name = EnvelopePrefix + dataName;
        if (!_owned.ContainsKey(name))
        {
            _owned[name] = Object(
                EnvelopeTexts.SuccessEnvelope,
                [nameof(ApiResponse<object>.Success)],
                (nameof(ApiResponse<object>.Success), Boolean(EnvelopeTexts.Success)),
                (nameof(ApiResponse<object>.Data), data),
                (nameof(ApiResponse<object>.Message), String(EnvelopeTexts.Message, nullable: true)),
                (nameof(ApiResponse<object>.Metadata), Metadata()),
                (nameof(ApiResponse<object>.StatusCode), String(EnvelopeTexts.StatusCode, nullable: true)));
        }

        return Reference(name);
    }

    /// <summary>The <c>data</c> of a success envelope that carries no value (<c>Result.Success()</c>).</summary>
    public static OpenApiSchema NoData() => new() { Type = JsonSchemaType.Null, Description = EnvelopeTexts.NoData };

    /// <summary>The <c>data</c> of a success envelope whose value type is not declared (an <c>IResult</c>): any value.</summary>
    public static OpenApiSchema AnyData() => new() { Description = EnvelopeTexts.AnyData };

    /// <summary>The <c>data</c> of a page: <c>{ items: TItem[] }</c>.</summary>
    public OpenApiSchema PageData(IOpenApiSchema item) =>
        Object(
            null,
            [nameof(Models.Paging.CleanPagedResult<object>.Items)],
            (nameof(Models.Paging.CleanPagedResult<object>.Items),
                new OpenApiSchema { Type = JsonSchemaType.Array, Items = item, Description = EnvelopeTexts.Items }));

    /// <summary>The shared error envelope.</summary>
    public OpenApiSchemaReference ErrorEnvelope()
    {
        if (!_owned.ContainsKey(ErrorResponseName))
        {
            _owned[ErrorResponseName] = Object(
                EnvelopeTexts.ErrorEnvelope,
                [nameof(ApiResponse<object>.Success)],
                (nameof(ApiResponse<object>.Success), Boolean(EnvelopeTexts.Success)),
                (nameof(ApiResponse<object>.Data), new OpenApiSchema { Description = EnvelopeTexts.ErrorData }),
                (nameof(ApiResponse<object>.Message), String(EnvelopeTexts.Message, nullable: true)),
                (nameof(ApiResponse<object>.Errors), StringArray(EnvelopeTexts.Errors, nullable: true)),
                (nameof(ApiResponse<object>.ValidationErrors), new OpenApiSchema
                {
                    Type = JsonSchemaType.Object | JsonSchemaType.Null,
                    AdditionalProperties = StringArray(),
                    Description = EnvelopeTexts.ValidationErrors,
                }),
                (nameof(ApiResponse<object>.Metadata), Metadata()),
                (nameof(ApiResponse<object>.StatusCode), String(EnvelopeTexts.StatusCode, nullable: true)));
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
                EnvelopeTexts.ResponseMetadata,
                [nameof(ResponseMetadata.Timestamp), nameof(ResponseMetadata.Version), nameof(ResponseMetadata.Path), nameof(ResponseMetadata.Method)],
                (nameof(ResponseMetadata.RequestId), String(EnvelopeTexts.RequestId, nullable: true)),
                (nameof(ResponseMetadata.Timestamp), new OpenApiSchema { Type = JsonSchemaType.String, Format = "date-time", Description = EnvelopeTexts.Timestamp }),
                (nameof(ResponseMetadata.ExecutionTimeMs), Integer("int64", EnvelopeTexts.ExecutionTimeMs, nullable: true)),
                (nameof(ResponseMetadata.Version), String(EnvelopeTexts.Version)),
                (nameof(ResponseMetadata.CorrelationId), String(EnvelopeTexts.CorrelationId, nullable: true)),
                (nameof(ResponseMetadata.Path), String(EnvelopeTexts.Path)),
                (nameof(ResponseMetadata.Method), String(EnvelopeTexts.Method)),
                (nameof(ResponseMetadata.Pagination), OrNull(Reference(pagination), EnvelopeTexts.Pagination)),
                (nameof(ResponseMetadata.Query), OrNull(Reference(query), EnvelopeTexts.Query)),
                (nameof(ResponseMetadata.Additional), new OpenApiSchema
                {
                    Type = JsonSchemaType.Object | JsonSchemaType.Null,
                    Description = EnvelopeTexts.Additional,
                }));

            _owned[pagination] = Object(
                EnvelopeTexts.PaginationMetadata,
                [
                    nameof(PaginationMetadata.Page), nameof(PaginationMetadata.PageSize), nameof(PaginationMetadata.TotalPages),
                    nameof(PaginationMetadata.TotalItems), nameof(PaginationMetadata.HasNextPage), nameof(PaginationMetadata.HasPreviousPage),
                ],
                (nameof(PaginationMetadata.Page), Integer("int32", EnvelopeTexts.Page)),
                (nameof(PaginationMetadata.PageSize), Integer("int32", EnvelopeTexts.PageSize)),
                (nameof(PaginationMetadata.TotalPages), Integer("int32", EnvelopeTexts.TotalPages)),
                (nameof(PaginationMetadata.TotalItems), Integer("int64", EnvelopeTexts.TotalItems)),
                (nameof(PaginationMetadata.HasNextPage), Boolean(EnvelopeTexts.HasNextPage)),
                (nameof(PaginationMetadata.HasPreviousPage), Boolean(EnvelopeTexts.HasPreviousPage)));

            _owned[query] = Object(
                EnvelopeTexts.QueryMetadata,
                [
                    nameof(QueryMetadata.DatabaseQueriesCount), nameof(QueryMetadata.DatabaseExecutionTimeMs),
                    nameof(QueryMetadata.CacheHits), nameof(QueryMetadata.CacheMisses),
                ],
                (nameof(QueryMetadata.DatabaseQueriesCount), Integer("int32", EnvelopeTexts.DatabaseQueriesCount)),
                (nameof(QueryMetadata.DatabaseExecutionTimeMs), Integer("int64", EnvelopeTexts.DatabaseExecutionTimeMs)),
                (nameof(QueryMetadata.CacheHits), Integer("int32", EnvelopeTexts.CacheHits)),
                (nameof(QueryMetadata.CacheMisses), Integer("int32", EnvelopeTexts.CacheMisses)),
                (nameof(QueryMetadata.ExecutedQueries), StringArray(EnvelopeTexts.ExecutedQueries, nullable: true)));
        }

        return Reference(metadata);
    }

    private OpenApiSchema Object(string? description, string[] required, params (string ClrName, IOpenApiSchema Schema)[] properties)
    {
        var schema = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Description = description,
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

    private static OpenApiSchema OrNull(IOpenApiSchema schema, string description) =>
        new() { OneOf = [new OpenApiSchema { Type = JsonSchemaType.Null }, schema], Description = description };

    private static OpenApiSchema Boolean(string description) =>
        new() { Type = JsonSchemaType.Boolean, Description = description };

    private static OpenApiSchema String(string? description = null, bool nullable = false) => new()
    {
        Type = nullable ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String,
        Description = description,
    };

    private static OpenApiSchema Integer(string format, string description, bool nullable = false) => new()
    {
        Type = nullable ? JsonSchemaType.Integer | JsonSchemaType.Null : JsonSchemaType.Integer,
        Format = format,
        Description = description,
    };

    private static OpenApiSchema StringArray(string? description = null, bool nullable = false) => new()
    {
        Type = nullable ? JsonSchemaType.Array | JsonSchemaType.Null : JsonSchemaType.Array,
        Items = String(),
        Description = description,
    };
}
