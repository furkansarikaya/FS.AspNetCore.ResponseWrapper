using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;

namespace FS.AspNetCore.ResponseWrapper.Tests.Endpoints;

public sealed class PageItemTypeTests
{
    public sealed record Item(int Id);

    public sealed class DuckPage
    {
        public List<Item> Items { get; init; } = [];
        public int Page { get; init; }
        public int PageSize { get; init; }
        public int TotalPages { get; init; }
        public long TotalItems { get; init; }
        public bool HasNextPage { get; init; }
        public bool HasPreviousPage { get; init; }
    }

    public sealed class DuckPageWithSummary
    {
        public List<Item> Items { get; init; } = [];
        public int Page { get; init; }
        public int PageSize { get; init; }
        public int TotalPages { get; init; }
        public long TotalItems { get; init; }
        public bool HasNextPage { get; init; }
        public bool HasPreviousPage { get; init; }
        public string? Summary { get; init; }
    }

    public sealed record ExternalPage(IReadOnlyList<Item> Rows, int Number, long Count);

    public sealed class MetadataOnlyPage : IPagedResult
    {
        public int Page { get; init; }
        public int PageSize { get; init; }
        public int TotalPages { get; init; }
        public long TotalItems { get; init; }
        public bool HasNextPage { get; init; }
        public bool HasPreviousPage { get; init; }
    }

    [Fact]
    public void GetPageItemType_PagedResultOfT_ReturnsItemType()
    {
        var options = new ResponseWrapperOptions();

        var itemType = ResponseWrapperEndpoints.GetPageItemType(typeof(PagedResult<Item>), options);

        itemType.ShouldBe(typeof(Item));
    }

    [Fact]
    public void GetPageItemType_DeclaredPagedResultInterface_ReturnsItemType()
    {
        // ActionResult<IPagedResult<Item>> returning a PagedResult<Item>: the runtime writes { items } like any page.
        var options = new ResponseWrapperOptions();

        var itemType = ResponseWrapperEndpoints.GetPageItemType(typeof(IPagedResult<Item>), options);

        itemType.ShouldBe(typeof(Item));
    }

    [Fact]
    public void GetPageItemType_StrictDuckTypedPage_ReturnsItemType()
    {
        var options = new ResponseWrapperOptions();

        var itemType = ResponseWrapperEndpoints.GetPageItemType(typeof(DuckPage), options);

        itemType.ShouldBe(typeof(Item));
    }

    [Fact]
    public void GetPageItemType_DuckShapeWithExtraProperty_ReturnsNull()
    {
        var options = new ResponseWrapperOptions();

        var itemType = ResponseWrapperEndpoints.GetPageItemType(typeof(DuckPageWithSummary), options);

        itemType.ShouldBeNull();
    }

    [Fact]
    public void GetPageItemType_DuckTypingDisabled_ReturnsNull()
    {
        var options = new ResponseWrapperOptions { EnableDuckTypedPagination = false };

        var itemType = ResponseWrapperEndpoints.GetPageItemType(typeof(DuckPage), options);

        itemType.ShouldBeNull();
    }

    [Fact]
    public void GetPageItemType_MappedType_ReturnsMappedItemType()
    {
        var options = new ResponseWrapperOptions();
        options.MapPagination<ExternalPage, Item>(p => p.Rows, p => new PaginationMetadata { Page = p.Number, TotalItems = p.Count });

        var itemType = ResponseWrapperEndpoints.GetPageItemType(typeof(ExternalPage), options);

        itemType.ShouldBe(typeof(Item));
    }

    [Fact]
    public void GetPageItemType_MetadataOnlyPage_ReturnsNull()
    {
        var options = new ResponseWrapperOptions();

        var itemType = ResponseWrapperEndpoints.GetPageItemType(typeof(MetadataOnlyPage), options);

        itemType.ShouldBeNull();
    }

    [Fact]
    public void GetPageItemType_PaginationMetadataDisabled_ReturnsNull()
    {
        var options = new ResponseWrapperOptions { EnablePaginationMetadata = false };

        var itemType = ResponseWrapperEndpoints.GetPageItemType(typeof(PagedResult<Item>), options);

        itemType.ShouldBeNull();
    }

    [Fact]
    public void GetPageItemType_PlainType_ReturnsNull()
    {
        var options = new ResponseWrapperOptions();

        var itemType = ResponseWrapperEndpoints.GetPageItemType(typeof(Item), options);

        itemType.ShouldBeNull();
    }

    [Fact]
    public void GetPageItemType_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => ResponseWrapperEndpoints.GetPageItemType(null!, new ResponseWrapperOptions()));
        Should.Throw<ArgumentNullException>(() => ResponseWrapperEndpoints.GetPageItemType(typeof(Item), null!));
    }
}
