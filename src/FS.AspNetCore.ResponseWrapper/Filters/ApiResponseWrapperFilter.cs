using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Filters;

/// <summary>
/// Global MVC result filter that turns action results into envelopes:
/// <list type="bullet">
/// <item>a successful <see cref="ObjectResult"/> → success envelope; the result object is kept, so status code,
/// headers (for example <c>Location</c> of <c>CreatedAtAction</c>) and content negotiation behave as before;</item>
/// <item><see cref="Result{T}"/> / <see cref="Result"/> → success envelope with the value, or error response;</item>
/// <item>results with status ≥ 400 (with or without body, ProblemDetails, model validation) → error response.</item>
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
    ILogger<ApiResponseWrapperFilter> logger) : IAsyncAlwaysRunResultFilter, IAsyncResourceFilter
{
    /// <summary>Before <c>[ApiController]</c>'s client-error result filter (-2000).</summary>
    public const int FilterOrder = -3000;

    private readonly ResponseWrapperOptions _options = options.Value;

    public Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        metadataBuilder.Track(context.HttpContext);
        return next();
    }

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is ObjectResult { Value: IResultEnvelope result } resultObject)
        {
            await ApplyResultAsync(context, resultObject, result);
        }
        else if (ErrorStatusOf(context.Result) is { } status)
        {
            if (_options.WrapErrorResponses && AppliesTo(context))
            {
                await ApplyErrorResultAsync(context, status);
            }
        }
        else if (ShouldWrapSuccess(context, out var objectResult, out var value))
        {
            var envelope = await composer.ComposeSuccessAsync(value, context.HttpContext);
            objectResult.Value = envelope;
            objectResult.DeclaredType = envelope.GetType();
        }

        await next();
    }

    /// <summary>A <c>Result</c> is always unwrapped: it is never serialized as itself.</summary>
    private async Task ApplyResultAsync(ResultExecutingContext context, ObjectResult objectResult, IResultEnvelope result)
    {
        var overrides = result.Overrides;
        if (result.Error is { } failure)
        {
            var error = registry.Describe(failure);
            Log.ErrorResult(logger, context.HttpContext.TraceIdentifier, error.HttpStatus, error.Code);

            var wrap = _options.WrapErrorResponses && AppliesTo(context);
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
        if (_options.WrapSuccessResponses && AppliesTo(context) && (value is null || !composer.IsEnvelope(value)))
        {
            var envelope = await composer.ComposeSuccessAsync(value, context.HttpContext, overrides, result.ValueType);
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
        object? data = null;
        ErrorDescriptor error;
        switch (context.Result)
        {
            case ObjectResult { Value: { } value } when composer.IsEnvelope(value):
                return;
            case ObjectResult { Value: ValidationProblemDetails problem }:
                // The framework title is generic; the configured validation message is used unless Detail is set.
                error = registry.DescribeStatus(status, problem.Detail, AsReadOnly(problem.Errors));
                break;
            case ObjectResult { Value: ProblemDetails problem }:
                error = registry.DescribeStatus(status, problem.Detail ?? problem.Title, null);
                break;
            case ObjectResult { Value: string message }:
                error = registry.DescribeStatus(status, message, null);
                break;
            case ObjectResult { Value: { } body }:
                if (_options.ErrorFormat == ErrorResponseFormat.ProblemDetails)
                {
                    return; // ProblemDetails has no place for an arbitrary body; keep the application's response.
                }

                data = body;
                error = registry.DescribeStatus(status, null, null);
                break;
            default:
                error = registry.DescribeStatus(status, null, null);
                break;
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

    private static IReadOnlyDictionary<string, string[]>? AsReadOnly(IDictionary<string, string[]> errors) =>
        errors.Count == 0 ? null : errors as IReadOnlyDictionary<string, string[]> ?? new Dictionary<string, string[]>(errors);

    private bool ShouldWrapSuccess(ResultExecutingContext context, out ObjectResult objectResult, out object value)
    {
        objectResult = null!;
        value = null!;
        if (!_options.WrapSuccessResponses || context.Result is not ObjectResult { Value: { } resultValue } result)
        {
            return false;
        }

        if (resultValue is ProblemDetails || !AppliesTo(context))
        {
            return false;
        }

        if (composer.IsEnvelope(resultValue) || IsExcludedType(result.GetType()) || IsExcludedType(resultValue.GetType()))
        {
            return false;
        }

        objectResult = result;
        value = resultValue;
        return true;
    }

    /// <summary>Path exclusions, <c>[SkipApiResponseWrapper]</c> and <see cref="ResponseWrapperOptions.WrapOnlyApiControllers"/>.</summary>
    private bool AppliesTo(ResultExecutingContext context)
    {
        if (RequestFilter.IsExcluded(context.HttpContext, _options))
        {
            return false;
        }

        return !_options.WrapOnlyApiControllers
            || context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IApiBehaviorMetadata>() is not null;
    }

    private bool IsExcludedType(Type type)
    {
        foreach (var excluded in _options.ExcludedTypes)
        {
            if (excluded.IsAssignableFrom(type))
            {
                return true;
            }
        }

        return false;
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
