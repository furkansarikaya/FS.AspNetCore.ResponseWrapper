using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Request-level exclusion rules shared by the success and error paths.
/// </summary>
internal static class RequestFilter
{
    /// <summary>
    /// A request is excluded when its path is under an excluded prefix (whole segments, case-insensitive)
    /// or its endpoint carries <see cref="SkipApiResponseWrapperAttribute"/>.
    /// </summary>
    public static bool IsExcluded(HttpContext httpContext, ResponseWrapperOptions options) =>
        IsExcluded(httpContext.Request.Path, httpContext.GetEndpoint(), options);

    /// <summary>Same rules for an explicit path and endpoint (the exception handler sees the cleared originals).</summary>
    public static bool IsExcluded(PathString path, Endpoint? endpoint, ResponseWrapperOptions options)
    {
        foreach (var excluded in options.ExcludedPaths)
        {
            if (path.StartsWithSegments(excluded, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return endpoint?.Metadata.GetMetadata<SkipApiResponseWrapperAttribute>() is not null;
    }

    /// <summary>Whether <paramref name="type"/> is, or derives from, one of <see cref="ResponseWrapperOptions.ExcludedTypes"/>.</summary>
    public static bool IsExcludedType(Type type, ResponseWrapperOptions options)
    {
        foreach (var excluded in options.ExcludedTypes)
        {
            if (excluded.IsAssignableFrom(type))
            {
                return true;
            }
        }

        return false;
    }
}
