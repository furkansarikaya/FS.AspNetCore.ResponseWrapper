using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Writes error responses for every error source (exception handler, obsolete middleware, MVC results)
/// in the configured <see cref="ResponseWrapperOptions.ErrorFormat"/>.
/// </summary>
internal sealed class ErrorResponseWriter(
    IOptions<ResponseWrapperOptions> options,
    ErrorRegistry registry,
    EnvelopeComposer composer,
    ResponseMetadataBuilder metadataBuilder,
    IOptions<JsonOptions> mvcJsonOptions,
    ILogger<ErrorResponseWriter> logger)
{
    private const string ProblemJson = "application/problem+json";

    private readonly ResponseWrapperOptions _options = options.Value;

    /// <summary>
    /// Describes <paramref name="exception"/> through the registry, logs it and writes the error response. An
    /// endpoint that is not wrapped (<see cref="Endpoints.ResponseWrapperEndpoints.IsWrapped(Endpoint, ResponseWrapperOptions)"/>
    /// is false) gets ProblemDetails; a wrapped endpoint, or no endpoint (middleware or routing failures), gets the
    /// configured format. Shared by the exception handler and the obsolete middleware.
    /// </summary>
    /// <param name="httpContext">The request.</param>
    /// <param name="exception">The unhandled exception.</param>
    /// <param name="endpoint">The endpoint that threw, or <c>null</c> when none matched.</param>
    public Task WriteExceptionAsync(HttpContext httpContext, Exception exception, Endpoint? endpoint)
    {
        var format = endpoint is not null && !Endpoints.ResponseWrapperEndpoints.IsWrapped(endpoint, _options)
            ? ErrorResponseFormat.ProblemDetails
            : (ErrorResponseFormat?)null;

        var error = registry.Describe(exception);
        if (error.HttpStatus >= StatusCodes.Status500InternalServerError)
        {
            Log.UnhandledException(logger, exception, httpContext.TraceIdentifier, error.HttpStatus, error.Code);
        }
        else
        {
            Log.ExpectedException(logger, httpContext.TraceIdentifier, exception.GetType().Name, error.HttpStatus, error.Code);
        }

        return WriteAsync(httpContext, error, overrides: null, exception, format, endpoint);
    }

    /// <summary>
    /// Writes <paramref name="error"/> with its status, in <paramref name="format"/> or the configured format. An
    /// envelope for an MVC action (<paramref name="endpoint"/>, else the current endpoint) is serialized with MVC's
    /// <c>JsonOptions</c>, like its success envelopes; anything else with the minimal API <c>JsonOptions</c>.
    /// </summary>
    public async Task WriteAsync(
        HttpContext httpContext,
        ErrorDescriptor error,
        EnvelopeOverrides? overrides,
        Exception? exception = null,
        ErrorResponseFormat? format = null,
        Endpoint? endpoint = null)
    {
        PrepareResponse(httpContext, error);

        if ((format ?? _options.ErrorFormat) == ErrorResponseFormat.ProblemDetails)
        {
            await WriteProblemDetailsAsync(httpContext, error, overrides, exception);
            return;
        }

        var envelope = await composer.ComposeErrorAsync(error, httpContext, overrides);
        ResponseEnvelopeFeature.MarkInstalled(httpContext);
        var serializerOptions = (endpoint ?? httpContext.GetEndpoint())?.Metadata.GetMetadata<ActionDescriptor>() is not null
            ? mvcJsonOptions.Value.JsonSerializerOptions
            : null; // null: the minimal API JsonOptions.
        await httpContext.Response.WriteAsJsonAsync(
            envelope,
            envelope.GetType(),
            serializerOptions,
            contentType: null,
            httpContext.RequestAborted);
    }

    /// <summary>
    /// Sets the status and restores the correlation id header (the exception handler middleware clears headers
    /// before handlers run).
    /// </summary>
    private void PrepareResponse(HttpContext httpContext, ErrorDescriptor error)
    {
        var tracking = metadataBuilder.Track(httpContext);
        httpContext.Response.StatusCode = error.HttpStatus;
        if (tracking.CorrelationId is not null)
        {
            httpContext.Response.Headers[_options.CorrelationIdHeaderName] = tracking.CorrelationId;
        }
    }

    private async Task WriteProblemDetailsAsync(
        HttpContext httpContext,
        ErrorDescriptor error,
        EnvelopeOverrides? overrides,
        Exception? exception)
    {
        ResponseTelemetry.RecordError(httpContext, error, _options);
        var problem = CreateProblemDetails(httpContext, error, overrides);
        var service = httpContext.RequestServices.GetService<IProblemDetailsService>();
        if (service is not null && await TryWriteAsync(service, httpContext, problem, exception))
        {
            return;
        }

        await httpContext.Response.WriteAsJsonAsync(problem, options: null, ProblemJson, httpContext.RequestAborted);
    }

    /// <summary>
    /// Writes through the application's <see cref="IProblemDetailsService"/>. MVC's writer claims every controller
    /// endpoint but writes nothing for controllers without <c>[ApiController]</c>; for those the endpoint is hidden
    /// while writing, so the default writer runs, as it does for the exception handler (which clears the endpoint).
    /// </summary>
    private static async ValueTask<bool> TryWriteAsync(
        IProblemDetailsService service,
        HttpContext httpContext,
        ProblemDetails problem,
        Exception? exception)
    {
        var endpoint = httpContext.GetEndpoint();
        var hideEndpoint = endpoint?.Metadata.GetMetadata<ControllerAttribute>() is not null
            && endpoint.Metadata.GetMetadata<IApiBehaviorMetadata>() is null;
        if (hideEndpoint)
        {
            httpContext.SetEndpoint(null);
        }

        try
        {
            return await service.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = problem,
                Exception = exception,
            });
        }
        finally
        {
            if (hideEndpoint)
            {
                httpContext.SetEndpoint(endpoint);
            }
        }
    }

    private ProblemDetails CreateProblemDetails(HttpContext httpContext, ErrorDescriptor error, EnvelopeOverrides? overrides)
    {
        var tracking = metadataBuilder.Track(httpContext);

        // Field errors go into Extensions rather than HttpValidationProblemDetails.Errors: MVC's problem details
        // writer serializes the declared ProblemDetails type and would drop the derived property.
        var problem = new ProblemDetails
        {
            Status = error.HttpStatus,
            Title = overrides?.Message ?? error.Message,
        };
        problem.Extensions["code"] = overrides?.StatusCode ?? error.Code;
        problem.Extensions["requestId"] = tracking.RequestId;
        if (tracking.CorrelationId is not null)
        {
            problem.Extensions["correlationId"] = tracking.CorrelationId;
        }

        problem.Extensions["errors"] = error.ValidationErrors ?? (object)error.Errors;

        if (overrides is { Metadata.Count: > 0 })
        {
            foreach (var (key, value) in overrides.Metadata)
            {
                problem.Extensions.TryAdd(key, value);
            }
        }

        // An application's own ProblemDetails keeps what identifies the problem; ResponseWrapper's members win.
        if (error.Problem is { } source)
        {
            problem.Type = source.Type;
            problem.Instance = source.Instance;
            foreach (var (key, value) in source.Extensions)
            {
                problem.Extensions.TryAdd(key, value);
            }
        }

        return problem;
    }
}
