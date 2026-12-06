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
    /// Wraps MVC results only for controllers marked with <c>[ApiController]</c> (class or assembly level).
    /// Default: <c>true</c>.
    /// </summary>
    public bool WrapOnlyApiControllers { get; set; } = true;

    /// <summary>
    /// Path prefixes that are never wrapped, matched by whole segments and case-insensitively
    /// (<c>/health</c> matches <c>/health</c> and <c>/health/ready</c>, not <c>/healthz</c>).
    /// </summary>
    public string[] ExcludedPaths { get; set; } = [];

    /// <summary>Result types or data types that are never wrapped (assignable types match too).</summary>
    public Type[] ExcludedTypes { get; set; } = [];

    /// <summary>Value of <c>metadata.version</c> when the request carries no <c>X-API-Version</c> header. Default: <c>1.0</c>.</summary>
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

    internal sealed record PaginationMapping(
        Type ItemType,
        Func<object, object> Items,
        Func<object, PaginationMetadata> Pagination);
}
