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
/// Wraps Output Caching. When Output Caching serves a stored envelope of a wrapped endpoint, rewrites its request
/// metadata for the current request and refreshes the correlation id header. Misses, uncached requests and hits of
/// endpoints the wrapper does not wrap pass through untouched.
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

        // Only the wrapper writes envelopes: an unwrapped endpoint's own body is replayed as stored, even when it is
        // shaped like one (a root "success" and "metadata" of its own).
        if (!IsWrapped(context))
        {
            Log.ServedUnchanged(logger, context.TraceIdentifier);
            await WriteBodyAsync(response, body, context.RequestAborted);
            return;
        }

        var correlationId = ResolveCorrelationId(context);
        if (correlationId is not null)
        {
            response.Headers[_wrapperOptions.CorrelationIdHeaderName] = correlationId;
        }

        if (body.IsEmpty)
        {
            return;
        }

        var fresh = new FreshMetadata(
            context.TraceIdentifier,
            state.RequestTime.UtcDateTime,
            correlationId,
            (long)timeProvider.GetElapsedTime(state.StartTimestamp).TotalMilliseconds,
            _includeCacheMetadata ? new CacheInfo(storedAt.UtcDateTime, AgeSeconds(state.RequestTime, storedAt)) : null,
            ResolveApiVersion(context.Request));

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

    private bool IsWrapped(HttpContext context) =>
        context.GetEndpoint() is { } endpoint
        && ResponseWrapperEndpoints.IsWrapped(endpoint, _wrapperOptions)
        && !ResponseWrapperEndpoints.IsExcludedPath(context.Request.Path, _wrapperOptions);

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
