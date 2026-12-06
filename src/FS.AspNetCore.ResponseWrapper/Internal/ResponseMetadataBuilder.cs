using System.Globalization;
using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Builds <see cref="ResponseMetadata"/> for success and error envelopes alike.
/// Client details are added only when explicitly enabled in <see cref="ResponseWrapperOptions"/>.
/// </summary>
internal sealed class ResponseMetadataBuilder(
    IOptions<ResponseWrapperOptions> options,
    TimeProvider timeProvider,
    ILogger<ResponseMetadataBuilder> logger)
{
    private readonly ResponseWrapperOptions _options = options.Value;

    public RequestTracking Track(HttpContext httpContext) =>
        RequestTracking.GetOrCreate(httpContext, timeProvider, _options);

    public async ValueTask<ResponseMetadata> BuildAsync(
        HttpContext httpContext,
        IReadOnlyDictionary<string, object>? dataMetadata,
        IResponseContext? responseContext,
        IReadOnlyDictionary<string, object?>? resultMetadata,
        PaginationMetadata? pagination)
    {
        var tracking = Track(httpContext);
        var request = httpContext.Request;

        var metadata = new ResponseMetadata
        {
            RequestId = tracking.RequestId,
            Timestamp = tracking.Timestamp,
            CorrelationId = tracking.CorrelationId,
            Path = request.Path.Value ?? string.Empty,
            Method = request.Method,
            Version = ResolveApiVersion(request),
            Pagination = pagination,
        };

        if (_options.EnableExecutionTimeTracking)
        {
            metadata.ExecutionTimeMs = (long)timeProvider.GetElapsedTime(tracking.StartTimestamp).TotalMilliseconds;
        }

        if (_options.EnableQueryStatistics)
        {
            metadata.Query = ReadQueryStatistics(httpContext);
        }

        metadata.Additional = await BuildAdditionalAsync(httpContext, dataMetadata, responseContext, resultMetadata);
        return metadata;
    }

    private string ResolveApiVersion(HttpRequest request)
    {
        // Client-supplied values are echoed only when they look like a version (length and charset).
        var header = request.Headers["X-API-Version"].ToString();
        if (RequestTracking.IsValidApiVersion(header))
        {
            return header;
        }

        var query = request.Query["version"].ToString();
        return RequestTracking.IsValidApiVersion(query) ? query : _options.DefaultApiVersion;
    }

    private async ValueTask<Dictionary<string, object>?> BuildAdditionalAsync(
        HttpContext httpContext,
        IReadOnlyDictionary<string, object>? dataMetadata,
        IResponseContext? responseContext,
        IReadOnlyDictionary<string, object?>? resultMetadata)
    {
        Dictionary<string, object>? additional = null;

        void Set(string key, object? value) => (additional ??= new(StringComparer.Ordinal))[key] = value!;

        AddClientDetails(httpContext, Set);

        if (dataMetadata is not null)
        {
            foreach (var (key, value) in dataMetadata)
            {
                Set(key, value);
            }
        }

        if (responseContext is not null)
        {
            foreach (var (key, value) in responseContext.Metadata)
            {
                Set(key, value);
            }
        }

        if (resultMetadata is not null)
        {
            foreach (var (key, value) in resultMetadata)
            {
                Set(key, value);
            }
        }

        foreach (var provider in _options.MetadataProviders)
        {
            if (string.IsNullOrWhiteSpace(provider.Name))
            {
                Log.MetadataProviderWithoutName(logger, provider.GetType().Name);
                continue;
            }

            try
            {
                var values = await provider.GetMetadataAsync(httpContext);
                if (values is null)
                {
                    continue;
                }

                foreach (var (key, value) in values)
                {
                    Set($"{provider.Name}_{key}", value);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.MetadataProviderFailed(logger, ex, provider.Name);
            }
        }

        return additional;
    }

    private void AddClientDetails(HttpContext httpContext, Action<string, object?> set)
    {
        var request = httpContext.Request;

        if (_options.IncludeRequestSize && request.ContentLength is { } length)
        {
            set("requestSizeBytes", length);
        }

        if (_options.IncludeUserAgent && request.Headers.UserAgent.ToString() is { Length: > 0 } userAgent)
        {
            set("userAgent", userAgent);
        }

        if (_options.IncludeClientIp && httpContext.Connection.RemoteIpAddress is { } ip)
        {
            set("clientIp", ip.ToString());
        }

        if (_options.IncludeUserName && httpContext.User.Identity?.Name is { Length: > 0 } user)
        {
            set("user", user);
        }

        foreach (var header in _options.EchoedRequestHeaders)
        {
            if (request.Headers[header].ToString() is { Length: > 0 } value)
            {
                set(header, value);
            }
        }
    }

    private static QueryMetadata? ReadQueryStatistics(HttpContext httpContext)
    {
        if (httpContext.Items["QueryStats"] is not IDictionary<string, object> stats)
        {
            return null;
        }

        return new QueryMetadata
        {
            DatabaseQueriesCount = ToInt32(stats, "QueriesCount"),
            DatabaseExecutionTimeMs = ToInt64(stats, "ExecutionTimeMs"),
            CacheHits = ToInt32(stats, "CacheHits"),
            CacheMisses = ToInt32(stats, "CacheMisses"),
            ExecutedQueries = stats.TryGetValue("ExecutedQueries", out var queries) ? queries as string[] : null,
        };

        static int ToInt32(IDictionary<string, object> s, string key) =>
            s.TryGetValue(key, out var v) && v is IConvertible c ? c.ToInt32(CultureInfo.InvariantCulture) : 0;

        static long ToInt64(IDictionary<string, object> s, string key) =>
            s.TryGetValue(key, out var v) && v is IConvertible c ? c.ToInt64(CultureInfo.InvariantCulture) : 0;
    }
}
