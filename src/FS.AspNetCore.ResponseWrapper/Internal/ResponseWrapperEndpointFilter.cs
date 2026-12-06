using System.Collections.Concurrent;
using System.Reflection;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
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
    /// <summary>Typed results that write a <c>Location</c> header, and how to read it.</summary>
    private static readonly Dictionary<Type, MethodInfo> LocationReaders = new()
    {
        [typeof(Created<>)] = Reader(nameof(CreatedLocation)),
        [typeof(Accepted<>)] = Reader(nameof(AcceptedLocation)),
        [typeof(CreatedAtRoute<>)] = Reader(nameof(CreatedAtRouteLocation)),
        [typeof(AcceptedAtRoute<>)] = Reader(nameof(AcceptedAtRouteLocation)),
    };

    private readonly ResponseWrapperOptions _options = options.Value;
    private readonly ConcurrentDictionary<Type, Func<IResult, HttpContext, string?>?> _locationReaders = new();
    private readonly ConcurrentDictionary<Type, Type?> _valueTypes = new();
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

        return result switch
        {
            null => _options.WrapSuccessResponses ? TypedResults.NoContent() : null,
            Filters.ISpecialResult => result, // The result owns its response.
            IResultEnvelope => result, // Result / Result<T> write themselves as envelopes.
            EnvelopeHttpResult or ErrorHttpResult => result, // Already wrapped by this filter on the group or route.
            IResult httpResult => await WrapHttpResultAsync(httpResult, httpContext),
            _ => await WrapValueAsync(result, httpContext, returnType),
        };
    }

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
        var result = original;
        while (result is INestedHttpResult nested)
        {
            result = nested.Result; // Results<T1, T2, ...>
        }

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

        var location = ReadLocation(result, httpContext);
        var declaredType = DeclaredValueType(result);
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

    /// <summary>
    /// The <c>Location</c> a typed result would have written. The reader is built once per result type; result
    /// types without a location (most of them) cache <c>null</c>.
    /// </summary>
    private string? ReadLocation(IResult result, HttpContext httpContext) =>
        _locationReaders.GetOrAdd(result.GetType(), static type =>
            type.IsGenericType && LocationReaders.TryGetValue(type.GetGenericTypeDefinition(), out var reader)
                ? reader.MakeGenericMethod(type.GetGenericArguments()).CreateDelegate<Func<IResult, HttpContext, string?>>()
                : null)?.Invoke(result, httpContext);

    /// <summary>The <c>TValue</c> of a typed result (<c>Ok&lt;TValue&gt;</c>), the type it would serialize its value as.</summary>
    private Type? DeclaredValueType(IResult result) =>
        _valueTypes.GetOrAdd(result.GetType(), static type =>
            Array.Find(type.GetInterfaces(), i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValueHttpResult<>))
                ?.GetGenericArguments()[0]);

    private static MethodInfo Reader(string name) =>
        typeof(ResponseWrapperEndpointFilter).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;

    private static string? CreatedLocation<T>(IResult result, HttpContext httpContext) => ((Created<T>)result).Location;

    private static string? AcceptedLocation<T>(IResult result, HttpContext httpContext) => ((Accepted<T>)result).Location;

    private static string? CreatedAtRouteLocation<T>(IResult result, HttpContext httpContext)
    {
        var created = (CreatedAtRoute<T>)result;
        return RouteLocation(httpContext, created.RouteName, created.RouteValues);
    }

    private static string? AcceptedAtRouteLocation<T>(IResult result, HttpContext httpContext)
    {
        var accepted = (AcceptedAtRoute<T>)result;
        return RouteLocation(httpContext, accepted.RouteName, accepted.RouteValues);
    }

    /// <summary>Same link generation as <c>CreatedAtRoute</c> / <c>AcceptedAtRoute</c> themselves.</summary>
    private static string RouteLocation(HttpContext httpContext, string? routeName, RouteValueDictionary routeValues) =>
        httpContext.RequestServices.GetRequiredService<LinkGenerator>()
            .GetUriByRouteValues(httpContext, routeName, routeValues, fragment: FragmentString.Empty)
        ?? throw new InvalidOperationException("No route matches the supplied values.");
}
