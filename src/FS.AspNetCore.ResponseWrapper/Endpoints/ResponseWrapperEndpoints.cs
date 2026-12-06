using System.Reflection;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FS.AspNetCore.ResponseWrapper.Endpoints;

/// <summary>
/// Answers whether ResponseWrapper applies to an endpoint, for MVC actions and minimal API endpoints alike.
/// This is the single rule OpenAPI integrations (Swashbuckle, NSwag, Microsoft.AspNetCore.OpenApi) use to decide
/// which operations document the <c>ApiResponse&lt;T&gt;</c> envelope.
/// </summary>
public static class ResponseWrapperEndpoints
{
    /// <summary>
    /// Whether ResponseWrapper wraps the responses of the endpoint described by <paramref name="endpointMetadata"/>.
    /// </summary>
    /// <param name="endpointMetadata">
    /// The endpoint's metadata: <see cref="Endpoint.Metadata"/> at runtime, or
    /// <c>ApiDescription.ActionDescriptor.EndpointMetadata</c> in ApiExplorer-based OpenAPI generators.
    /// </param>
    /// <param name="options">The application's options (<c>IOptions&lt;ResponseWrapperOptions&gt;.Value</c>).</param>
    /// <returns>
    /// <list type="bullet">
    /// <item><c>false</c> when the metadata contains <see cref="SkipApiResponseWrapperAttribute"/>
    /// (<c>[SkipApiResponseWrapper]</c> or <c>.SkipResponseWrapper()</c>);</item>
    /// <item>minimal API endpoint: <c>true</c> when it carries <see cref="ResponseWrapperEndpointMetadata"/>
    /// (<c>.WithResponseWrapper()</c> on the endpoint or its group, or a <c>Result</c>/<c>Result&lt;T&gt;</c> return type);</item>
    /// <item>MVC action: <c>true</c> for <c>[ApiController]</c> actions, or for every action when
    /// <see cref="ResponseWrapperOptions.WrapOnlyApiControllers"/> is <c>false</c>;</item>
    /// <item>Razor page (<see cref="PageActionDescriptor"/>): never.</item>
    /// </list>
    /// </returns>
    /// <remarks>
    /// The answer is about the endpoint only. It does not look at the request path
    /// (<see cref="ResponseWrapperOptions.ExcludedPaths"/>; see <see cref="IsExcludedPath"/>), at <see cref="ResponseWrapperOptions.ExcludedTypes"/>,
    /// or at <see cref="ResponseWrapperOptions.WrapSuccessResponses"/>, <see cref="ResponseWrapperOptions.WrapErrorResponses"/>
    /// and <see cref="ResponseWrapperOptions.ErrorFormat"/>: combine it with those to decide what a given response
    /// looks like (for example, document the success schema as <c>ApiResponse&lt;T&gt;</c> only when
    /// <c>WrapSuccessResponses</c> is also <c>true</c>). A minimal API endpoint is recognized by its handler
    /// <see cref="MethodInfo"/> in the metadata; metadata without one is treated as an MVC action.
    /// </remarks>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static bool IsWrapped(IEnumerable<object> endpointMetadata, ResponseWrapperOptions options)
    {
        ArgumentNullException.ThrowIfNull(endpointMetadata);
        ArgumentNullException.ThrowIfNull(options);

        bool hasMarker = false, hasHandler = false, isMvc = false, isApiController = false, isPage = false;
        foreach (var item in endpointMetadata)
        {
            switch (item)
            {
                case SkipApiResponseWrapperAttribute:
                    return false;
                case ResponseWrapperEndpointMetadata:
                    hasMarker = true;
                    break;
                case IApiBehaviorMetadata:
                    isApiController = true;
                    break;
                case PageActionDescriptor:
                    isPage = true;
                    break;
                case ActionDescriptor:
                    isMvc = true;
                    break;
                case MethodInfo:
                    hasHandler = true;
                    break;
            }
        }

        if (isPage)
        {
            return false; // Razor pages render HTML; WrapOnlyApiControllers = false is about controllers.
        }

        if (hasHandler && !isMvc)
        {
            return hasMarker;
        }

        return isApiController || !options.WrapOnlyApiControllers;
    }

    /// <summary>Whether ResponseWrapper wraps the responses of <paramref name="endpoint"/>.</summary>
    /// <inheritdoc cref="IsWrapped(IEnumerable{object}, ResponseWrapperOptions)" path="/remarks"/>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static bool IsWrapped(Endpoint endpoint, ResponseWrapperOptions options)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return IsWrapped(endpoint.Metadata, options);
    }

    /// <summary>
    /// Whether <paramref name="path"/> is under one of <see cref="ResponseWrapperOptions.ExcludedPaths"/>: whole
    /// segments, case-insensitive, trailing slashes of an entry ignored (<c>"/health/"</c> is <c>"/health"</c>). The entry
    /// <c>"/"</c> matches the root path only.
    /// </summary>
    /// <param name="path">A request path, such as <c>HttpRequest.Path</c> or <c>"/" + ApiDescription.RelativePath</c>.</param>
    /// <param name="options">The application's options (<c>IOptions&lt;ResponseWrapperOptions&gt;.Value</c>).</param>
    /// <returns><c>true</c> when responses for <paramref name="path"/> are never wrapped.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <c>null</c>.</exception>
    public static bool IsExcludedPath(PathString path, ResponseWrapperOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var value = (path.Value ?? string.Empty).AsSpan();
        foreach (var excluded in options.ExcludedPaths)
        {
            if (string.IsNullOrEmpty(excluded))
            {
                continue;
            }

            var prefix = excluded.AsSpan().TrimEnd('/');
            if (prefix.IsEmpty)
            {
                prefix = "/"; // "/" itself: the root path only, as PathString.StartsWithSegments matches it.
            }

            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && (value.Length == prefix.Length || value[prefix.Length] == '/'))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The item type of a response type that ResponseWrapper treats as a page, so OpenAPI integrations can document
    /// <c>data</c> as <c>{ items: TItem[] }</c> exactly as the runtime writes it.
    /// </summary>
    /// <param name="responseType">The type an endpoint returns (the <c>T</c> of the success response).</param>
    /// <param name="options">The application's options (<c>IOptions&lt;ResponseWrapperOptions&gt;.Value</c>).</param>
    /// <returns>
    /// The item type for a <see cref="ResponseWrapperOptions.MapPagination{TSource,TItem}"/> source, an
    /// <see cref="Models.Paging.IPagedResult{T}"/> or a strict duck-typed page (when
    /// <see cref="ResponseWrapperOptions.EnableDuckTypedPagination"/> is on); <see langword="null"/> when the type is not
    /// reshaped (including a metadata-only <see cref="Models.Paging.IPagedResult"/>) or
    /// <see cref="ResponseWrapperOptions.EnablePaginationMetadata"/> is off.
    /// </returns>
    /// <remarks>Uses reflection; meant for document generation, not for per-request code.</remarks>
    public static Type? GetPageItemType(Type responseType, ResponseWrapperOptions options)
    {
        ArgumentNullException.ThrowIfNull(responseType);
        ArgumentNullException.ThrowIfNull(options);
        return Internal.PaginationResolver.GetItemType(responseType, options);
    }
}
