using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Extensibility;

namespace FS.AspNetCore.ResponseWrapper.Models;

/// <summary>
/// Configures how ResponseWrapper wraps responses and which metadata it adds.
/// Configure it through <c>services.AddResponseWrapper(options => ...)</c> or
/// <c>services.Configure&lt;ResponseWrapperOptions&gt;(...)</c>; both are honored.
/// </summary>
public class ResponseWrapperOptions
{
    private readonly Dictionary<Type, PaginationMapping> _paginationMappings = [];
    private readonly Dictionary<Type, ExceptionMapping> _exceptionMappings = [];
    private readonly Dictionary<ErrorType, ErrorTypeMapping> _errorTypeMappings = new()
    {
        [ErrorType.Failure] = new(500, "INTERNAL_ERROR"),
        [ErrorType.Validation] = new(400, "VALIDATION_ERROR"),
        [ErrorType.BadRequest] = new(400, "BAD_REQUEST"),
        [ErrorType.NotFound] = new(404, "NOT_FOUND"),
        [ErrorType.Conflict] = new(409, "CONFLICT"),
        [ErrorType.Unauthorized] = new(401, "UNAUTHORIZED"),
        [ErrorType.Forbidden] = new(403, "FORBIDDEN"),
        [ErrorType.TooManyRequests] = new(429, "TOO_MANY_REQUESTS"),
        [ErrorType.Timeout] = new(408, "TIMEOUT"),
        [ErrorType.Unavailable] = new(503, "SERVICE_UNAVAILABLE"),
    };

    /// <summary>
    /// Creates options with the built-in exception mappings registered (ResponseWrapper's own exceptions and
    /// common system exceptions). Override any of them with <see cref="MapException{TException}"/>.
    /// </summary>
    public ResponseWrapperOptions() => RegisterBuiltInExceptions();

    /// <summary>Adds <c>metadata.executionTimeMs</c>. Default: <c>true</c>.</summary>
    public bool EnableExecutionTimeTracking { get; set; } = true;

    /// <summary>
    /// Adds <c>metadata.query</c> from <c>HttpContext.Items["QueryStats"]</c> when present. Default: <c>false</c>.
    /// </summary>
    public bool EnableQueryStatistics { get; set; }

    /// <summary>Moves paging values of paged results to <c>metadata.pagination</c>. Default: <c>true</c>.</summary>
    public bool EnablePaginationMetadata { get; set; } = true;

    /// <summary>
    /// Detects pages by shape when the type implements no paging interface: a type whose public properties are
    /// exactly <c>Items</c>, <c>Page</c>, <c>PageSize</c>, <c>TotalPages</c>, <c>TotalItems</c>, <c>HasNextPage</c>
    /// and <c>HasPreviousPage</c>. Types with any additional public property are never reshaped. Default: <c>true</c>.
    /// </summary>
    public bool EnableDuckTypedPagination { get; set; } = true;

    /// <summary>Adds <c>metadata.correlationId</c> and echoes it as a response header. Default: <c>true</c>.</summary>
    public bool EnableCorrelationId { get; set; } = true;

    /// <summary>Request/response header carrying the correlation id. Default: <c>X-Correlation-ID</c>.</summary>
    public string CorrelationIdHeaderName { get; set; } = "X-Correlation-ID";

    /// <summary>Wraps successful responses. Default: <c>true</c>.</summary>
    public bool WrapSuccessResponses { get; set; } = true;

    /// <summary>Wraps error responses (exceptions and 4xx/5xx results). Default: <c>true</c>.</summary>
    public bool WrapErrorResponses { get; set; } = true;

    /// <summary>
    /// Shape of error responses: the <see cref="ApiResponse{T}"/> envelope (default) or RFC 9457 ProblemDetails
    /// written through <c>IProblemDetailsService</c> (register it with <c>services.AddProblemDetails()</c> to customize).
    /// </summary>
    public ErrorResponseFormat ErrorFormat { get; set; } = ErrorResponseFormat.Envelope;

    /// <summary>
    /// Wraps MVC results only for controllers marked with <c>[ApiController]</c> (class or assembly level); <c>false</c>
    /// wraps every controller. Razor pages are never wrapped. Default: <c>true</c>.
    /// </summary>
    public bool WrapOnlyApiControllers { get; set; } = true;

    /// <summary>
    /// Path prefixes that are never wrapped, matched by whole segments and case-insensitively
    /// (<c>/health</c> matches <c>/health</c> and <c>/health/ready</c>, not <c>/healthz</c>).
    /// </summary>
    public string[] ExcludedPaths { get; set; } = [];

    /// <summary>Result types or data types that are never wrapped (assignable types match too).</summary>
    public Type[] ExcludedTypes { get; set; } = [];

    /// <summary>
    /// Value of <c>metadata.version</c> when the request carries no valid <c>X-API-Version</c> header or <c>version</c>
    /// query parameter. Default: <c>1.0</c>.
    /// </summary>
    public string DefaultApiVersion { get; set; } = "1.0";

    /// <summary>Adds the client IP address to <c>metadata.additional.clientIp</c>. Personal data; default: <c>false</c>.</summary>
    public bool IncludeClientIp { get; set; }

    /// <summary>Adds the User-Agent header to <c>metadata.additional.userAgent</c>. Default: <c>false</c>.</summary>
    public bool IncludeUserAgent { get; set; }

    /// <summary>Adds the authenticated user name to <c>metadata.additional.user</c>. Personal data; default: <c>false</c>.</summary>
    public bool IncludeUserName { get; set; }

    /// <summary>Adds the request Content-Length to <c>metadata.additional.requestSizeBytes</c>. Default: <c>false</c>.</summary>
    public bool IncludeRequestSize { get; set; }

    /// <summary>Request headers copied into <c>metadata.additional</c> under their own name. Default: none.</summary>
    public string[] EchoedRequestHeaders { get; set; } = [];

    /// <summary>Enrichers that modify the composed envelope, run in ascending <see cref="IResponseEnricher.Order"/>.</summary>
    public List<IResponseEnricher> ResponseEnrichers { get; set; } = [];

    /// <summary>Providers whose values are added to <c>metadata.additional</c> as <c>{Name}_{key}</c>.</summary>
    public List<IMetadataProvider> MetadataProviders { get; set; } = [];

    /// <summary>
    /// Adds OpenTelemetry tags to wrapped responses. On the server span (the request activity):
    /// <c>responsewrapper.success</c> on every envelope; on errors also <c>error.type</c> (exception type,
    /// <see cref="ErrorType"/> name or HTTP status code) and <c>responsewrapper.error.code</c>. On the
    /// <c>http.server.request.duration</c> metric, errors get <c>error.type</c> with bounded values only: the
    /// registered exception type, <see cref="ErrorType"/> name, status code or <c>_OTHER</c>; error codes are never
    /// metric tags. No request data is tagged. Default: <c>true</c>.
    /// </summary>
    public bool EnableTelemetryTags { get; set; } = true;

    /// <summary>Transformers that may replace the data before it is wrapped, run in list order.</summary>
    public List<IResponseTransformer> ResponseTransformers { get; set; } = [];

    internal IReadOnlyDictionary<Type, PaginationMapping> PaginationMappings => _paginationMappings;

    /// <summary>
    /// Treats <typeparamref name="TSource"/> as a page: <paramref name="items"/> becomes <c>data.items</c> and
    /// <paramref name="pagination"/> becomes <c>metadata.pagination</c>. Use it for paging types you do not own.
    /// </summary>
    public ResponseWrapperOptions MapPagination<TSource, TItem>(
        Func<TSource, IEnumerable<TItem>> items,
        Func<TSource, PaginationMetadata> pagination)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(pagination);

        _paginationMappings[typeof(TSource)] = new PaginationMapping(
            typeof(TItem),
            source => items((TSource)source),
            source => pagination((TSource)source));
        return this;
    }

    internal IReadOnlyDictionary<Type, ExceptionMapping> ExceptionMappings => _exceptionMappings;

    internal IReadOnlyDictionary<ErrorType, ErrorTypeMapping> ErrorTypeMappings => _errorTypeMappings;

    /// <summary>
    /// Maps <typeparamref name="TException"/> (and exceptions derived from it) to an HTTP status. The same
    /// registry serves the exception handler and <c>Result</c> failures. When several registered types match,
    /// the most derived one wins; registering a type again replaces its mapping (built-ins included).
    /// </summary>
    /// <param name="httpStatus">HTTP status, 400–599.</param>
    /// <param name="code">
    /// Envelope <c>statusCode</c>. <see cref="ApplicationExceptionBase.Code"/> wins when set; <c>null</c> uses the
    /// default code of the status (for example <c>NOT_FOUND</c>, or <c>HTTP_402</c>).
    /// </param>
    /// <param name="message">Client-facing message built from the exception.</param>
    /// <param name="exposeMessage">
    /// Shows <see cref="Exception.Message"/> to the client. Leave <c>false</c> for exceptions whose messages may carry
    /// internal details; the configured message for the status is used then.
    /// </param>
    /// <param name="validationErrors">Field-level errors (field → messages) written as <c>validationErrors</c>.</param>
    public ResponseWrapperOptions MapException<TException>(
        int httpStatus,
        string? code = null,
        Func<TException, string>? message = null,
        bool exposeMessage = false,
        Func<TException, IReadOnlyDictionary<string, string[]>?>? validationErrors = null)
        where TException : Exception
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(httpStatus, 400);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(httpStatus, 599);

        _exceptionMappings[typeof(TException)] = new ExceptionMapping(
            httpStatus,
            code,
            message is null ? null : (ex, _) => message((TException)ex),
            exposeMessage,
            DetailInErrors: false,
            validationErrors is null ? null : ex => validationErrors((TException)ex));
        return this;
    }

    /// <summary>Changes the HTTP status (and optionally the default code) of a <see cref="Result"/> error type.</summary>
    /// <param name="type">The error type.</param>
    /// <param name="httpStatus">HTTP status, 400–599.</param>
    /// <param name="code">Default <c>statusCode</c> when the error has no code; <c>null</c> keeps the current one.</param>
    public ResponseWrapperOptions MapErrorType(ErrorType type, int httpStatus, string? code = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(httpStatus, 400);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(httpStatus, 599);

        _errorTypeMappings[type] = new ErrorTypeMapping(httpStatus, code ?? _errorTypeMappings[type].Code);
        return this;
    }

    private void RegisterBuiltInExceptions()
    {
        // Domain exceptions: the configured message for the status, the exception message as the error detail.
        Detail<ValidationException>(400, "VALIDATION_ERROR",
            (ex, m) => ex is ValidationException { HasSummaryMessage: true } ? ex.Message : m.GetValidationErrorMessage(),
            ex => ((ValidationException)ex).Errors);
        Detail<NotFoundException>(404, "NOT_FOUND");
        Detail<ConflictException>(409, "CONFLICT");
        Detail<UnauthorizedException>(401, "UNAUTHORIZED");
        Detail<ForbiddenAccessException>(403, "FORBIDDEN");
        Detail<BusinessException>(400, "BUSINESS_RULE_VIOLATION", (_, m) => m.GetBusinessRuleViolationMessage());
        Detail<Exceptions.TimeoutException>(408, "TIMEOUT");
        Detail<TooManyRequestsException>(429, "TOO_MANY_REQUESTS");
        Detail<ServiceUnavailableException>(503, "SERVICE_UNAVAILABLE");

        // Exceptions whose message is the client-facing message.
        MapException<BadRequestException>(400, "BAD_REQUEST", exposeMessage: true);
        _exceptionMappings[typeof(CustomHttpStatusException)] = new ExceptionMapping(
            500, null, null, ExposeMessage: true, DetailInErrors: false, ValidationErrors: null,
            StatusOf: ex => ((CustomHttpStatusException)ex).HttpStatusCode);

        // The server's own verdict on a bad request (body over MaxRequestBodySize: 413, malformed request, minimal API
        // binding failure with ThrowOnBadRequest): a client error with the status it carries, never a 500. Its message
        // names parameters and limits, so it is not shown.
        _exceptionMappings[typeof(Microsoft.AspNetCore.Http.BadHttpRequestException)] = new ExceptionMapping(
            400, null, null, ExposeMessage: false, DetailInErrors: false, ValidationErrors: null,
            StatusOf: ex => ((Microsoft.AspNetCore.Http.BadHttpRequestException)ex).StatusCode is >= 400 and <= 499 and var status
                ? status
                : 400);

        // System exceptions: messages may carry paths, hosts or SQL, so they are never shown.
        MapException<UnauthorizedAccessException>(401, "UNAUTHORIZED");
        MapException<ArgumentException>(500, "INVALID_ARGUMENT");
        MapException<InvalidOperationException>(500, "INVALID_OPERATION");
        MapException<NotSupportedException>(500, "NOT_SUPPORTED");
        MapException<System.TimeoutException>(500, "TIMEOUT");
        _exceptionMappings[typeof(ApplicationException)] = new ExceptionMapping(
            500, "APPLICATION_ERROR", (_, m) => m.GetApplicationErrorMessage(), ExposeMessage: false, DetailInErrors: false, ValidationErrors: null);

        void Detail<TException>(
            int status,
            string code,
            Func<Exception, ErrorMessageConfiguration, string>? message = null,
            Func<Exception, IReadOnlyDictionary<string, string[]>?>? validationErrors = null)
            where TException : Exception =>
            _exceptionMappings[typeof(TException)] =
                new ExceptionMapping(status, code, message, ExposeMessage: false, DetailInErrors: true, validationErrors);
    }

    /// <summary>How an exception type becomes an error response.</summary>
    /// <param name="HttpStatus">Status when <paramref name="StatusOf"/> is not set.</param>
    /// <param name="Code">Default code; the exception's own code wins.</param>
    /// <param name="Message">Message factory; <c>null</c> uses the configured message for the status.</param>
    /// <param name="ExposeMessage">The exception message is the message and the error entry.</param>
    /// <param name="DetailInErrors">The exception message is the error entry; the message stays generic.</param>
    /// <param name="ValidationErrors">Field-level errors of the exception.</param>
    /// <param name="StatusOf">Status taken from the exception itself.</param>
    internal sealed record ExceptionMapping(
        int HttpStatus,
        string? Code,
        Func<Exception, ErrorMessageConfiguration, string>? Message,
        bool ExposeMessage,
        bool DetailInErrors,
        Func<Exception, IReadOnlyDictionary<string, string[]>?>? ValidationErrors,
        Func<Exception, int>? StatusOf = null);

    internal sealed record ErrorTypeMapping(int HttpStatus, string Code);

    internal sealed record PaginationMapping(
        Type ItemType,
        Func<object, object> Items,
        Func<object, PaginationMetadata> Pagination);
}
