using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;

/// <summary>
/// How the runtime treats a declared response type. The other OpenAPI add-ons carry the same rules.
/// </summary>
internal static class ResponseBodies
{
    private static readonly ConcurrentDictionary<Type, Type?> EnvelopeData = new();

    /// <summary>
    /// Whether a success body of <paramref name="type"/> is written by the framework as it is, never as envelope data:
    /// action results and HTTP results (files, redirects, content) and streams.
    /// </summary>
    public static bool IsWrittenRaw(Type type) =>
        typeof(IActionResult).IsAssignableFrom(type)
        || typeof(Stream).IsAssignableFrom(type)
        || (typeof(IResult).IsAssignableFrom(type) && !typeof(IConvertToActionResult).IsAssignableFrom(type));

    /// <summary>
    /// Whether an error body of <paramref name="type"/> is kept as the application's data rather than read as a message
    /// or problem details: the envelope carries it in <c>data</c>, the ProblemDetails format writes it unchanged.
    /// </summary>
    public static bool IsErrorData(Type? type) =>
        type is not null
        && type != typeof(void)
        && type != typeof(string)
        && !typeof(ProblemDetails).IsAssignableFrom(type)
        && !IsWrittenRaw(type);

    /// <summary>Whether <paramref name="mediaType"/> is <c>text/plain</c>, which an envelope is never written as.</summary>
    public static bool IsPlainText(string mediaType) =>
        mediaType.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The return type of the action or handler, without <c>Task&lt;&gt;</c> / <c>ValueTask&lt;&gt;</c>; <see langword="null"/>
    /// when the endpoint exposes no method.
    /// </summary>
    public static Type? ReturnType(ActionDescriptor action)
    {
        var method = action is ControllerActionDescriptor controller
            ? controller.MethodInfo
            : action.EndpointMetadata?.OfType<MethodInfo>().FirstOrDefault();
        var type = method?.ReturnType;
        if (type is { IsGenericType: true } && type.GetGenericTypeDefinition() is var definition
            && (definition == typeof(Task<>) || definition == typeof(ValueTask<>)))
        {
            type = type.GetGenericArguments()[0];
        }

        return type;
    }

    /// <summary>The <c>T</c> of <c>ApiResponse&lt;T&gt;</c> when <paramref name="type"/> is, or derives from, it; otherwise <see langword="null"/>.</summary>
    public static Type? EnvelopeDataOf(Type type) => EnvelopeData.GetOrAdd(type, static t =>
    {
        for (var current = t; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(ApiResponse<>))
            {
                return current.GetGenericArguments()[0];
            }
        }

        return null;
    });

    /// <summary>
    /// The JSON names of the members an application's own envelope type (derived from <c>ApiResponse&lt;T&gt;</c>) adds
    /// to the envelope: the runtime writes such a type as it is, those members included. Empty for anything else.
    /// </summary>
    public static IReadOnlyList<string> OwnEnvelopeMembers(Type type, JsonSerializerOptions json)
    {
        if (EnvelopeDataOf(type) is not { } data || type == typeof(ApiResponse<>).MakeGenericType(data))
        {
            return [];
        }

        var inherited = json.GetTypeInfo(typeof(ApiResponse<>).MakeGenericType(data)).Properties
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        return [.. json.GetTypeInfo(type).Properties.Select(p => p.Name).Where(name => !inherited.Contains(name))];
    }
}
