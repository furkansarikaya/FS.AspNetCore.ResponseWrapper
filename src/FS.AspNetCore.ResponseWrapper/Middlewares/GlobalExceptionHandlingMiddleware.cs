using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Middlewares;

/// <summary>
/// Catches unhandled exceptions and writes error responses. Superseded by the ASP.NET Core exception handler:
/// <c>AddResponseWrapper</c> registers an <c>IExceptionHandler</c>, so call <c>app.UseExceptionHandler()</c> instead.
/// Both produce the same responses from the same exception→status registry: endpoints that are not wrapped (a
/// minimal endpoint without <c>WithResponseWrapper()</c>, a non-API controller) get RFC 9457 ProblemDetails with the
/// registry's status and code.
/// </summary>
[Obsolete("Call app.UseExceptionHandler() instead; AddResponseWrapper registers the ResponseWrapper IExceptionHandler. "
    + "This middleware will be removed in a future major version.")]
public class GlobalExceptionHandlingMiddleware : IMiddleware
{
    private readonly ResponseWrapperOptions _options;
    private readonly ResponseMetadataBuilder _metadataBuilder;
    private readonly ErrorResponseWriter _writer;
    private readonly ILogger<GlobalExceptionHandlingMiddleware> _logger;

    internal GlobalExceptionHandlingMiddleware(
        IOptions<ResponseWrapperOptions> options,
        ResponseMetadataBuilder metadataBuilder,
        ErrorResponseWriter writer,
        ILogger<GlobalExceptionHandlingMiddleware> logger)
    {
        _options = options.Value;
        _metadataBuilder = metadataBuilder;
        _writer = writer;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (!_options.WrapErrorResponses || RequestFilter.IsExcluded(context, _options))
        {
            await next(context);
            return;
        }

        _metadataBuilder.Track(context);

        try
        {
            await next(context);
        }
        catch (Exception exception) when (!context.RequestAborted.IsCancellationRequested)
        {
            if (context.Response.HasStarted)
            {
                Log.ResponseAlreadyStarted(_logger, context.TraceIdentifier, exception.GetType().Name);
                throw;
            }

            // Headers the endpoint set before it threw (Cache-Control, ETag, Content-Length...) describe a response
            // that is never sent; like the exception handler middleware, start the error response from scratch.
            context.Response.Clear();
            await _writer.WriteExceptionAsync(context, exception, context.GetEndpoint());
        }
    }
}
