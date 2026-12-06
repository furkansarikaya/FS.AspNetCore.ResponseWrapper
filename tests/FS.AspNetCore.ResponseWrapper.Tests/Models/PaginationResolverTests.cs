using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Tests.Models;

/// <summary>Runtime page detection: the shapes the strict duck typing accepts and rejects, and metadata-only pages.</summary>
public sealed class PaginationResolverTests
{
    public sealed record Item(int Id);

    public sealed class MetadataOnlyPage : IPagedResult
    {
        public int Page { get; init; } = 2;
        public int PageSize { get; init; } = 10;
        public int TotalPages { get; init; } = 3;
        public long TotalItems { get; init; } = 25;
        public bool HasNextPage { get; init; } = true;
        public bool HasPreviousPage { get; init; } = true;
    }

    public sealed class DuckPage<TItems>
    {
        public TItems Items { get; init; } = default!;
        public int Page { get; init; } = 1;
        public int PageSize { get; init; } = 10;
        public int TotalPages { get; init; } = 1;
        public int TotalItems { get; init; } = 1;
        public bool HasNextPage { get; init; }
        public bool HasPreviousPage { get; init; }
    }

    public sealed class DuckPageWithLongPages
    {
        public List<Item> Items { get; init; } = [];
        public int Page { get; init; }
        public int PageSize { get; init; }
        public long TotalPages { get; init; }
        public long TotalItems { get; init; }
        public bool HasNextPage { get; init; }
        public bool HasPreviousPage { get; init; }
    }

    [Fact]
    public void TryResolve_MetadataOnlyPage_KeepsObjectAndReadsPaging()
    {
        var page = new MetadataOnlyPage();

        var resolved = Resolver().TryResolve(page, out var data, out var pagination);

        resolved.ShouldBeTrue();
        data.ShouldBeSameAs(page);
        pagination.Page.ShouldBe(2);
        pagination.TotalItems.ShouldBe(25);
        pagination.HasNextPage.ShouldBeTrue();
    }

    [Fact]
    public void TryResolve_DuckPageWithNullItems_WritesEmptyItems()
    {
        var page = new DuckPage<List<Item>?> { Items = null };

        var resolved = Resolver().TryResolve(page, out var data, out var pagination);

        resolved.ShouldBeTrue();
        ((CleanPagedResult<Item>)data).Items.ShouldBeEmpty();
        pagination.TotalItems.ShouldBe(1);
    }

    [Fact]
    public void TryResolve_DuckPageDeclaringIEnumerable_IsAPage()
    {
        var page = new DuckPage<IEnumerable<Item>> { Items = [new Item(1)] };

        var resolved = Resolver().TryResolve(page, out var data, out _);

        resolved.ShouldBeTrue();
        ((CleanPagedResult<Item>)data).Items.ShouldBe([new Item(1)]);
    }

    [Theory]
    [InlineData(typeof(DuckPage<string>))]
    [InlineData(typeof(DuckPage<int>))]
    [InlineData(typeof(DuckPageWithLongPages))]
    public void TryResolve_ShapeThatIsNotAStrictPage_IsLeftUnchanged(Type type)
    {
        var value = Activator.CreateInstance(type)!;

        var resolved = Resolver().TryResolve(value, out var data, out _);

        resolved.ShouldBeFalse();
        data.ShouldBeSameAs(value);
    }

    private static PaginationResolver Resolver() => new(Options.Create(new ResponseWrapperOptions()));
}
