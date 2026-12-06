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

    public OpenApiSchemaReference ErrorResponse()
    {
        if (!repository.Schemas.ContainsKey(ErrorResponseId))
        {
            var validationErrors = Obj(
                additionalProperties: new OpenApiSchema { Type = JsonSchemaType.Array, Items = Str() });
            validationErrors.Description = "Field name to the messages that failed validation. Present for validation failures.";

            repository.AddDefinition(ErrorResponseId, new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "Envelope of every failed response: success is false and data is null.",
                Required = new HashSet<string> { Name("Success") },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    [Name("Success")] = new OpenApiSchema { Type = JsonSchemaType.Boolean },
                    [Name("Data")] = new OpenApiSchema { Type = JsonSchemaType.Null },
                    [Name("Message")] = Str(nullable: true),
                    [Name("StatusCode")] = Str(nullable: true, description: "Application error code, not the HTTP status."),
                    [Name("Errors")] = new OpenApiSchema { Type = JsonSchemaType.Array | JsonSchemaType.Null, Items = Str() },
                    [Name("ValidationErrors")] = validationErrors,
                    [Name("Metadata")] = Metadata(),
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
                Description = "Envelope of a successful response.",
                Required = new HashSet<string> { Name("Success") },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    [Name("Success")] = new OpenApiSchema { Type = JsonSchemaType.Boolean },
                    [Name("Data")] = data,
                    [Name("Message")] = Str(nullable: true),
                    [Name("StatusCode")] = Str(nullable: true, description: "Application status code, not the HTTP status."),
                    [Name("Metadata")] = Metadata(),
                },
            });
        }

        return new OpenApiSchemaReference(id);
    }

    public IOpenApiSchema Page(IOpenApiSchema item) => new OpenApiSchema
    {
        Type = JsonSchemaType.Object,
        Required = new HashSet<string> { Name("Items") },
        Properties = new Dictionary<string, IOpenApiSchema>
        {
            [Name("Items")] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = item },
        },
    };

    /// <summary>
    /// Generated from the real <see cref="ResponseMetadata"/> type, so the component is the one Swashbuckle itself
    /// produces for it (an action that returns <c>ApiResponse&lt;T&gt;</c> directly would otherwise collide), then
    /// completed in place to the shape the other OpenAPI add-ons document: what the runtime always writes is
    /// required and non-null, what it omits when empty (<c>query</c>, <c>pagination</c>) is nullable.
    /// </summary>
    public IOpenApiSchema Metadata()
    {
        var reference = generator.GenerateSchema(typeof(ResponseMetadata), repository);
        if (reference is OpenApiSchemaReference { Reference.Id: { } id } && repository.Schemas.TryGetValue(id, out var schema)
            && schema is OpenApiSchema metadata)
        {
            Complete(metadata, [nameof(ResponseMetadata.Timestamp), nameof(ResponseMetadata.Version), nameof(ResponseMetadata.Path), nameof(ResponseMetadata.Method)]);
            foreach (var property in new[] { nameof(ResponseMetadata.Version), nameof(ResponseMetadata.Path), nameof(ResponseMetadata.Method) })
            {
                metadata.Properties![Name(property)] = new OpenApiSchema { Type = JsonSchemaType.String };
            }

            foreach (var property in new[] { nameof(ResponseMetadata.Query), nameof(ResponseMetadata.Pagination) })
            {
                var key = Name(property);
                if (metadata.Properties!.TryGetValue(key, out var component) && component is OpenApiSchemaReference)
                {
                    metadata.Properties[key] = new OpenApiSchema { AllOf = [component], Type = JsonSchemaType.Null };
                }
            }

            metadata.Properties![Name(nameof(ResponseMetadata.Additional))] = new OpenApiSchema { Type = JsonSchemaType.Object | JsonSchemaType.Null };
            CompleteComponent(typeof(PaginationMetadata), [
                nameof(PaginationMetadata.Page), nameof(PaginationMetadata.PageSize), nameof(PaginationMetadata.TotalPages),
                nameof(PaginationMetadata.TotalItems), nameof(PaginationMetadata.HasNextPage), nameof(PaginationMetadata.HasPreviousPage)]);
            CompleteComponent(typeof(QueryMetadata), [
                nameof(QueryMetadata.DatabaseQueriesCount), nameof(QueryMetadata.DatabaseExecutionTimeMs),
                nameof(QueryMetadata.CacheHits), nameof(QueryMetadata.CacheMisses)]);
        }

        return reference;
    }

    private void CompleteComponent(Type type, string[] required)
    {
        if (generator.GenerateSchema(type, repository) is OpenApiSchemaReference { Reference.Id: { } id }
            && repository.Schemas.TryGetValue(id, out var schema) && schema is OpenApiSchema concrete)
        {
            Complete(concrete, required);
        }
    }

    private void Complete(OpenApiSchema schema, string[] required)
    {
        schema.AdditionalPropertiesAllowed = true;
        schema.Required = new HashSet<string>(required.Select(Name));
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
        concrete.Properties.TryAdd("code", Str(nullable: true));
        concrete.Properties.TryAdd("requestId", Str(nullable: true));
        concrete.Properties.TryAdd("correlationId", Str(nullable: true));
        concrete.Properties.TryAdd("errors", new OpenApiSchema { Type = JsonSchemaType.Array | JsonSchemaType.Null, Items = Str() });
        concrete.Properties.TryAdd("traceId", Str(nullable: true));
    }

    private string Name(string pascal) => namingPolicy?.ConvertName(pascal) ?? pascal;

    private static OpenApiSchema Str(bool nullable = false, string? description = null) => new()
    {
        Type = nullable ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String,
        Description = description,
    };

    private static OpenApiSchema Obj(IOpenApiSchema additionalProperties) => new()
    {
        Type = JsonSchemaType.Object | JsonSchemaType.Null,
        AdditionalProperties = additionalProperties,
    };
}
