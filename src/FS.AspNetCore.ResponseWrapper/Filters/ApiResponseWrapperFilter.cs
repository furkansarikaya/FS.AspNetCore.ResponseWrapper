using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Filters;

/// <summary>
/// Global MVC result filter that turns action results into envelopes:
/// <list type="bullet">
/// <item>a successful <see cref="ObjectResult"/> → success envelope; the result object is kept, so status code,
/// headers (for example <c>Location</c> of <c>CreatedAtAction</c>) and content negotiation behave as before;</item>
/// <item><see cref="Result{T}"/> / <see cref="Result"/> → success envelope with the value, or error response;</item>
/// <item>results with status ≥ 400 (with or without body, ProblemDetails, model validation) → error response;</item>
/// <item>results implementing <see cref="ISpecialResult"/> → executed as they are.</item>
/// </list>
/// </summary>
/// <remarks>
/// It is an always-run result filter so results produced before the action runs (model validation) are seen too,
/// and a resource filter so request timing starts before model binding. Exceptions are not handled here;
/// the exception handler turns them into error responses.
/// </remarks>
internal sealed class ApiResponseWrapperFilter(
    IOptions<ResponseWrapperOptions> options,
    EnvelopeComposer composer,
    ResponseMetadataBuilder metadataBuilder,
    ErrorRegistry registry,
    ErrorResponseWriter writer,
    IOptions<JsonOptions> jsonOptions,
    ILogger<ApiResponseWrapperFilter> logger) : IAsyncAlwaysRunResultFilter, IAsyncResourceFilter
{
    /// <summary>Before <c>[ApiController]</c>'s client-error result filter (-2000).</summary>
    public const int FilterOrder = -3000;

    private readonly ResponseWrapperOptions _options = options.Value;
    private readonly DeclaredTypeRule _declaredTypes = new(() => jsonOptions.Value.JsonSerializerOptions);

    public Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        metadataBuilder.Track(context.HttpContext);
        return next();
    }

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var applies = AppliesTo(context);
        if (context.Result is HttpResultActionResult httpResult)
        {
            context.Result = FromHttpResult(context, httpResult, applies);
        }

        if (context.Result is ISpecialResult)
        {
            // The result owns its response: no envelope, no error wrapping.
        }
        else if (context.Result is ObjectResult { Value: IResultEnvelope result } resultObject)
        {
            await ApplyResultAsync(context, resultObject, result, applies);
        }
        else if (ErrorStatusOf(context.Result) is { } status)
        {
            if (_options.WrapErrorResponses && applies)
            {
                await ApplyErrorResultAsync(context, status);
            }
        }
        else if (ShouldWrapSuccess(context, applies, out var objectResult, out var value))
        {
            var declaredType = objectResult.DeclaredType;
            var envelope = await composer.ComposeSuccessAsync(
                value,
                context.HttpContext,
                declaredType: declaredType,
                keepDeclaredType: _declaredTypes.KeepsDeclaredType(declaredType, value));
            objectResult.Value = envelope;
            objectResult.DeclaredType = envelope.GetType();
        }

        if (applies && WritesEnvelope(context.Result))
        {
            ResponseEnvelopeFeature.Mark(context.HttpContext);
        }

        await next();
    }

    /// <summary>
    /// Whether <paramref name="result"/> writes an <see cref="ApiResponse{T}"/>: one composed above or one the action
    /// returned. Plain values (excluded types included), files and ProblemDetails do not.
    /// </summary>
    private bool WritesEnvelope(IActionResult result)
    {
        var body = result switch
        {
            ISpecialResult => null,
            ObjectResult objectResult => objectResult.Value,
            HttpResultActionResult httpResult => (HttpResultReader.Unwrap(httpResult.Result) as IValueHttpResult)?.Value,
            _ => null,
        };

        return body is not null && composer.IsEnvelope(body);
    }

    /// <summary>
    /// An <see cref="IResult"/> returned by the action (<c>TypedResults</c>, <c>Results&lt;...&gt;</c>) follows the
    /// Minimal API rules: a status ≥ 400 becomes an error result, a value becomes an <see cref="ObjectResult"/> with the
    /// result's status, declared value type and <c>Location</c>; anything else (files, text, redirects, no value, a
    /// response that is not wrapped) is executed unchanged.
    /// </summary>
    private IActionResult FromHttpResult(ResultExecutingContext context, HttpResultActionResult httpResult, bool applies)
    {
        var result = HttpResultReader.Unwrap(httpResult.Result);
        if (result is ISpecialResult || !applies)
        {
            return httpResult;
        }

        var status = (result as IStatusCodeHttpResult)?.StatusCode;
        var value = (result as IValueHttpResult)?.Value;
        if (status >= StatusCodes.Status400BadRequest)
        {
            if (!_options.WrapErrorResponses || (value is not null && composer.IsEnvelope(value)))
            {
                return httpResult;
            }

            // Same rule as for MVC results: ProblemDetails has no place for an arbitrary body, so the application's
            // own response is kept (and executed as the IResult, exactly as it was written).
            if (_options.ErrorFormat == ErrorResponseFormat.ProblemDetails)
            {
                registry.DescribeResult(status.Value, value, out var data);
                if (data is not null)
                {
                    return httpResult;
                }
            }

            return new ObjectResult(value) { StatusCode = status };
        }

        if (!_options.WrapSuccessResponses
            || value is null
            || composer.IsEnvelope(value)
            || RequestFilter.IsExcludedType(result.GetType(), _options)
            || RequestFilter.IsExcludedType(value.GetType(), _options))
        {
            return httpResult;
        }

        if (HttpResultReader.ReadLocation(result, context.HttpContext) is { } location)
        {
            context.HttpContext.Response.Headers.Location = location;
        }

        return new ObjectResult(value)
        {
            StatusCode = status ?? StatusCodes.Status200OK,
            DeclaredType = HttpResultReader.DeclaredValueType(result),
        };
    }

    /// <summary>A <c>Result</c> is always unwrapped: it is never serialized as itself.</summary>
    private async Task ApplyResultAsync(
        ResultExecutingContext context,
        ObjectResult objectResult,
        IResultEnvelope result,
        bool applies)
    {
        var overrides = result.Overrides;
        if (result.Error is { } failure)
        {
            var error = registry.Describe(failure);
            Log.ErrorResult(logger, context.HttpContext.TraceIdentifier, error.HttpStatus, error.Code);

            var wrap = _options.WrapErrorResponses && applies;
            if (wrap && _options.ErrorFormat == ErrorResponseFormat.Envelope)
            {
                context.Result = await CreateErrorEnvelopeResultAsync(context.HttpContext, error, overrides, data: null);
            }
            else
            {
                // Unwrapped errors fall back to RFC 9457 rather than exposing the Result object.
                context.Result = new ErrorResponseResult(writer, error, overrides, ErrorResponseFormat.ProblemDetails);
            }

            return;
        }

        var value = result.HasValue ? result.Value : null;
        if (_options.WrapSuccessResponses && applies && !composer.IsWrittenAsIs(value, result.ValueType))
        {
            var envelope = await composer.ComposeSuccessAsync(
                value,
                context.HttpContext,
                overrides,
                result.ValueType,
                _declaredTypes.KeepsDeclaredType(result.ValueType, value));
            objectResult.Value = envelope;
            objectResult.DeclaredType = envelope.GetType();
        }
        else
        {
            objectResult.Value = value;
            objectResult.DeclaredType = result.ValueType;
        }

        if (overrides.HttpStatus is { } httpStatus)
        {
            objectResult.StatusCode = httpStatus;
        }
    }

    private async Task ApplyErrorResultAsync(ResultExecutingContext context, int status)
    {
        var body = (context.Result as ObjectResult)?.Value;
        if (body is not null && composer.IsEnvelope(body))
        {
            return;
        }

        var error = registry.DescribeResult(status, body, out var data);
        if (data is not null && _options.ErrorFormat == ErrorResponseFormat.ProblemDetails)
        {
            return; // ProblemDetails has no place for an arbitrary body; keep the application's response.
        }

        Log.ErrorResult(logger, context.HttpContext.TraceIdentifier, error.HttpStatus, error.Code);
        context.Result = _options.ErrorFormat == ErrorResponseFormat.Envelope
            ? await CreateErrorEnvelopeResultAsync(context.HttpContext, error, overrides: null, data)
            : new ErrorResponseResult(writer, error, overrides: null, ErrorResponseFormat.ProblemDetails);
    }

    /// <summary>
    /// A new result rather than the original: framework error results carry <c>application/problem+json</c>
    /// content types that must not apply to the envelope.
    /// </summary>
    private async Task<ObjectResult> CreateErrorEnvelopeResultAsync(
        HttpContext httpContext,
        ErrorDescriptor error,
        EnvelopeOverrides? overrides,
        object? data)
    {
        var envelope = await composer.ComposeErrorAsync(error, httpContext, overrides, data);
        return new ObjectResult(envelope) { StatusCode = error.HttpStatus, DeclaredType = envelope.GetType() };
    }

    private static int? ErrorStatusOf(IActionResult result) => result switch
    {
        IStatusCodeActionResult { StatusCode: >= StatusCodes.Status400BadRequest and var status } => status,
        ObjectResult { StatusCode: null, Value: ProblemDetails { Status: >= StatusCodes.Status400BadRequest and var status } } => status,
        _ => null,
    };

    private bool ShouldWrapSuccess(ResultExecutingContext context, bool applies, out ObjectResult objectResult, out object value)
    {
        objectResult = null!;
        value = null!;
        if (!_options.WrapSuccessResponses || context.Result is not ObjectResult { Value: { } resultValue } result)
        {
            return false;
        }

        // A returned Stream is written by MVC's stream formatter as the raw body; it has no JSON form to wrap.
        if (resultValue is ProblemDetails or Stream || !applies)
        {
            return false;
        }

        if (composer.IsEnvelope(resultValue)
            || RequestFilter.IsExcludedType(result.GetType(), _options)
            || RequestFilter.IsExcludedType(resultValue.GetType(), _options))
        {
            return false;
        }

        objectResult = result;
        value = resultValue;
        return true;
    }

    /// <summary>
    /// Path exclusions, <c>[SkipApiResponseWrapper]</c> and <see cref="ResponseWrapperOptions.WrapOnlyApiControllers"/>.
    /// Razor pages (global MVC filters run for them too) are never wrapped.
    /// </summary>
    private bool AppliesTo(ResultExecutingContext context)
    {
        if (context.ActionDescriptor is PageActionDescriptor || RequestFilter.IsExcluded(context.HttpContext, _options))
        {
            return false;
        }

        return !_options.WrapOnlyApiControllers
            || context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IApiBehaviorMetadata>() is not null;
    }

    /// <summary>Writes an error through <see cref="ErrorResponseWriter"/> when MVC executes the result.</summary>
    private sealed class ErrorResponseResult(
        ErrorResponseWriter writer,
        ErrorDescriptor error,
        EnvelopeOverrides? overrides,
        ErrorResponseFormat format) : IActionResult, IStatusCodeActionResult
    {
        public int? StatusCode => error.HttpStatus;

        public Task ExecuteResultAsync(ActionContext context) =>
            writer.WriteAsync(context.HttpContext, error, overrides, exception: null, format);
    }
}
