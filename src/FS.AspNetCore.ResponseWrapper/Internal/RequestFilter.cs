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
    public static bool IsExcluded(HttpContext httpContext, ResponseWrapperOptions options)
    {
        var path = httpContext.Request.Path;
        foreach (var excluded in options.ExcludedPaths)
        {
            if (path.StartsWithSegments(excluded, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return httpContext.GetEndpoint()?.Metadata.GetMetadata<SkipApiResponseWrapperAttribute>() is not null;
    }
}
