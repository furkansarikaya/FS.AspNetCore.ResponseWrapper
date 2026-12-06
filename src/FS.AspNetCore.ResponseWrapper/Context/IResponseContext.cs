using FS.AspNetCore.ResponseWrapper.Models;

namespace FS.AspNetCore.ResponseWrapper.Context;

/// <summary>
/// Per-request envelope values that any code running in the request (controllers, services, handlers)
/// can set without changing the returned DTO. Resolve it from DI (scoped) or with
/// <c>HttpContext.GetResponseContext()</c>.
/// </summary>
/// <remarks>
/// Precedence for each envelope field, highest first: explicit result values, this context,
/// <see cref="IHasStatusCode"/>/<see cref="IHasMessage"/>/<see cref="IHasMetadata"/> on the returned object.
/// Values set after the response envelope has been composed are ignored and logged.
/// </remarks>
public interface IResponseContext
{
    /// <summary>Human-readable message for the envelope's <c>message</c> field.</summary>
    string? Message { get; set; }

    /// <summary>Application status code for the envelope's <c>statusCode</c> field.</summary>
    string? StatusCode { get; set; }

    /// <summary>Entries merged into <c>metadata.additional</c>.</summary>
    IDictionary<string, object?> Metadata { get; }

    /// <summary>Paging values for <c>metadata.pagination</c>, for responses that return a plain list.</summary>
    PaginationMetadata? Pagination { get; set; }

    /// <summary>Whether the envelope for this request has already been composed.</summary>
    bool IsCompleted { get; }
}
