namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;

/// <summary>
/// Every description the add-on writes into a document. The OpenAPI add-ons (Microsoft.AspNetCore.OpenApi,
/// Swashbuckle, NSwag) carry the same strings so the three documents read alike; keep them in step.
/// A <c>$ref</c> cannot carry a description in OpenAPI 3.0, so properties that are plain references
/// (<c>data</c> of a success envelope, <c>metadata</c>) are described by the component they point to.
/// </summary>
internal static class EnvelopeTexts
{
    public const string SuccessEnvelope = "Envelope of a successful response: success is true and data holds the payload.";
    public const string ErrorEnvelope = "Envelope of a failed response: success is false and errors describe what went wrong.";
    public const string Success = "Whether the operation succeeded.";
    public const string ErrorData = "Null, or the body of an error result that is neither a message nor problem details, for example Conflict(body).";
    public const string NoData = "Always null: the operation returns no value.";
    public const string AnyData = "The value the endpoint returned. Its type is not declared: the endpoint returns IResult.";
    public const string Message = "Human-readable summary of the outcome. Omitted when there is none.";
    public const string StatusCode = "Application-specific status code, for example an error code or a workflow state. Not the HTTP status. Omitted when none applies.";
    public const string Errors = "Error messages of the failed request. Omitted when there are none.";
    public const string ValidationErrors = "Validation failures: field name to the messages that failed. Present only for validation failures.";
    public const string Items = "The items of the requested page. Paging details are in metadata.pagination.";

    public const string ResponseMetadata = "Details about the request that produced the response.";
    public const string RequestId = "Unique identifier of the request, for correlating with logs.";
    public const string Timestamp = "UTC time the response was generated.";
    public const string ExecutionTimeMs = "Time spent processing the request, in milliseconds. Omitted when not measured.";
    public const string Version = "API version of the endpoint.";
    public const string CorrelationId = "Identifier for tracing the request across services.";
    public const string Path = "Path of the request.";
    public const string Method = "HTTP method of the request.";
    public const string Pagination = "Paging details. Present only when data is a page of items.";
    public const string Query = "Database query statistics. Present only when they were collected.";
    public const string Additional = "Custom values added by metadata providers.";

    public const string PaginationMetadata = "Paging details of a page of items, written to metadata.pagination.";
    public const string Page = "Current page number (1-based by convention).";
    public const string PageSize = "Maximum number of items per page.";
    public const string TotalPages = "Total number of pages.";
    public const string TotalItems = "Total number of items across all pages.";
    public const string HasNextPage = "Whether a page exists after the current one.";
    public const string HasPreviousPage = "Whether a page exists before the current one.";

    public const string QueryMetadata = "Database query statistics collected while processing the request.";
    public const string DatabaseQueriesCount = "Number of database queries executed.";
    public const string DatabaseExecutionTimeMs = "Total time spent executing database queries, in milliseconds.";
    public const string CacheHits = "Number of queries satisfied from cache.";
    public const string CacheMisses = "Number of queries that missed the cache and ran against the database.";
    public const string ExecutedQueries = "Summaries of the executed queries, for debugging.";

    public const string ProblemCode = "Application error code, not the HTTP status.";
    public const string ProblemTraceId = "Trace identifier written by the framework's problem details writer.";
    public const string ProblemErrors = "Error messages of the failed request. A validation failure writes field name to the messages that failed instead (see HttpValidationProblemDetails).";

    public const string InternalServerError = "Internal Server Error";
    public const string NoContent = "No Content";
}
