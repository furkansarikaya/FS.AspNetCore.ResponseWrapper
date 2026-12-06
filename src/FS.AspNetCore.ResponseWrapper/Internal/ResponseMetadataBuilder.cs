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

    /// <summary>
    /// <c>metadata.additional</c>. Allocates nothing when there is nothing to add (no closure, no boxed enumerator of an
    /// empty dictionary); the dictionary itself is created by the first value.
    /// </summary>
    private ValueTask<Dictionary<string, object>?> BuildAdditionalAsync(
        HttpContext httpContext,
        IReadOnlyDictionary<string, object>? dataMetadata,
        IResponseContext? responseContext,
        IReadOnlyDictionary<string, object?>? resultMetadata)
    {
        Dictionary<string, object>? additional = null;

        AddClientDetails(httpContext, ref additional);

        if (dataMetadata is { Count: > 0 })
        {
            foreach (var (key, value) in dataMetadata)
            {
                Set(ref additional, key, value);
            }
        }

        if (responseContext is { Metadata.Count: > 0 })
        {
            foreach (var (key, value) in responseContext.Metadata)
            {
                Set(ref additional, key, value);
            }
        }

        if (resultMetadata is { Count: > 0 })
        {
            foreach (var (key, value) in resultMetadata)
            {
                Set(ref additional, key, value);
            }
        }

        return _options.MetadataProviders.Count == 0
            ? ValueTask.FromResult(additional)
            : AddProviderValuesAsync(httpContext, additional);
    }

    private async ValueTask<Dictionary<string, object>?> AddProviderValuesAsync(
        HttpContext httpContext,
        Dictionary<string, object>? additional)
    {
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
                    (additional ??= new(StringComparer.Ordinal))[$"{provider.Name}_{key}"] = value;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.MetadataProviderFailed(logger, ex, provider.Name);
            }
        }

        return additional;
    }

    private static void Set(ref Dictionary<string, object>? additional, string key, object? value) =>
        (additional ??= new(StringComparer.Ordinal))[key] = value!;

    private void AddClientDetails(HttpContext httpContext, ref Dictionary<string, object>? additional)
    {
        var request = httpContext.Request;

        if (_options.IncludeRequestSize && request.ContentLength is { } length)
        {
            Set(ref additional, "requestSizeBytes", length);
        }

        if (_options.IncludeUserAgent && request.Headers.UserAgent.ToString() is { Length: > 0 } userAgent)
        {
            Set(ref additional, "userAgent", userAgent);
        }

        if (_options.IncludeClientIp && httpContext.Connection.RemoteIpAddress is { } ip)
        {
            Set(ref additional, "clientIp", ip.ToString());
        }

        if (_options.IncludeUserName && httpContext.User.Identity?.Name is { Length: > 0 } user)
        {
            Set(ref additional, "user", user);
        }

        foreach (var header in _options.EchoedRequestHeaders)
        {
            if (request.Headers[header].ToString() is { Length: > 0 } value)
            {
                Set(ref additional, header, value);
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
            DatabaseQueriesCount = (int)ReadNumber(stats, "QueriesCount", int.MinValue, int.MaxValue),
            DatabaseExecutionTimeMs = ReadNumber(stats, "ExecutionTimeMs", long.MinValue, long.MaxValue),
            CacheHits = (int)ReadNumber(stats, "CacheHits", int.MinValue, int.MaxValue),
            CacheMisses = (int)ReadNumber(stats, "CacheMisses", int.MinValue, int.MaxValue),
            ExecutedQueries = stats.TryGetValue("ExecutedQueries", out var queries) ? queries as string[] : null,
        };
    }

    /// <summary>
    /// A statistics entry as a whole number: missing, non-numeric or NaN entries are 0, values beyond
    /// [<paramref name="min"/>, <paramref name="max"/>] are clamped. Diagnostics never fail the response.
    /// </summary>
    private static long ReadNumber(IDictionary<string, object> stats, string key, long min, long max)
    {
        if (!stats.TryGetValue(key, out var value) || value is not IConvertible number)
        {
            return 0;
        }

        try
        {
            return Math.Clamp(number.ToInt64(CultureInfo.InvariantCulture), min, max);
        }
        catch (OverflowException)
        {
            var approximate = number.ToDouble(CultureInfo.InvariantCulture);
            return double.IsNaN(approximate) ? 0 : approximate > 0 ? max : min;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException)
        {
            return 0;
        }
    }
}
