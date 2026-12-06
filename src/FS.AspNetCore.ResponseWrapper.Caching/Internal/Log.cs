using Microsoft.Extensions.Logging;

namespace FS.AspNetCore.ResponseWrapper.Caching.Internal;

/// <summary>Source-generated log messages. Event ids: 40xx cache hits, 41xx configuration errors.</summary>
internal static partial class Log
{
    [LoggerMessage(4001, LogLevel.Debug, "Request {RequestId} served from the output cache; entry stored at {StoredAt:O}.")]
    public static partial void ServedFromCache(ILogger logger, string requestId, DateTime storedAt);

    [LoggerMessage(4002, LogLevel.Debug,
        "Request {RequestId} served from the output cache without metadata refresh: the cached body is not a JSON envelope.")]
    public static partial void ServedUnchanged(ILogger logger, string requestId);

    [LoggerMessage(4101, LogLevel.Error,
        "ResponseWrapperCachePolicy ran without the ResponseWrapper caching middleware, so cached envelopes would replay " +
        "stale request metadata; output caching is disabled for these requests. Replace app.UseOutputCache() with " +
        "app.UseResponseWrapperCaching().")]
    public static partial void MiddlewareMissing(ILogger logger);
}
