using System.Reflection;
using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Minimal API counterpart of <c>ApiResponseWrapperFilter</c>, added by <c>.WithResponseWrapper()</c>. Uses the same
/// composer, registry and writer, so envelopes, error mapping and precedence rules are identical to MVC.
/// </summary>
internal sealed class ResponseWrapperEndpointFilter(
    IOptions<ResponseWrapperOptions> options,
    EnvelopeComposer composer,
    ResponseMetadataBuilder metadataBuilder,
    ErrorRegistry registry,
    ErrorResponseWriter writer,
    IOptions<JsonOptions> jsonOptions,
    ILogger<ResponseWrapperEndpointFilter> logger)
{
    private readonly ResponseWrapperOptions _options = options.Value;
    private readonly DeclaredTypeRule _declaredTypes = new(() => jsonOptions.Value.SerializerOptions);

    /// <param name="context">The invocation.</param>
    /// <param name="next">The rest of the pipeline.</param>
    /// <param name="returnType">
    /// The handler's declared return type (see <see cref="DeclaredReturnType"/>), so a plain value keeps a polymorphic
    /// declared type as the framework would have serialized it.
    /// </param>
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next,
        Type? returnType = null)
    {
        var httpContext = context.HttpContext;
        var endpoint = httpContext.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<ActionDescriptor>() is not null)
        {
            return await next(context); // MVC action: the MVC filter wraps its result.
        }

        metadataBuilder.Track(httpContext);
        var result = await next(context);

        if (RequestFilter.IsExcluded(httpContext, _options))
        {
            return result;
        }

        var written = result switch
        {
            null => _options.WrapSuccessResponses ? TypedResults.NoContent() : null,
            Filters.ISpecialResult => result, // The result owns its response.
            IResultEnvelope => result, // Result / Result<T> write themselves as envelopes.
            EnvelopeHttpResult or ErrorHttpResult => result, // Already wrapped by this filter on the group or route.
            IResult httpResult => await WrapHttpResultAsync(httpResult, httpContext),
            _ => await WrapValueAsync(result, httpContext, returnType),
        };

        if (WritesEnvelope(written))
        {
            ResponseEnvelopeFeature.Mark(httpContext);
        }

        return written;
    }

    /// <summary>
    /// Whether the handler's (possibly wrapped) result writes an <see cref="ApiResponse{T}"/>: one composed here or one the
    /// handler returned. <c>Result</c> marks its own response when it is written.
    /// </summary>
    private bool WritesEnvelope(object? written) => written switch
    {
        null or Filters.ISpecialResult or IResultEnvelope or ErrorHttpResult => false,
        EnvelopeHttpResult => true,
        IResult httpResult => (HttpResultReader.Unwrap(httpResult) as IValueHttpResult)?.Value is { } value && composer.IsEnvelope(value),
        _ => composer.IsEnvelope(written),
    };

    /// <summary>
    /// The type a handler declares for the value it returns: <c>T</c> of <c>Task&lt;T&gt;</c> / <c>ValueTask&lt;T&gt;</c>,
    /// else the return type; <c>null</c> for <c>void</c>, <c>Task</c> and <c>ValueTask</c>. Called once per endpoint.
    /// </summary>
    internal static Type? DeclaredReturnType(MethodInfo method)
    {
        var type = method.ReturnType;
        if (type.IsGenericType
            && (type.GetGenericTypeDefinition() == typeof(Task<>) || type.GetGenericTypeDefinition() == typeof(ValueTask<>)))
        {
            return type.GetGenericArguments()[0];
        }

        return type == typeof(void) || type == typeof(Task) || type == typeof(ValueTask) ? null : type;
    }

    private async ValueTask<object> WrapValueAsync(object value, HttpContext httpContext, Type? returnType)
    {
        if (!_options.WrapSuccessResponses
            || composer.IsEnvelope(value)
            || RequestFilter.IsExcludedType(value.GetType(), _options))
        {
            return value;
        }

        var envelope = await composer.ComposeSuccessAsync(
            value,
            httpContext,
            declaredType: returnType,
            keepDeclaredType: _declaredTypes.KeepsDeclaredType(returnType, value));
        return new EnvelopeHttpResult(envelope, StatusCodes.Status200OK, location: null);
    }

    private async ValueTask<object> WrapHttpResultAsync(IResult original, HttpContext httpContext)
    {
        var result = HttpResultReader.Unwrap(original); // Results<T1, T2, ...>

        var status = (result as IStatusCodeHttpResult)?.StatusCode;
        var value = (result as IValueHttpResult)?.Value;

        if (status >= StatusCodes.Status400BadRequest)
        {
            return await WrapErrorAsync(original, status.Value, value, httpContext);
        }

        if (!_options.WrapSuccessResponses
            || value is null
            || composer.IsEnvelope(value)
            || RequestFilter.IsExcludedType(result.GetType(), _options)
            || RequestFilter.IsExcludedType(value.GetType(), _options))
        {
            return original;
        }

        var location = HttpResultReader.ReadLocation(result, httpContext);
        var declaredType = HttpResultReader.DeclaredValueType(result);
        var envelope = await composer.ComposeSuccessAsync(
            value,
            httpContext,
            declaredType: declaredType,
            keepDeclaredType: _declaredTypes.KeepsDeclaredType(declaredType, value));
        return new EnvelopeHttpResult(envelope, status ?? StatusCodes.Status200OK, location);
    }

    private async ValueTask<object> WrapErrorAsync(IResult original, int status, object? body, HttpContext httpContext)
    {
        if (!_options.WrapErrorResponses || (body is not null && composer.IsEnvelope(body)))
        {
            return original;
        }

        var error = registry.DescribeResult(status, body, out var data);
        if (data is not null && _options.ErrorFormat == ErrorResponseFormat.ProblemDetails)
        {
            return original; // ProblemDetails has no place for an arbitrary body; keep the application's response.
        }

        Log.ErrorResult(logger, httpContext.TraceIdentifier, error.HttpStatus, error.Code);
        if (_options.ErrorFormat == ErrorResponseFormat.ProblemDetails)
        {
            return new ErrorHttpResult(writer, error, ErrorResponseFormat.ProblemDetails);
        }

        var envelope = await composer.ComposeErrorAsync(error, httpContext, overrides: null, data);
        return new EnvelopeHttpResult(envelope, error.HttpStatus, location: null);
    }
}
