using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace FS.AspNetCore.ResponseWrapper.Caching.Internal;

/// <summary>
/// Wraps Output Caching. When Output Caching serves a stored envelope the core wrote (recorded through
/// <see cref="Context.IResponseEnvelopeFeature"/> when the entry was stored), rewrites its request metadata for the current
/// request and refreshes the correlation id header. Misses, uncached requests and hits of any other body (endpoints the
/// wrapper does not wrap, excluded paths and types) pass through untouched.
/// </summary>
internal sealed class ResponseWrapperCachingMiddleware(
    RequestDelegate next,
    TimeProvider timeProvider,
    IOptions<ResponseWrapperCachingOptions> cachingOptions,
    IOptions<ResponseWrapperOptions> wrapperOptions,
    ILogger<ResponseWrapperCachingMiddleware> logger)
{
    private const int MaxCorrelationIdLength = 128;
    private const int MaxApiVersionLength = 64;

    // Same rules as the core RequestTracking, so a hit reports the id a miss would have reported.
    private static readonly SearchValues<char> CorrelationIdChars =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_.:/+=");

    private readonly bool _includeCacheMetadata = cachingOptions.Value.IncludeCacheMetadata;
    private readonly ResponseWrapperOptions _wrapperOptions = wrapperOptions.Value;
    private readonly ClientDetailsVary _clientDetails = ClientDetailsVary.From(wrapperOptions.Value);

    public async Task InvokeAsync(HttpContext context)
    {
        var state = new CacheRequestState(context, timeProvider.GetUtcNow(), timeProvider.GetTimestamp(), _clientDetails);
        context.Features.Set(state);

        try
        {
            await next(context);
        }
        finally
        {
            state.Detach();
            context.Features.Set<CacheRequestState>(null);
        }

        if (state.IsHit)
        {
            await WriteHitAsync(context, state);
        }
    }

    private async Task WriteHitAsync(HttpContext context, CacheRequestState state)
    {
        var response = context.Response;
        var storedAt = ReadStoredAt(response, state.RequestTime);
        var body = await state.BodyFeature!.GetCapturedBodyAsync();

        var isEnvelope = ReadEnvelopeMarker(response);
        var correlationId = isEnvelope || CarriesCorrelationId(context) ? ResolveCorrelationId(context) : null;
        if (correlationId is not null)
        {
            response.Headers[_wrapperOptions.CorrelationIdHeaderName] = correlationId;
        }

        // Only envelopes the core wrote are rewritten: any other body is replayed as stored, even when it is shaped like
        // one (a root "success" and "metadata" of its own), such as an ExcludedTypes value of a wrapped endpoint.
        if (!isEnvelope)
        {
            Log.ServedUnchanged(logger, context.TraceIdentifier);
            await WriteBodyAsync(response, body, context.RequestAborted);
            return;
        }

        var fresh = new FreshMetadata(
            context.TraceIdentifier,
            state.RequestTime.UtcDateTime,
            correlationId,
            (long)timeProvider.GetElapsedTime(state.StartTimestamp).TotalMilliseconds,
            _includeCacheMetadata ? new CacheInfo(storedAt.UtcDateTime, AgeSeconds(state.RequestTime, storedAt)) : null,
            ResolveApiVersion(context.Request),
            context.Request.Path.Value ?? string.Empty); // The cache key ignores path casing; the core reports the request's.

        if (CacheRequestState.IsJson(response.ContentType) && CachedEnvelopeRewriter.TryRewrite(body.Span, fresh, out var rewritten))
        {
            body = rewritten;
            Log.ServedFromCache(logger, context.TraceIdentifier, storedAt.UtcDateTime);
        }
        else
        {
            Log.ServedUnchanged(logger, context.TraceIdentifier);
        }

        await WriteBodyAsync(response, body, context.RequestAborted);
    }

    /// <summary>
    /// The core sends the correlation id header with every response it tracks, wrapped or not (an excluded type of a
    /// wrapped endpoint): a replayed one belongs to the request that stored the entry. A <c>304</c> replays no such
    /// header; it gets one when the endpoint is wrapped, as its full response would.
    /// </summary>
    private bool CarriesCorrelationId(HttpContext context) =>
        context.Response.Headers.ContainsKey(_wrapperOptions.CorrelationIdHeaderName)
        || (context.Response.StatusCode == StatusCodes.Status304NotModified
            && context.GetEndpoint() is { } endpoint
            && ResponseWrapperEndpoints.IsWrapped(endpoint, _wrapperOptions)
            && !ResponseWrapperEndpoints.IsExcludedPath(context.Request.Path, _wrapperOptions));

    /// <summary>Whether the stored entry is an envelope the core wrote; removes the internal marker header.</summary>
    internal static bool ReadEnvelopeMarker(HttpResponse response)
    {
        var isEnvelope = response.Headers.ContainsKey(CacheRequestState.EnvelopeHeader);
        response.Headers.Remove(CacheRequestState.EnvelopeHeader);
        return isEnvelope;
    }

    private static async Task WriteBodyAsync(HttpResponse response, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        if (body.IsEmpty)
        {
            return;
        }

        response.ContentLength = body.Length;
        await response.Body.WriteAsync(body, cancellationToken);
    }

    /// <summary>
    /// Store time carried by the cached entry. Falls back to Output Caching's <c>Age</c> header (system clock) for
    /// entries stored without it.
    /// </summary>
    internal static DateTimeOffset ReadStoredAt(HttpResponse response, DateTimeOffset now)
    {
        var header = response.Headers[CacheRequestState.StoredAtHeader].ToString();
        response.Headers.Remove(CacheRequestState.StoredAtHeader);

        if (DateTimeOffset.TryParseExact(header, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var storedAt))
        {
            return storedAt;
        }

        return HeaderUtilities.TryParseNonNegativeInt64(response.Headers.Age.ToString(), out var age)
            ? now.AddSeconds(-age)
            : now;
    }

    private static long AgeSeconds(DateTimeOffset now, DateTimeOffset storedAt) =>
        Math.Max(0, (long)(now - storedAt).TotalSeconds);

    private string? ResolveCorrelationId(HttpContext context)
    {
        if (!_wrapperOptions.EnableCorrelationId)
        {
            return null;
        }

        var incoming = context.Request.Headers[_wrapperOptions.CorrelationIdHeaderName].ToString();
        if (IsSafe(incoming, MaxCorrelationIdLength))
        {
            return incoming;
        }

        return Activity.Current?.TraceId.ToHexString() ?? context.TraceIdentifier;
    }

    /// <summary>The <c>metadata.version</c> the core would report for this request.</summary>
    private string ResolveApiVersion(HttpRequest request)
    {
        var header = request.Headers["X-API-Version"].ToString();
        if (IsSafe(header, MaxApiVersionLength))
        {
            return header;
        }

        var query = request.Query["version"].ToString();
        return IsSafe(query, MaxApiVersionLength) ? query : _wrapperOptions.DefaultApiVersion;
    }

    private static bool IsSafe(string value, int maxLength) =>
        value.Length > 0 && value.Length <= maxLength && !value.AsSpan().ContainsAnyExcept(CorrelationIdChars);
}
