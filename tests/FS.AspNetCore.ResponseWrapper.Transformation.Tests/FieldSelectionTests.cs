using System.Net;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Transformation.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Tests;

/// <summary>?fields= selection, applied to the JSON the host would have written.</summary>
public sealed class FieldSelectionTests
{
    private static Task<TestApp> StartAsync(
        Action<TransformationOptions>? configure = null,
        Action<ResponseWrapperOptions>? configureWrapper = null,
        Action<IServiceCollection>? configureServices = null) =>
        TestApp.StartAsync(
            o =>
            {
                o.EnableFieldSelection = true;
                configure?.Invoke(o);
            },
            configureWrapper,
            configureServices);

    private static string[] Names(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];

    [Fact]
    public async Task Fields_TopLevelFields_ReturnsOnlyThoseFields()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer?fields=id,name");

        Names(response.Data).ShouldBe(["id", "name"]);
        response.Data.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task Fields_PolymorphicDeclaredType_KeepsTypeDiscriminator()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/shape?fields=radius");

        response.Data.GetRawText().ShouldBe("""{"$type":"circle","radius":2}""");
    }

    [Fact]
    public async Task Fields_NestedPath_SelectsInsideNestedObject()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer?fields=id,address.city");

        Names(response.Data).ShouldBe(["id", "address"]);
        Names(response.Data.GetProperty("address")).ShouldBe(["city"]);
    }

    [Theory]
    [InlineData("address.city,address")]
    [InlineData("address,address.city")]
    public async Task Fields_ParentAndChildPath_KeepsWholeParent(string fields)
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer?fields=" + fields);

        Names(response.Data.GetProperty("address")).ShouldBe(["city", "street", "postalCode"]);
    }

    [Fact]
    public async Task Fields_TwoChildPathsOfOneParent_KeepsBoth()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer?fields=address.city,address.street");

        Names(response.Data.GetProperty("address")).ShouldBe(["city", "street"]);
    }

    [Fact]
    public async Task Fields_ListResponse_AppliesToEveryItem()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customers?fields=name");

        response.Data.GetArrayLength().ShouldBe(2);
        Names(response.Data[0]).ShouldBe(["name"]);
        response.Data[1].GetProperty("name").GetString().ShouldBe("Grace");
    }

    [Fact]
    public async Task Fields_PathThroughNestedList_AppliesToEveryElement()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/wallet?fields=cards.holder");

        var cards = response.Data.GetProperty("cards");
        Names(cards[0]).ShouldBe(["holder"]);
        cards[1].GetProperty("holder").GetString().ShouldBe("Grace");
    }

    [Fact]
    public async Task Fields_PagedResult_SelectsItemsAndKeepsPaginationMetadata()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/paged?fields=id");

        var items = response.Data.GetProperty("items");
        items.GetArrayLength().ShouldBe(2);
        Names(items[0]).ShouldBe(["id"]);
        Names(response.Data).ShouldBe(["items"]);
        var pagination = response.Json.GetProperty("metadata").GetProperty("pagination");
        pagination.GetProperty("totalPages").GetInt32().ShouldBe(5);
        pagination.GetProperty("hasNextPage").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Fields_DuckTypedPage_SelectsItemsAndKeepsPaginationMetadata()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/duck-paged?fields=name");

        Names(response.Data.GetProperty("items")[0]).ShouldBe(["name"]);
        response.Json.GetProperty("metadata").GetProperty("pagination").GetProperty("page").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task Fields_MappedPage_SelectsItemsAndKeepsPaginationMetadata()
    {
        await using var app = await StartAsync(configureWrapper: o => o.MapPagination<ExternalPage, Customer>(
            p => p.Rows,
            p => new PaginationMetadata { Page = p.Number, PageSize = 1, TotalPages = 9, TotalItems = 9 }));

        var response = await app.GetAsync("/api/external-page?fields=email");

        Names(response.Data.GetProperty("items")[0]).ShouldBe(["email"]);
        response.Json.GetProperty("metadata").GetProperty("pagination").GetProperty("page").GetInt32().ShouldBe(4);
    }

    [Fact]
    public async Task Fields_SelectedMaskedField_StaysMasked()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer?fields=email,address.postalCode");

        response.Data.GetProperty("email").GetString().ShouldBe("a***@example.com");
        response.Data.GetProperty("address").GetProperty("postalCode").GetString().ShouldBe("***Y4");
    }

    [Fact]
    public async Task Fields_UnknownField_IsIgnored()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer?fields=id,doesNotExist,address.nope");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Names(response.Data).ShouldBe(["id", "address"]);
        Names(response.Data.GetProperty("address")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Fields_DifferentCase_MatchesSerializedName()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer?fields=ID,Address.CITY");

        Names(response.Data).ShouldBe(["id", "address"]);
        Names(response.Data.GetProperty("address")).ShouldBe(["city"]);
    }

    [Fact]
    public async Task Fields_HostNamingPolicy_MatchesSerializedNames()
    {
        await using var app = await StartAsync(configureServices: s =>
            s.Configure<MvcJsonOptions>(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower));

        var response = await app.GetAsync("/api/customer?fields=postal_code,address.postal_code");

        Names(response.Data).ShouldBe(["address"]);
        Names(response.Data.GetProperty("address")).ShouldBe(["postal_code"]);
    }

    [Fact]
    public async Task Fields_SubPathOnPrimitiveOrNull_KeepsValue()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer-without-address?fields=name.first,address.city,tags.x");

        response.Data.GetProperty("name").GetString().ShouldBe("Ada");
        response.Data.GetProperty("address").ValueKind.ShouldBe(JsonValueKind.Null);
        response.Data.GetProperty("tags")[0].GetString().ShouldBe("math");
    }

    [Fact]
    public async Task Fields_RepeatedParameter_CombinesSelections()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer?fields=id&fields=name");

        Names(response.Data).ShouldBe(["id", "name"]);
    }

    [Fact]
    public async Task Fields_PrimitiveData_IsReturnedUnchanged()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/text?fields=id");

        response.Data.GetString().ShouldBe("plain");
    }

    [Fact]
    public async Task Fields_EmptyValue_ReturnsAllFields()
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer?fields=");

        Names(response.Data).ShouldBe(["id", "name", "email", "password", "address", "tags"]);
    }

    [Fact]
    public async Task Fields_SelectionDisabled_ReturnsAllFields()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/customer?fields=id");

        Names(response.Data).ShouldBe(["id", "name", "email", "password", "address", "tags"]);
    }

    [Fact]
    public async Task Fields_CustomParameterName_IsUsed()
    {
        await using var app = await StartAsync(o => o.FieldSelectionParameterName = "select");

        var response = await app.GetAsync("/api/customer?select=id&fields=name");

        Names(response.Data).ShouldBe(["id"]);
    }

    [Fact]
    public async Task Fields_MoreThanMaxFields_Returns400()
    {
        await using var app = await StartAsync(o => o.MaxSelectedFields = 2);

        var response = await app.GetAsync("/api/customer?fields=id,name,email");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("message").GetString()!.ShouldContain("at most 2");
    }

    [Fact]
    public async Task Fields_DeeperThanMaxDepth_Returns400()
    {
        await using var app = await StartAsync(o => o.MaxFieldDepth = 2);

        var response = await app.GetAsync("/api/customer?fields=a.b.c");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("message").GetString()!.ShouldContain("2 levels");
    }

    [Theory]
    [InlineData("id,,name")]
    [InlineData("address..city")]
    [InlineData(".id")]
    [InlineData("id.")]
    [InlineData("first name")]
    public async Task Fields_MalformedList_Returns400(string fields)
    {
        await using var app = await StartAsync();

        var response = await app.GetAsync("/api/customer?fields=" + Uri.EscapeDataString(fields));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("statusCode").GetString().ShouldBe("BAD_REQUEST");
    }

    [Theory]
    [InlineData(0, 5, "fields")]
    [InlineData(10, 0, "fields")]
    [InlineData(10, 5, " ")]
    public void Options_InvalidValues_FailValidation(int maxFields, int maxDepth, string parameterName)
    {
        var services = new ServiceCollection();
        services.AddResponseWrapperTransformation(o =>
        {
            o.MaxSelectedFields = maxFields;
            o.MaxFieldDepth = maxDepth;
            o.FieldSelectionParameterName = parameterName;
        });
        using var provider = services.BuildServiceProvider();

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<TransformationOptions>>().Value);
    }
}
