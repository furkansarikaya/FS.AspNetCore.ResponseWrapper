using System.Diagnostics;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// OpenTelemetry tags for wrapped responses, without a telemetry dependency: the server span gets the outcome, and
/// <c>http.server.request.duration</c> gets a bounded <c>error.type</c> through <see cref="IHttpMetricsTagsFeature"/>.
/// See <see cref="ResponseWrapperOptions.EnableTelemetryTags"/>.
/// </summary>
internal static class ResponseTelemetry
{
    internal const string SuccessTag = "responsewrapper.success";
    internal const string ErrorTypeTag = "error.type";
    internal const string ErrorCodeTag = "responsewrapper.error.code";

    // Boxed once: Activity.SetTag takes object, and a bool would be boxed on every sampled request.
    private static readonly object True = true;
    private static readonly object False = false;

    public static void RecordSuccess(HttpContext httpContext, ResponseWrapperOptions options)
    {
        if (options.EnableTelemetryTags && ServerActivity(httpContext) is { } activity)
        {
            activity.SetTag(SuccessTag, True);
        }
    }

    public static void RecordError(HttpContext httpContext, ErrorDescriptor error, ResponseWrapperOptions options)
    {
        if (!options.EnableTelemetryTags)
        {
            return;
        }

        if (ServerActivity(httpContext) is { } activity)
        {
            activity.SetTag(SuccessTag, False);
            activity.SetTag(ErrorTypeTag, error.ErrorType);
            activity.SetTag(ErrorCodeTag, error.Code);
        }

        // Error codes can be arbitrary user strings: they stay on the span. The metric gets the bounded type only,
        // and never a second error.type when the framework or another component already set one.
        if (httpContext.Features.Get<IHttpMetricsTagsFeature>() is { } metrics && !HasErrorType(metrics.Tags))
        {
            metrics.Tags.Add(new KeyValuePair<string, object?>(ErrorTypeTag, error.MetricErrorType));
        }
    }

    /// <summary>The request activity created by hosting; the current activity when hosting did not publish one.</summary>
    private static Activity? ServerActivity(HttpContext httpContext)
    {
        var activity = httpContext.Features.Get<IHttpActivityFeature>()?.Activity ?? Activity.Current;
        return activity is { IsAllDataRequested: true } ? activity : null;
    }

    private static bool HasErrorType(ICollection<KeyValuePair<string, object?>> tags)
    {
        foreach (var tag in tags)
        {
            if (tag.Key == ErrorTypeTag)
            {
                return true;
            }
        }

        return false;
    }
}
