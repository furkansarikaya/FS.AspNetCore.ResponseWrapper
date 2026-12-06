using System.Net.Mime;
using FS.AspNetCore.ResponseWrapper.Context;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace FS.AspNetCore.ResponseWrapper.Caching.Internal;

/// <summary>
/// Per-request state shared by <see cref="ResponseWrapperCachingMiddleware"/> (outside Output Caching) and
/// <see cref="ResponseWrapperCachePolicy"/> (inside it). Stored as an <c>HttpContext</c> feature; its presence tells the
/// policy that the middleware wraps Output Caching. While attached it is also the request's
/// <see cref="IResponseEnvelopeFeature"/>, so the core's answer is recorded in the stored entry.
/// </summary>
internal sealed class CacheRequestState(
    HttpContext httpContext,
    DateTimeOffset requestTime,
    long startTimestamp,
    ClientDetailsVary? clientDetails = null) : IResponseEnvelopeFeature
{
    /// <summary>
    /// Carries the store time of an entry from the miss that stored it to the hits that replay it. Set before the
    /// endpoint runs, so it is part of the header snapshot Output Caching takes; removed before any response is sent.
    /// </summary>
    internal const string StoredAtHeader = "X-ResponseWrapper-Stored-At";

    /// <summary>
    /// Marks a stored entry whose body is an envelope the core wrote (<see cref="IResponseEnvelopeFeature"/>); only those
    /// are rewritten on a hit. Set before the body is written, so it is part of the header snapshot; removed before any
    /// response is sent.
    /// </summary>
    internal const string EnvelopeHeader = "X-ResponseWrapper-Envelope";

    private readonly EnvelopeFailureSniffer _sniffer = new();
    private bool _sniffing;
    private bool _isEnvelope;
    private IResponseEnvelopeFeature? _priorEnvelopeFeature;

    public HttpContext HttpContext { get; } = httpContext;

    /// <summary>Start of the request on the application's <see cref="TimeProvider"/>.</summary>
    public DateTimeOffset RequestTime { get; } = requestTime;

    public long StartTimestamp { get; } = startTimestamp;

    /// <summary>Request values the core copies into <c>metadata.additional</c>; the cache key varies on them.</summary>
    public ClientDetailsVary ClientDetails { get; } = clientDetails ?? ClientDetailsVary.None;

    /// <summary>The Output Caching context, once a ResponseWrapper policy allowed caching for the request.</summary>
    public OutputCacheContext? CacheContext { get; private set; }

    public CacheResponseBodyFeature? BodyFeature { get; private set; }

    /// <summary>Output Caching is serving a stored entry: the body is captured for rewriting.</summary>
    public bool IsHit { get; private set; }

    /// <summary>The user was authenticated when caching was decided.</summary>
    public bool WasAuthenticated { get; private set; }

    /// <summary>The response is a <c>success: false</c> envelope.</summary>
    public bool IsFailureEnvelope => _sniffer.IsFailure;

    /// <summary>
    /// The weak <c>ETag</c> the policy issued for the entry this request may store, when the application set none.
    /// </summary>
    public string? IssuedETag { get; set; }

    /// <summary>
    /// The response is an envelope a hit could not refresh: the core wrote it, but the stored bytes are not UTF-8 JSON
    /// (an XML output formatter picked through <c>Accept</c>, or response compression placed inside caching). Stored, it
    /// would replay the request id, timestamp and correlation id of the request that filled the cache.
    /// </summary>
    public bool IsEnvelopeNotRewritable =>
        _isEnvelope && (!IsJson(HttpContext.Response.ContentType) || IsEncoded(HttpContext.Response.Headers.ContentEncoding));

    public bool IsAttached => CacheContext is not null;

    /// <summary>Takes over the response body so a hit can be rewritten and a miss inspected before it is stored.</summary>
    public void Attach(OutputCacheContext context, bool wasAuthenticated)
    {
        CacheContext = context;
        WasAuthenticated = wasAuthenticated;

        var features = HttpContext.Features;
        BodyFeature = new CacheResponseBodyFeature(features.GetRequiredFeature<IHttpResponseBodyFeature>(), this);
        features.Set<IHttpResponseBodyFeature>(BodyFeature);
        _priorEnvelopeFeature = features.Get<IResponseEnvelopeFeature>();
        features.Set<IResponseEnvelopeFeature>(this);
        HttpContext.Response.OnStarting(static state => ((CacheRequestState)state).OnResponseStarting(), this);
    }

    /// <summary>Restores the response body taken over by <see cref="Attach"/>.</summary>
    public IHttpResponseBodyFeature? Detach()
    {
        if (BodyFeature is not { } feature)
        {
            return null;
        }

        HttpContext.Features.Set(feature.Inner);
        HttpContext.Features.Set(_priorEnvelopeFeature);
        return feature.Inner;
    }

    /// <summary>Set by the core before it writes the body; recorded in <see cref="EnvelopeHeader"/>.</summary>
    bool IResponseEnvelopeFeature.IsEnvelope
    {
        get => _isEnvelope;
        set
        {
            _isEnvelope = value;
            _priorEnvelopeFeature?.IsEnvelope = value;

            var response = HttpContext.Response;
            if (response.HasStarted)
            {
                return;
            }

            if (value)
            {
                response.Headers[EnvelopeHeader] = "1";
            }
            else
            {
                response.Headers.Remove(EnvelopeHeader);
            }
        }
    }

    public void MarkHit() => IsHit = true;

    /// <summary>Inspects body bytes written on a miss; a <c>success: false</c> envelope is not stored.</summary>
    public void Observe(ReadOnlySpan<byte> bytes)
    {
        if (CacheContext is not { AllowCacheStorage: true } context || _sniffer.IsComplete)
        {
            return;
        }

        if (!_sniffing)
        {
            _sniffing = true;
            if (!IsJson(HttpContext.Response.ContentType))
            {
                _sniffer.Abandon();
                return;
            }
        }

        _sniffer.Feed(bytes);
        if (_sniffer.IsFailure)
        {
            context.AllowCacheStorage = false;
        }
    }

    private Task OnResponseStarting()
    {
        var response = HttpContext.Response;
        response.Headers.Remove(StoredAtHeader);
        response.Headers.Remove(EnvelopeHeader);
        // The issued ETag names a stored entry: a response that is not stored (an error, Set-Cookie, no-store, a failure
        // envelope) must not carry it. Output Caching asks the policy only after the body is written, so the same rules
        // are applied here, when the headers are final.
        if (!IsHit && !(CacheContext is { AllowCacheStorage: true } && MayStore()))
        {
            RemoveIssuedETag();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Whether the response may be stored: a <c>200</c> with no <c>Set-Cookie</c>, no <c>no-store</c> / <c>private</c>
    /// directive, no user who signed in during the request, no <c>success: false</c> envelope and no envelope a hit could
    /// not refresh.
    /// </summary>
    public bool MayStore()
    {
        var response = HttpContext.Response;

        return response.StatusCode == StatusCodes.Status200OK
            && StringValues.IsNullOrEmpty(response.Headers.SetCookie)
            && !HeaderUtilities.ContainsCacheDirective(response.Headers.CacheControl, CacheControlHeaderValue.NoStoreString)
            && !HeaderUtilities.ContainsCacheDirective(response.Headers.CacheControl, CacheControlHeaderValue.PrivateString)
            && !HeaderUtilities.ContainsCacheDirective(HttpContext.Request.Headers.CacheControl, CacheControlHeaderValue.NoStoreString)
            && (WasAuthenticated || !ResponseWrapperCachePolicy.IsAuthenticated(HttpContext.User))
            && !IsFailureEnvelope
            && !IsEnvelopeNotRewritable;
    }

    /// <summary>Removes the issued <c>ETag</c>, unless the application has replaced it with its own.</summary>
    public void RemoveIssuedETag()
    {
        var headers = HttpContext.Response.Headers;
        if (IssuedETag is not null && headers.ETag == IssuedETag)
        {
            headers.Remove(HeaderNames.ETag);
        }
    }

    private static bool IsEncoded(StringValues contentEncoding)
    {
        foreach (var coding in contentEncoding)
        {
            if (!string.IsNullOrWhiteSpace(coding) && !coding.Trim().Equals("identity", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>UTF-8 JSON: <c>application/json</c> or a <c>+json</c> media type without a non-UTF-8 charset.</summary>
    internal static bool IsJson(string? contentType)
    {
        if (!MediaTypeHeaderValue.TryParse(contentType, out var mediaType))
        {
            return false;
        }

        var isJson = mediaType.MediaType.Equals(MediaTypeNames.Application.Json, StringComparison.OrdinalIgnoreCase)
            || mediaType.Suffix.Equals("json", StringComparison.OrdinalIgnoreCase);
        return isJson && (!mediaType.Charset.HasValue || mediaType.Charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase));
    }
}
