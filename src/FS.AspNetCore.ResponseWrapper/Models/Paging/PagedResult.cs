namespace FS.AspNetCore.ResponseWrapper.Models.Paging;

/// <summary>
/// Ready-made page of items. Returned from an action, it is wrapped as
/// <c>data: { items: [...] }</c> with paging values in <c>metadata.pagination</c>.
/// </summary>
public class PagedResult<T> : IPagedResult<T>
{
    /// <summary>Items on the current page.</summary>
    public List<T> Items { get; set; } = [];

    /// <inheritdoc />
    public int Page { get; set; }

    /// <inheritdoc />
    public int PageSize { get; set; }

    /// <inheritdoc />
    public int TotalPages { get; set; }

    /// <inheritdoc />
    public long TotalItems { get; set; }

    /// <inheritdoc />
    public bool HasNextPage { get; set; }

    /// <inheritdoc />
    public bool HasPreviousPage { get; set; }

    IEnumerable<T> IPagedResult<T>.Items => Items;
}
