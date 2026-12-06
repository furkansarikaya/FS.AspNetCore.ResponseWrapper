using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Context;

/// <summary>
/// Access to the per-request <see cref="IResponseContext"/> from an <see cref="HttpContext"/>.
/// </summary>
public static class HttpContextResponseExtensions
{
    /// <summary>
    /// Returns the request's <see cref="IResponseContext"/>. Requires <c>AddResponseWrapper()</c>.
    /// </summary>
    public static IResponseContext GetResponseContext(this HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        return httpContext.RequestServices.GetRequiredService<IResponseContext>();
    }
}
