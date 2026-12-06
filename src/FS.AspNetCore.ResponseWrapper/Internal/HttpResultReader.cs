using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Reads what a Minimal API result would write, through public result types only: the <c>Location</c> of the typed
/// results that set one and the declared <c>TValue</c> of <see cref="IValueHttpResult{TValue}"/>. Shared by the Minimal API
/// filter and the MVC filter (actions returning <c>TypedResults</c>). Readers are built once per result type.
/// </summary>
internal static class HttpResultReader
{
    /// <summary>Typed results that write a <c>Location</c> header, and how to read it.</summary>
    private static readonly Dictionary<Type, MethodInfo> LocationReaders = new()
    {
        [typeof(Created<>)] = Reader(nameof(CreatedLocation)),
        [typeof(Accepted<>)] = Reader(nameof(AcceptedLocation)),
        [typeof(CreatedAtRoute<>)] = Reader(nameof(CreatedAtRouteLocation)),
        [typeof(AcceptedAtRoute<>)] = Reader(nameof(AcceptedAtRouteLocation)),
    };

    private static readonly ConcurrentDictionary<Type, Func<IResult, HttpContext, string?>?> Locations = new();
    private static readonly ConcurrentDictionary<Type, Type?> ValueTypes = new();

    /// <summary>The innermost result of a <c>Results&lt;T1, T2, ...&gt;</c> union, or <paramref name="result"/> itself.</summary>
    public static IResult Unwrap(IResult result)
    {
        while (result is INestedHttpResult nested)
        {
            result = nested.Result;
        }

        return result;
    }

    /// <summary>
    /// The <c>Location</c> a typed result would have written. Result types without a location (most of them) cache
    /// <c>null</c>.
    /// </summary>
    public static string? ReadLocation(IResult result, HttpContext httpContext) =>
        Locations.GetOrAdd(result.GetType(), static type =>
            type.IsGenericType && LocationReaders.TryGetValue(type.GetGenericTypeDefinition(), out var reader)
                ? reader.MakeGenericMethod(type.GetGenericArguments()).CreateDelegate<Func<IResult, HttpContext, string?>>()
                : null)?.Invoke(result, httpContext);

    /// <summary>The <c>TValue</c> of a typed result (<c>Ok&lt;TValue&gt;</c>), the type it would serialize its value as.</summary>
    public static Type? DeclaredValueType(IResult result) =>
        ValueTypes.GetOrAdd(result.GetType(), static type =>
            Array.Find(type.GetInterfaces(), i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValueHttpResult<>))
                ?.GetGenericArguments()[0]);

    private static MethodInfo Reader(string name) =>
        typeof(HttpResultReader).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;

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
