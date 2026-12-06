namespace FS.AspNetCore.ResponseWrapper.Models;

/// <summary>
/// Paging information returned in <c>metadata.pagination</c> when the response data is a page of items.
/// </summary>
public sealed class PaginationMetadata
{
    /// <summary>Current page number (1-based by convention).</summary>
    public int Page { get; set; }

    /// <summary>Maximum number of items per page.</summary>
    public int PageSize { get; set; }

    /// <summary>Total number of pages.</summary>
    public int TotalPages { get; set; }

    /// <summary>Total number of items across all pages.</summary>
    public long TotalItems { get; set; }

    /// <summary>Whether a page exists after the current one.</summary>
    public bool HasNextPage { get; set; }

    /// <summary>Whether a page exists before the current one.</summary>
    public bool HasPreviousPage { get; set; }
}
