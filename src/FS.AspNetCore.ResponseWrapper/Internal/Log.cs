using Microsoft.Extensions.Logging;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Source-generated log messages. Event ids are stable: 1xxx success path, 2xxx error path, 3xxx extensibility.
/// </summary>
internal static partial class Log
{
    [LoggerMessage(1001, LogLevel.Warning,
        "IResponseContext.{Member} was set after the response envelope was composed; the value is ignored.")]
    public static partial void LateResponseContextWrite(ILogger logger, string member);

    [LoggerMessage(1002, LogLevel.Debug, "Request {RequestId} wrapped as ApiResponse<{DataType}>.")]
    public static partial void Wrapped(ILogger logger, string requestId, string dataType);

    [LoggerMessage(3001, LogLevel.Error,
        "Response enricher {EnricherType} failed; continuing without it because it is not critical.")]
    public static partial void EnricherFailed(ILogger logger, Exception exception, string enricherType);

    [LoggerMessage(3002, LogLevel.Error,
        "Metadata provider {ProviderName} failed; continuing without its metadata.")]
    public static partial void MetadataProviderFailed(ILogger logger, Exception exception, string providerName);

    [LoggerMessage(3003, LogLevel.Warning,
        "Metadata provider {ProviderType} has no Name and was skipped.")]
    public static partial void MetadataProviderWithoutName(ILogger logger, string providerType);
}
