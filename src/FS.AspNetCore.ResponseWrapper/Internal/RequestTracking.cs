using System.Buffers;
using System.Diagnostics;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Per-request identity and timing shared by every ResponseWrapper component in the request,
/// so success and error envelopes report the same request id, timestamp and start time.
/// </summary>
internal sealed class RequestTracking
{
    private const int MaxCorrelationIdLength = 128;
    private const int MaxApiVersionLength = 64;

    private static readonly SearchValues<char> CorrelationIdChars =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_.:/+=");

    private RequestTracking(string requestId, DateTime timestamp, long startTimestamp, string? correlationId)
    {
        RequestId = requestId;
        Timestamp = timestamp;
        StartTimestamp = startTimestamp;
        CorrelationId = correlationId;
    }

    public string RequestId { get; }

    public DateTime Timestamp { get; }

    public long StartTimestamp { get; }

    public string? CorrelationId { get; }

    /// <summary>
    /// Returns the tracking data of <paramref name="httpContext"/>, creating it on first use.
    /// The earliest caller (exception handling middleware when installed) defines the start time.
    /// </summary>
    public static RequestTracking GetOrCreate(HttpContext httpContext, TimeProvider timeProvider, ResponseWrapperOptions options)
    {
        if (httpContext.Features.Get<RequestTracking>() is { } existing)
        {
            return existing;
        }

        var correlationId = options.EnableCorrelationId ? ResolveCorrelationId(httpContext, options.CorrelationIdHeaderName) : null;
        var tracking = new RequestTracking(
            httpContext.TraceIdentifier,
            timeProvider.GetUtcNow().UtcDateTime,
            timeProvider.GetTimestamp(),
            correlationId);

        httpContext.Features.Set(tracking);

        if (correlationId is not null && !httpContext.Response.HasStarted)
        {
            httpContext.Response.Headers[options.CorrelationIdHeaderName] = correlationId;
        }

        return tracking;
    }

    private static string ResolveCorrelationId(HttpContext httpContext, string headerName)
    {
        var incoming = httpContext.Request.Headers[headerName].ToString();
        if (IsValidCorrelationId(incoming))
        {
            return incoming;
        }

        return Activity.Current?.TraceId.ToHexString() ?? httpContext.TraceIdentifier;
    }

    internal static bool IsValidCorrelationId(string value) =>
        value.Length is > 0 and <= MaxCorrelationIdLength && !value.AsSpan().ContainsAnyExcept(CorrelationIdChars);

    /// <summary>
    /// Whether a client-supplied API version (<c>X-API-Version</c>, <c>?version=</c>) may be echoed in
    /// <c>metadata.version</c>: same charset as a correlation id, at most <see cref="MaxApiVersionLength"/> characters.
    /// </summary>
    internal static bool IsValidApiVersion(string value) =>
        value.Length is > 0 and <= MaxApiVersionLength && !value.AsSpan().ContainsAnyExcept(CorrelationIdChars);
}
