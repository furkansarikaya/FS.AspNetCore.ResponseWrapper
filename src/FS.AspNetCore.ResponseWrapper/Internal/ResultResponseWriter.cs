using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Executes <see cref="Result{T}"/> / <see cref="Result"/> as <see cref="IResult"/> (minimal API endpoints, with or
/// without <c>.WithResponseWrapper()</c>). MVC actions keep using <c>ApiResponseWrapperFilter</c>, which applies the
/// same rules to an <c>ObjectResult</c>.
/// </summary>
internal sealed class ResultResponseWriter(
    IOptions<ResponseWrapperOptions> options,
    EnvelopeComposer composer,
    ErrorRegistry registry,
    ErrorResponseWriter writer,
    IOptions<JsonOptions> jsonOptions,
    ILogger<ResultResponseWriter> logger)
{
    private readonly ResponseWrapperOptions _options = options.Value;
    private readonly DeclaredTypeRule _declaredTypes = new(() => jsonOptions.Value.SerializerOptions);

    public static Task ExecuteAsync(HttpContext httpContext, IResultEnvelope result)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var resultWriter = httpContext.RequestServices.GetService<ResultResponseWriter>()
            ?? throw new InvalidOperationException(
                "Result and Result<T> are written by ResponseWrapper. Call services.AddResponseWrapper() at startup.");
        return resultWriter.WriteAsync(httpContext, result);
    }

    private async Task WriteAsync(HttpContext httpContext, IResultEnvelope result)
    {
        var overrides = result.Overrides;
        var applies = !RequestFilter.IsExcluded(httpContext, _options);

        if (result.Error is { } failure)
        {
            var error = registry.Describe(failure);
            Log.ErrorResult(logger, httpContext.TraceIdentifier, error.HttpStatus, error.Code);

            // Unwrapped errors fall back to RFC 9457 rather than exposing the Result object.
            var format = _options.WrapErrorResponses && applies ? _options.ErrorFormat : ErrorResponseFormat.ProblemDetails;
            if (format == ErrorResponseFormat.Envelope)
            {
                // Like MVC's failed Result: an envelope composed outside the exception handler is always reported.
                ResponseEnvelopeFeature.Mark(httpContext);
            }

            await writer.WriteAsync(httpContext, error, overrides, exception: null, format);
            return;
        }

        var value = result.HasValue ? result.Value : null;
        var status = overrides.HttpStatus ?? StatusCodes.Status200OK;
        if (_options.WrapSuccessResponses && applies && !composer.IsWrittenAsIs(value, result.ValueType))
        {
            var envelope = await composer.ComposeSuccessAsync(
                value,
                httpContext,
                overrides,
                result.ValueType,
                _declaredTypes.KeepsDeclaredType(result.ValueType, value));
            ResponseEnvelopeFeature.Mark(httpContext);
            await EnvelopeHttpResult.WriteAsync(httpContext, envelope, status);
            return;
        }

        if (applies && value is not null && composer.IsEnvelope(value))
        {
            ResponseEnvelopeFeature.Mark(httpContext); // An ApiResponse value is written as the envelope.
        }

        if (value is null)
        {
            // Same as MVC's no-content formatter: an unwrapped empty success has no body.
            httpContext.Response.StatusCode = overrides.HttpStatus ?? StatusCodes.Status204NoContent;
            return;
        }

        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(value, result.ValueType, httpContext.RequestAborted);
    }
}
