using System.Text.Json.Serialization;

namespace FS.AspNetCore.ResponseWrapper.Models;

/// <summary>
/// Contains comprehensive metadata about API request processing, including timing information,
/// correlation data, pagination details, and performance metrics. This class provides detailed
/// insights into request handling that support monitoring, debugging, and analytics scenarios.
/// </summary>
/// <remarks>
/// ResponseMetadata serves as the central container for all non-business data related to API request
/// processing. It provides valuable information for application monitoring, performance analysis,
/// debugging, and distributed tracing. The metadata is automatically populated by the ResponseWrapper
/// system based on configuration options, allowing teams to control the level of detail included
/// in responses based on their specific needs and performance requirements.
/// 
/// The metadata structure is designed to be extensible and comprehensive, supporting various
/// scenarios from development debugging to production monitoring. Different metadata components
/// can be enabled or disabled through configuration to optimize performance and control
/// information exposure in different environments.
/// </remarks>
public class ResponseMetadata
{
    /// <summary>
    /// Gets or sets the unique identifier for this specific request.
    /// This identifier enables correlation of the response with corresponding log entries
    /// and provides a reference point for debugging and support scenarios.
    /// </summary>
    /// <value>
    /// The request's <c>HttpContext.TraceIdentifier</c>. Success and error envelopes of the same request carry the
    /// same value.
    /// </value>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RequestId { get; set; }
    
    /// <summary>
    /// Gets or sets the time ResponseWrapper started tracking the request (the same value on every envelope of the
    /// request), read from the registered <c>TimeProvider</c>.
    /// This timestamp provides timing context for the response and enables time-based
    /// analysis of API usage patterns and performance characteristics.
    /// </summary>
    /// <value>
    /// The UTC timestamp, fixed once per request. Using UTC ensures consistency
    /// across different time zones and simplifies time-based analysis and correlation.
    /// </value>
    public DateTime Timestamp { get; set; }
    
    /// <summary>
    /// Gets or sets the total time spent processing the request, measured in milliseconds.
    /// This metric provides insight into endpoint performance and helps identify
    /// slow operations that may require optimization attention.
    /// </summary>
    /// <value>
    /// Milliseconds from the moment ResponseWrapper started tracking the request (its MVC filter, endpoint filter or
    /// the exception path) until the envelope was built; serialization and network time are not included. Omitted
    /// when <c>EnableExecutionTimeTracking</c> is off.
    /// </value>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ExecutionTimeMs { get; set; }
    
    /// <summary>
    /// Gets or sets the API version the client asked for: the <c>X-API-Version</c> request header, else the
    /// <c>version</c> query parameter, else <c>ResponseWrapperOptions.DefaultApiVersion</c>. Nothing about the endpoint
    /// is read.
    /// </summary>
    /// <value>
    /// The requested version (1–64 characters of letters, digits and <c>-_.:/+=</c>; other values fall back to the
    /// default).
    /// </value>
    public string Version { get; set; } = "1.0";
    
    /// <summary>
    /// Gets or sets the correlation identifier for distributed tracing across multiple services.
    /// This identifier enables tracking of requests that span multiple microservices
    /// or system components, providing end-to-end visibility in complex architectures.
    /// </summary>
    /// <value>
    /// A correlation identifier that may span multiple services, or null if correlation
    /// tracking is disabled. This value is essential for distributed system debugging.
    /// </value>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CorrelationId { get; set; }
    
    /// <summary>
    /// Gets or sets the request path that was processed to generate this response.
    /// This information provides context about which endpoint was accessed and
    /// supports routing analysis and endpoint usage monitoring.
    /// </summary>
    /// <value>
    /// The URL path portion of the request, excluding query parameters and domain information.
    /// This enables endpoint-specific analysis and monitoring.
    /// </value>
    public string Path { get; set; } = "";
    
    /// <summary>
    /// Gets or sets the HTTP method used for this request.
    /// This information provides context about the type of operation performed
    /// and supports RESTful API analysis and monitoring.
    /// </summary>
    /// <value>
    /// The HTTP method (GET, POST, PUT, DELETE, etc.) used for the request.
    /// This information is valuable for understanding API usage patterns.
    /// </value>
    public string Method { get; set; } = "";
    
    /// <summary>
    /// Gets or sets pagination-related metadata for responses containing paginated data.
    /// This property is populated automatically when the ResponseWrapper system detects
    /// paginated results, providing comprehensive pagination context to API consumers.
    /// </summary>
    /// <value>
    /// Pagination metadata including page numbers, sizes, and navigation indicators,
    /// or null if the response does not contain paginated data.
    /// </value>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PaginationMetadata? Pagination { get; set; }
    
    /// <summary>
    /// Gets or sets database query execution statistics and performance metrics.
    /// This property provides detailed insights into database interaction patterns
    /// and performance characteristics for monitoring and optimization purposes.
    /// </summary>
    /// <value>
    /// Query execution statistics including counts, timing, and caching metrics,
    /// or null if query statistics collection is disabled or no database queries were executed.
    /// </value>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QueryMetadata? Query { get; set; }
    
    /// <summary>
    /// Gets or sets additional custom metadata that doesn't fit into other predefined categories.
    /// This property provides extensibility for application-specific metadata requirements
    /// and custom monitoring or debugging information.
    /// </summary>
    /// <value>
    /// A dictionary containing custom metadata key-value pairs, or null if no additional
    /// metadata was collected. This enables flexible extension of the metadata structure.
    /// </value>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, object>? Additional { get; set; }
}