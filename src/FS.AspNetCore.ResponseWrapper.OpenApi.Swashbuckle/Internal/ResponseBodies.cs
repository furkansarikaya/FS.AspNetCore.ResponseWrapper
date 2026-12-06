using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;

/// <summary>
/// How the runtime treats a declared response type. The other OpenAPI add-ons carry the same rules.
/// </summary>
internal static class ResponseBodies
{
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
}
