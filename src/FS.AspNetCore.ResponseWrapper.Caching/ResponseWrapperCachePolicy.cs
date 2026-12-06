using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FS.AspNetCore.ResponseWrapper.Caching.Internal;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace FS.AspNetCore.ResponseWrapper.Caching;

/// <summary>
/// Output Caching policy for ResponseWrapper envelopes. It decides on its own (with or without Output Caching's default
/// policy in front of it) what may be cached:
/// <list type="bullet">
/// <item>only <c>GET</c>/<c>HEAD</c> requests, varied by every query key and by the client details the core copies
/// into <c>metadata.additional</c> (user agent, client IP, request size, echoed headers) when they are enabled;</item>
/// <item>no request with an <c>Authorization</c> header or an authenticated user, unless
/// <see cref="ResponseWrapperCachePolicyOptions.VaryByUser"/> caches them per user;</item>
/// <item>only <c>200</c> responses without <c>Set-Cookie</c> and without <c>Cache-Control: no-store</c>/<c>private</c>
/// (request <c>no-store</c> also prevents storing), and never a <c>success: false</c> envelope.</item>
/// </list>
/// Requires <c>app.UseResponseWrapperCaching()</c>; under a bare <c>app.UseOutputCache()</c> it logs an error and disables
/// caching, because a hit would replay the stored request metadata.
/// </summary>
public sealed class ResponseWrapperCachePolicy : IOutputCachePolicy
{
    private const string UserVaryKey = "FS.ResponseWrapper.User";
    private const string ClientIpVaryKey = "FS.ResponseWrapper.ClientIp";

    private readonly ResponseWrapperCachePolicyOptions _options;
    private int _missingMiddlewareReported;

    /// <summary>Creates the policy with default settings.</summary>
    [ActivatorUtilitiesConstructor]
    public ResponseWrapperCachePolicy()
        : this(new ResponseWrapperCachePolicyOptions())
    {
    }

    /// <summary>Creates the policy from a snapshot of <paramref name="options"/>; later changes to it are not seen.</summary>
    /// <param name="options">Policy settings.</param>
    public ResponseWrapperCachePolicy(ResponseWrapperCachePolicyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Clone();
    }

    ValueTask IOutputCachePolicy.CacheRequestAsync(OutputCacheContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.HttpContext;
        if (httpContext.Features.Get<CacheRequestState>() is not { } state)
        {
            ReportMissingMiddleware(httpContext);
            context.AllowCacheLookup = false;
            context.AllowCacheStorage = false;
            return ValueTask.CompletedTask;
        }

        context.EnableOutputCaching = true;
        context.AllowLocking = true;
        if (_options.Expiration is { } expiration)
        {
            context.ResponseExpirationTimeSpan = expiration;
        }

        context.Tags.UnionWith(_options.Tags);
        if (StringValues.IsNullOrEmpty(context.CacheVaryByRules.QueryKeys))
        {
            context.CacheVaryByRules.QueryKeys = "*";
        }

        var allowed = IsCacheable(httpContext, out var userKey);
        context.AllowCacheLookup = allowed;
        context.AllowCacheStorage = allowed;
        if (!allowed || state.IsAttached)
        {
            return ValueTask.CompletedTask;
        }

        if (userKey is not null)
        {
            context.CacheVaryByRules.VaryByValues[UserVaryKey] = userKey;
        }

        VaryByClientDetails(context, state.ClientDetails);

        state.Attach(context, wasAuthenticated: userKey is not null);

        var headers = httpContext.Response.Headers;
        headers[CacheRequestState.StoredAtHeader] = state.RequestTime.ToString("O", CultureInfo.InvariantCulture);
        if (_options.EnableETag && StringValues.IsNullOrEmpty(headers.ETag))
        {
            headers.ETag = $"W/\"{RandomNumberGenerator.GetHexString(32, lowercase: true)}\"";
            state.ETagAdded = true;
        }

        return ValueTask.CompletedTask;
    }

    ValueTask IOutputCachePolicy.ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellationToken)
    {
        if (GetAttachedState(context) is { } state)
        {
            state.MarkHit();

            // Output Caching copies the stored headers next; values issued for this request must not survive
            // when the stored entry has none.
            var headers = context.HttpContext.Response.Headers;
            headers.Remove(CacheRequestState.StoredAtHeader);
            if (state.ETagAdded)
            {
                headers.Remove(HeaderNames.ETag);
            }
        }

        return ValueTask.CompletedTask;
    }

    ValueTask IOutputCachePolicy.ServeResponseAsync(OutputCacheContext context, CancellationToken cancellationToken)
    {
        if (GetAttachedState(context) is { } state && context.AllowCacheStorage && !MayStore(state))
        {
            context.AllowCacheStorage = false;
        }

        return ValueTask.CompletedTask;
    }

    private static CacheRequestState? GetAttachedState(OutputCacheContext context) =>
        context.HttpContext.Features.Get<CacheRequestState>() is { } state && ReferenceEquals(state.CacheContext, context)
            ? state
            : null;

    private static bool MayStore(CacheRequestState state)
    {
        var httpContext = state.HttpContext;
        var response = httpContext.Response;

        return response.StatusCode == StatusCodes.Status200OK
            && StringValues.IsNullOrEmpty(response.Headers.SetCookie)
            && !HeaderUtilities.ContainsCacheDirective(response.Headers.CacheControl, CacheControlHeaderValue.NoStoreString)
            && !HeaderUtilities.ContainsCacheDirective(response.Headers.CacheControl, CacheControlHeaderValue.PrivateString)
            && !HeaderUtilities.ContainsCacheDirective(httpContext.Request.Headers.CacheControl, CacheControlHeaderValue.NoStoreString)
            && (state.WasAuthenticated || !IsAuthenticated(httpContext.User))
            && !state.IsFailureEnvelope;
    }

    private bool IsCacheable(HttpContext httpContext, out string? userKey)
    {
        userKey = null;
        var request = httpContext.Request;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            return false;
        }

        var authenticated = IsAuthenticated(httpContext.User);
        if (!authenticated && StringValues.IsNullOrEmpty(request.Headers.Authorization))
        {
            return true;
        }

        if (!_options.VaryByUser || !authenticated || ResolveUserId(httpContext.User) is not { } userId)
        {
            return false;
        }

        // The key reaches the cache store (Redis keys, logs): store a hash, not the user id.
        userKey = Hash(userId);
        return true;
    }

    /// <summary>
    /// Client details the core copies into <c>metadata.additional</c> (user agent, echoed headers, client IP) are part of
    /// the stored body and are not refreshed on a hit, so they vary the key: a client never sees another client's values.
    /// </summary>
    private static void VaryByClientDetails(OutputCacheContext context, ClientDetailsVary details)
    {
        var rules = context.CacheVaryByRules;
        if (details.Headers.Length > 0)
        {
            rules.HeaderNames = StringValues.Concat(rules.HeaderNames, details.Headers);
        }

        if (details.ClientIp)
        {
            // Hashed like the user key: the IP address must not reach the cache store.
            var ip = context.HttpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
            rules.VaryByValues[ClientIpVaryKey] = Hash(ip);
        }
    }

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static bool IsAuthenticated(ClaimsPrincipal user) => user.Identities.Any(static i => i.IsAuthenticated);

    private static string? ResolveUserId(ClaimsPrincipal user) =>
        NonEmpty(user.FindFirst(ClaimTypes.NameIdentifier)?.Value)
        ?? NonEmpty(user.FindFirst("sub")?.Value)
        ?? NonEmpty(user.Identity?.Name);

    private static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private void ReportMissingMiddleware(HttpContext httpContext)
    {
        if (Interlocked.Exchange(ref _missingMiddlewareReported, 1) == 0)
        {
            var logger = httpContext.RequestServices.GetRequiredService<ILogger<ResponseWrapperCachePolicy>>();
            Log.MiddlewareMissing(logger);
        }
    }
}
