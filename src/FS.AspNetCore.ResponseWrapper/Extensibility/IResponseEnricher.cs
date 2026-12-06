using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;

namespace FS.AspNetCore.ResponseWrapper.Extensibility;

/// <summary>
/// Defines a contract for enriching API responses after they have been wrapped.
/// Applications implement this interface to add custom metadata, headers, or perform
/// additional processing on wrapped responses.
/// </summary>
/// <remarks>
/// <para>
/// The IResponseEnricher interface provides an extensibility point in the ResponseWrapper
/// pipeline, allowing applications to enhance responses after the core wrapping logic has
/// completed but before the response is sent to the client. Enrichers are registered with
/// <c>options.ResponseEnrichers.Add(...)</c> and run for success envelopes only; error envelopes are not enriched.
/// </para>
///
/// <para><strong>Execution Order:</strong></para>
/// <para>
/// Enrichers run in ascending <see cref="Order"/>; enrichers with the same order run in
/// registration order. No ranges are reserved: the core package and the add-on packages
/// register no enrichers of their own.
/// </para>
///
/// <para><strong>Common Use Cases:</strong></para>
/// <list type="bullet">
/// <item><description>Adding HTTP headers (ETag, Cache-Control, X-Custom-Headers)</description></item>
/// <item><description>Recording telemetry data (spans, metrics, traces)</description></item>
/// <item><description>Augmenting response metadata with custom information</description></item>
/// <item><description>Performing logging or auditing of responses</description></item>
/// <item><description>Triggering side effects based on response content</description></item>
/// </list>
///
/// <para><strong>Thread Safety:</strong></para>
/// <para>
/// Implementations must be thread-safe as enrichers are registered as singletons and
/// may be invoked concurrently for multiple requests.
/// </para>
///
/// <para><strong>Performance Considerations:</strong></para>
/// <para>
/// Enrichers are awaited one after another in the response pipeline, so a slow enricher
/// delays every response. Keep them fast; offload heavy work.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// public class CustomHeaderEnricher : IResponseEnricher
/// {
///     public int Order => 0; // lower values run first
///
///     public Task EnrichAsync&lt;T&gt;(ApiResponse&lt;T&gt; response, HttpContext context)
///     {
///         // Add custom header
///         context.Response.Headers["X-Api-Version"] = "2.0";
///
///         // Add custom metadata
///         response.Metadata.Additional ??= new Dictionary&lt;string, object&gt;();
///         response.Metadata.Additional["apiVersion"] = "2.0";
///
///         return Task.CompletedTask;
///     }
/// }
///
/// // Register in Startup/Program.cs
/// services.AddResponseWrapper(options =>
/// {
///     options.ResponseEnrichers.Add(new CustomHeaderEnricher());
/// });
/// </code>
/// </example>
public interface IResponseEnricher
{
    /// <summary>
    /// Gets the execution order for this enricher. Lower values execute first.
    /// </summary>
    /// <value>
    /// An integer representing the execution priority. Enrichers with the same value run in
    /// registration order; no ranges are reserved.
    /// </value>
    int Order { get; }

    /// <summary>
    /// Enriches the wrapped API response with additional data, headers, or side effects.
    /// </summary>
    /// <typeparam name="T">The type of data contained in the API response.</typeparam>
    /// <param name="response">
    /// The wrapped API response that can be enriched with additional metadata.
    /// Enrichers can modify the <see cref="ApiResponse{T}.Metadata"/> property to add
    /// custom metadata that will be included in the final JSON response.
    /// </param>
    /// <param name="context">
    /// The HTTP context for the current request. Use this to:
    /// <list type="bullet">
    /// <item><description>Add response headers via <c>context.Response.Headers</c></description></item>
    /// <item><description>Access request information via <c>context.Request</c></description></item>
    /// <item><description>Retrieve endpoint metadata via <c>context.GetEndpoint()</c></description></item>
    /// <item><description>Access request services via <c>context.RequestServices</c></description></item>
    /// </list>
    /// </param>
    /// <returns>
    /// A task representing the asynchronous enrichment operation. Most enrichers
    /// can return <see cref="Task.CompletedTask"/> for synchronous operations.
    /// </returns>
    /// <remarks>
    /// <para><strong>Best Practices:</strong></para>
    /// <list type="bullet">
    /// <item><description>
    /// Keep enrichment logic fast and lightweight. The enricher executes in the
    /// critical response path and will delay the response if it runs slowly.
    /// </description></item>
    /// <item><description>
    /// Use <c>response.Metadata.Additional</c> for custom metadata rather than
    /// modifying the response data directly.
    /// </description></item>
    /// <item><description>
    /// For conditional enrichment, check endpoint metadata or request properties
    /// to determine if enrichment is needed.
    /// </description></item>
    /// <item><description>
    /// Avoid modifying <c>response.Data</c> or <c>response.Success</c> as these
    /// should be controlled by the core ResponseWrapper logic.
    /// </description></item>
    /// </list>
    ///
    /// <para><strong>Error Handling:</strong></para>
    /// <para>
    /// If an enricher throws, the exception is logged and the enricher is skipped: the response is
    /// sent without its changes. An enricher whose <see cref="IsCritical"/> is <c>true</c> fails the
    /// request instead. <see cref="OperationCanceledException"/> always propagates.
    /// </para>
    /// </remarks>
    Task EnrichAsync<T>(ApiResponse<T> response, HttpContext context);

    /// <summary>
    /// Whether a failure of this enricher must fail the request instead of being logged and skipped.
    /// Return <c>true</c> for enrichers that protect data (for example masking), so a failure can never
    /// send unprotected data to the client. Default: <c>false</c>.
    /// </summary>
    bool IsCritical => false;
}
