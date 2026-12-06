using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Turns unhandled exceptions into error responses through the exception→status registry. Registered by
/// <c>AddResponseWrapper</c>; active once the application calls <c>app.UseExceptionHandler()</c>.
/// </summary>
/// <remarks>
/// It declines (returns <c>false</c>) when error wrapping is disabled, the request is excluded, or the response
/// has already started, so later handlers or the framework default handle the exception.
/// </remarks>
internal sealed class ResponseWrapperExceptionHandler(
    IOptions<ResponseWrapperOptions> options,
    ErrorResponseWriter writer,
    ILogger<ResponseWrapperExceptionHandler> logger) : IExceptionHandler
{
    private readonly ResponseWrapperOptions _options = options.Value;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (!_options.WrapErrorResponses)
        {
            return false;
        }

        // The exception handler middleware clears the endpoint before handlers run; the feature keeps the original.
        var feature = httpContext.Features.Get<IExceptionHandlerFeature>();
        if (RequestFilter.IsExcluded(feature?.Path ?? httpContext.Request.Path, feature?.Endpoint ?? httpContext.GetEndpoint(), _options))
        {
            return false;
        }

        if (httpContext.Response.HasStarted)
        {
            Log.ResponseAlreadyStarted(logger, httpContext.TraceIdentifier, exception.GetType().Name);
            return false;
        }

        await writer.WriteExceptionAsync(httpContext, exception);
        return true;
    }
}
