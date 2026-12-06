# Pagination

When an action returns a page, the wrapper keeps the items in `data.items` and moves the paging values to
`metadata.pagination`:

```csharp
[HttpGet]
public PagedResult<Product> List(int page = 1) => catalog.GetPage(page, pageSize: 2);
```

```json
{
  "success": true,
  "data": {
    "items": [{ "id": 1, "name": "Keyboard" }, { "id": 2, "name": "Mouse" }]
  },
  "metadata": {
    "requestId": "0HNQJMBO1BC0J:00000001",
    "timestamp": "2026-12-06T16:06:50.862082Z",
    "executionTimeMs": 3,
    "version": "1.0",
    "correlationId": "a235cbf89b698d56cdd9448038a5c930",
    "path": "/api/users",
    "method": "GET",
    "pagination": {
      "page": 2,
      "pageSize": 2,
      "totalPages": 3,
      "totalItems": 6,
      "hasNextPage": true,
      "hasPreviousPage": true
    }
  }
}
```

Only the **root** object is examined. A page nested inside another object is serialized as it is.

## How a page is recognised

In this order, decided once per type:

| # | The root type | `data` becomes |
|---|---|---|
| 1 | is registered with `options.MapPagination<TSource, TItem>(...)` | `{ items }` from the mapping |
| 2 | implements `IPagedResult<T>` | `{ items }` |
| 3 | implements only the non-generic `IPagedResult` | the object unchanged (metadata only) |
| 4 | has the exact duck-typed shape (below) and `EnableDuckTypedPagination` is on | `{ items }` |

Set `EnablePaginationMetadata = false` to turn page detection off: pages are serialized unchanged. Pagination set
explicitly through `IResponseContext.Pagination` (below) is still written.

`data` of a recognised page is a `CleanPagedResult<T>` (namespace `FS.AspNetCore.ResponseWrapper.Models.Paging`) whose only
property is `Items`. You see that type only in an `AfterPagination` response transformer
(see [The envelope](envelope.md#iresponsetransformer--replace-data-before-it-is-wrapped)).

### `IPagedResult<T>` and `PagedResult<T>`

Namespace `FS.AspNetCore.ResponseWrapper.Models.Paging`.

```csharp
public interface IPagedResult
{
    int Page { get; }
    int PageSize { get; }
    int TotalPages { get; }
    long TotalItems { get; }
    bool HasNextPage { get; }
    bool HasPreviousPage { get; }
}

public interface IPagedResult<out T> : IPagedResult
{
    IEnumerable<T> Items { get; }
}
```

`PagedResult<T>` is a ready-made implementation:

```csharp
var page = new PagedResult<Product>
{
    Items = products,
    Page = 2,
    PageSize = 20,
    TotalItems = total,
    TotalPages = (int)Math.Ceiling(total / 20d),
    HasNextPage = 2 * 20 < total,
    HasPreviousPage = true,
};
```

Implement `IPagedResult<T>` on your own page type when you own it:

```csharp
public sealed class ResultPage<T>(IReadOnlyList<T> items, int page, int pageSize, long total) : IPagedResult<T>
{
    public IEnumerable<T> Items => items;
    public int Page => page;
    public int PageSize => pageSize;
    public long TotalItems => total;
    public int TotalPages => (int)Math.Ceiling(total / (double)pageSize);
    public bool HasNextPage => page < TotalPages;
    public bool HasPreviousPage => page > 1;
}
```

### `MapPagination` for types you do not own

For a page type from another library (for example `X.PagedList`'s `IPagedList<T>` implementation, or your ORM's page
type), register a mapping. It is matched on the exact runtime type:

```csharp
builder.Services.AddResponseWrapper(options =>
{
    options.MapPagination<VendorPage<Product>, Product>(
        items: page => page.Results,
        pagination: page => new PaginationMetadata
        {
            Page = page.PageNumber,
            PageSize = page.PageSize,
            TotalItems = page.TotalCount,
            TotalPages = page.PageCount,
            HasNextPage = page.HasNext,
            HasPreviousPage = page.PageNumber > 1,
        });
});
```

### Duck typing

A type with no paging interface is treated as a page when its public readable properties are **exactly**:

| Property | Type |
|---|---|
| `Items` | any `IEnumerable<T>` |
| `Page` | `int` |
| `PageSize` | `int` |
| `TotalPages` | `int` |
| `TotalItems` | `int` or `long` |
| `HasNextPage` | `bool` |
| `HasPreviousPage` | `bool` |

Names are matched case-sensitively. A type with any other public property is not reshaped, so no property you return is
ever dropped. If your page type has extra properties (`SortBy`, `Filters`, ...), implement `IPagedResult<T>` or register a
`MapPagination` mapping — or keep the type as it is and let it be serialized unchanged.

Set `EnableDuckTypedPagination = false` to rely on interfaces and mappings only.

## Pagination without a page type

Set the metadata yourself through `IResponseContext`; it takes precedence over a detected page:

```csharp
[HttpGet("search")]
public IReadOnlyList<Product> Search(string q, int page, [FromServices] IResponseContext context)
{
    var (items, total) = catalog.Search(q, page, pageSize: 20);
    context.Pagination = new PaginationMetadata
    {
        Page = page,
        PageSize = 20,
        TotalItems = total,
        TotalPages = (int)Math.Ceiling(total / 20d),
        HasNextPage = page * 20 < total,
        HasPreviousPage = page > 1,
    };
    return items;
}
```

Here `data` stays the list itself.

## Field selection on pages

With the Transformation package, `?fields=` applies to each item and the page keeps `metadata.pagination`:

`GET /api/products?fields=name`

```json
{
  "success": true,
  "data": { "items": [{ "name": "Keyboard" }, { "name": "Mouse" }] },
  "metadata": { "...": "...", "pagination": { "page": 1, "pageSize": 2, "totalPages": 3, "totalItems": 6, "hasNextPage": true, "hasPreviousPage": false } }
}
```

## Reading pages in a client

```ts
interface Pagination {
  page: number; pageSize: number; totalPages: number; totalItems: number;
  hasNextPage: boolean; hasPreviousPage: boolean;
}

interface ApiResponse<T> {
  success: boolean;
  data: T | null;
  message?: string;
  statusCode?: string;
  errors?: string[];
  validationErrors?: Record<string, string[]>;
  metadata: { requestId?: string; correlationId?: string; pagination?: Pagination; [key: string]: unknown };
}

const res: ApiResponse<{ items: Product[] }> = await (await fetch("/api/products?page=2")).json();
const products = res.data?.items ?? [];
const next = res.metadata.pagination?.hasNextPage;
```

## Troubleshooting

| Symptom | Cause |
|---|---|
| Paging values stay in `data` | The type has extra public properties, a property has another type (`TotalPages` as `long`), or the page is nested. Implement `IPagedResult<T>` or use `MapPagination`. |
| `metadata.pagination` present but `data` is the whole object | The type implements only the non-generic `IPagedResult`. Implement `IPagedResult<T>`. |
| `MapPagination` ignored | The mapping is matched on the exact runtime type, not on base types or interfaces. |
