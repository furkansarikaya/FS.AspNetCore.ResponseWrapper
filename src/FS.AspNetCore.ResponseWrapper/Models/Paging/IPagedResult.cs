namespace FS.AspNetCore.ResponseWrapper.Models.Paging;

/// <summary>
/// Paging information exposed by a page of results. Returning a type that implements
/// <see cref="IPagedResult{T}"/> makes ResponseWrapper move these values to <c>metadata.pagination</c>
/// and return only the items in <c>data.items</c>.
/// </summary>
public interface IPagedResult
{
    /// <summary>Current page number.</summary>
    int Page { get; }

    /// <summary>Maximum number of items per page.</summary>
    int PageSize { get; }

    /// <summary>Total number of pages.</summary>
    int TotalPages { get; }

    /// <summary>Total number of items across all pages.</summary>
    long TotalItems { get; }

    /// <summary>Whether a page exists after the current one.</summary>
    bool HasNextPage { get; }

    /// <summary>Whether a page exists before the current one.</summary>
    bool HasPreviousPage { get; }
}

/// <summary>
/// A page of <typeparamref name="T"/> items with its paging information.
/// </summary>
public interface IPagedResult<out T> : IPagedResult
{
    /// <summary>Items on the current page.</summary>
    IEnumerable<T> Items { get; }
}
