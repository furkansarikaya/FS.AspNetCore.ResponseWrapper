using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Writes a composed envelope with the status (and <c>Location</c>) of the result it replaces, using the
/// application's minimal API <c>JsonOptions</c>.
/// </summary>
internal sealed class EnvelopeHttpResult(object envelope, int statusCode, string? location)
    : IResult, IStatusCodeHttpResult, IValueHttpResult
{
    public int? StatusCode => statusCode;

    public object? Value => envelope;

    public Task ExecuteAsync(HttpContext httpContext) => WriteAsync(httpContext, envelope, statusCode, location);

    public static Task WriteAsync(HttpContext httpContext, object envelope, int statusCode, string? location = null)
    {
        httpContext.Response.StatusCode = statusCode;
        if (location is not null)
        {
            httpContext.Response.Headers.Location = location;
        }

        return httpContext.Response.WriteAsJsonAsync(envelope, envelope.GetType(), httpContext.RequestAborted);
    }
}

/// <summary>Writes an error through <see cref="ErrorResponseWriter"/> in an explicit format.</summary>
internal sealed class ErrorHttpResult(ErrorResponseWriter writer, ErrorDescriptor error, ErrorResponseFormat format)
    : IResult, IStatusCodeHttpResult
{
    public int? StatusCode => error.HttpStatus;

    public Task ExecuteAsync(HttpContext httpContext) =>
        writer.WriteAsync(httpContext, error, overrides: null, exception: null, format);
}
