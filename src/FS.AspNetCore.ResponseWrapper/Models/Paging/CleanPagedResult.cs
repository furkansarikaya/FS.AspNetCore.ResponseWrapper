namespace FS.AspNetCore.ResponseWrapper.Models.Paging;

/// <summary>
/// The <c>data</c> shape of a paged response: only the items, paging values live in <c>metadata.pagination</c>.
/// </summary>
public sealed class CleanPagedResult<T>
{
    /// <summary>Items on the current page.</summary>
    public required IEnumerable<T> Items { get; init; }
}
