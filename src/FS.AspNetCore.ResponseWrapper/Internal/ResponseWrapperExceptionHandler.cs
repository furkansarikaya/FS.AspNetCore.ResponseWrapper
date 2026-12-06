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
/// <para>
/// Endpoints that are not wrapped (<see cref="Endpoints.ResponseWrapperEndpoints.IsWrapped(Endpoint, ResponseWrapperOptions)"/>
/// is false: a minimal endpoint without <c>WithResponseWrapper()</c>, a non-API controller, a Razor page) get RFC 9457
/// ProblemDetails instead of an envelope, still with the registry's status and code, so a <c>NotFoundException</c>
/// stays a 404. Requests that matched no endpoint (middleware or routing failures) use the configured format.
/// </para>
/// <para>
/// It declines (returns <c>false</c>) when error wrapping is disabled, the request is excluded or the response has
/// already started, so later handlers or the framework default handle the exception.
/// </para>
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
        var endpoint = feature?.Endpoint ?? httpContext.GetEndpoint();
        if (RequestFilter.IsExcluded(feature?.Path ?? httpContext.Request.Path, endpoint, _options))
        {
            return false;
        }

        if (httpContext.Response.HasStarted)
        {
            Log.ResponseAlreadyStarted(logger, httpContext.TraceIdentifier, exception.GetType().Name);
            return false;
        }

        var format = endpoint is not null && !Endpoints.ResponseWrapperEndpoints.IsWrapped(endpoint, _options)
            ? ErrorResponseFormat.ProblemDetails
            : (ErrorResponseFormat?)null;
        await writer.WriteExceptionAsync(httpContext, exception, format);
        return true;
    }
}
