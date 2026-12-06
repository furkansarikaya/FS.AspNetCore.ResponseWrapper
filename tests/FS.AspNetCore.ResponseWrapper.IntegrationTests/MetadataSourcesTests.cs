using System.Net;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Extensibility;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

/// <summary>
/// <c>metadata.query</c> (<see cref="ResponseWrapperOptions.EnableQueryStatistics"/>) and <see cref="IMetadataProvider"/>
/// values in <c>metadata.additional</c>, as a client receives them.
/// </summary>
public sealed class MetadataSourcesTests
{
    [Fact]
    public async Task QueryStatistics_DocumentedStats_AreWrittenAsMetadataQuery()
    {
        await using var app = await StartWithStatsAsync(new Dictionary<string, object>
        {
            ["QueriesCount"] = 3,
            ["ExecutionTimeMs"] = 12L,
            ["CacheHits"] = 1,
            ["CacheMisses"] = 2,
            ["ExecutedQueries"] = new[] { "SELECT ..." },
        });

        var response = await app.GetAsync("/stats");

        Query(response).GetRawText().ShouldBe(
            """{"databaseQueriesCount":3,"databaseExecutionTimeMs":12,"cacheHits":1,"cacheMisses":2,"executedQueries":["SELECT ..."]}""");
    }

    [Fact]
    public async Task QueryStatistics_WithoutExecutedQueries_OmitsTheFieldInsteadOfWritingNull()
    {
        await using var app = await StartWithStatsAsync(new Dictionary<string, object> { ["QueriesCount"] = 1 });

        var response = await app.GetAsync("/stats");

        Query(response).TryGetProperty("executedQueries", out _).ShouldBeFalse();
        response.Body.ShouldNotContain("null");
    }

    [Fact]
    public async Task QueryStatistics_MissingEntriesAndOtherQueryCollection_AreZeroAndNull()
    {
        await using var app = await StartWithStatsAsync(new Dictionary<string, object>
        {
            ["QueriesCount"] = (short)4,
            ["ExecutedQueries"] = new List<string> { "SELECT ..." },
        });

        var response = await app.GetAsync("/stats");

        Query(response).GetRawText().ShouldBe(
            """{"databaseQueriesCount":4,"databaseExecutionTimeMs":0,"cacheHits":0,"cacheMisses":0}""");
    }

    [Fact]
    public async Task QueryStatistics_CountAboveInt32Max_DoesNotFailTheRequest()
    {
        await using var app = await StartWithStatsAsync(new Dictionary<string, object>
        {
            ["QueriesCount"] = 3_000_000_000L,
            ["CacheHits"] = -3_000_000_000L,
            ["ExecutionTimeMs"] = double.MaxValue,
            ["CacheMisses"] = double.NaN,
        });

        var response = await app.GetAsync("/stats");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Query(response).GetRawText().ShouldBe(
            $$"""{"databaseQueriesCount":{{int.MaxValue}},"databaseExecutionTimeMs":{{long.MaxValue}},"cacheHits":{{int.MinValue}},"cacheMisses":0}""");
    }

    [Fact]
    public async Task QueryStatistics_NonNumericValue_DoesNotFailTheRequest()
    {
        await using var app = await StartWithStatsAsync(new Dictionary<string, object>
        {
            ["QueriesCount"] = "many",
            ["ExecutionTimeMs"] = DateTime.UnixEpoch,
        });

        var response = await app.GetAsync("/stats");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Query(response).GetProperty("databaseQueriesCount").GetInt32().ShouldBe(0);
        Query(response).GetProperty("databaseExecutionTimeMs").GetInt64().ShouldBe(0);
    }

    [Fact]
    public async Task QueryStatistics_ItemNotADictionary_OmitsQuery()
    {
        await using var app = await TestApp.StartAsync(
            o => o.EnableQueryStatistics = true,
            endpoints: e => e.MapGet("/stats", (HttpContext context) =>
            {
                context.Items["QueryStats"] = "3 queries";
                return new UserDto(1, "Ada");
            }).WithResponseWrapper());

        var response = await app.GetAsync("/stats");

        response.Json.GetProperty("metadata").TryGetProperty("query", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task MetadataProvider_WithoutName_IsSkipped()
    {
        await using var app = await TestApp.StartAsync(o =>
        {
            o.MetadataProviders.Add(new NamedProvider(" ", new() { ["region"] = "eu" }));
            o.MetadataProviders.Add(new StaticMetadataProvider());
        });

        var response = await app.GetAsync("/api/users/5");

        response.Json.GetProperty("metadata").GetProperty("additional").GetRawText().ShouldBe("""{"static_region":"eu"}""");
    }

    [Fact]
    public async Task MetadataProvider_ReturningNull_AddsNothing()
    {
        await using var app = await TestApp.StartAsync(o => o.MetadataProviders.Add(new NamedProvider("none", values: null)));

        var response = await app.GetAsync("/api/users/5");

        response.Json.GetProperty("metadata").TryGetProperty("additional", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task MetadataProvider_Throwing_IsSkippedAndOthersStillRun()
    {
        await using var app = await TestApp.StartAsync(o =>
        {
            o.MetadataProviders.Add(new ThrowingProvider());
            o.MetadataProviders.Add(new StaticMetadataProvider());
        });

        var response = await app.GetAsync("/api/users/5");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Json.GetProperty("metadata").GetProperty("additional").GetRawText().ShouldBe("""{"static_region":"eu"}""");
    }

    [Fact]
    public async Task ResponseContextPagination_ForPlainList_IsWrittenAsMetadataPagination()
    {
        await using var app = await TestApp.StartAsync(endpoints: e => e.MapGet("/list", (HttpContext context) =>
        {
            context.GetResponseContext().Pagination = new PaginationMetadata { Page = 2, PageSize = 1, TotalPages = 3, TotalItems = 3 };
            return new[] { new UserDto(1, "Ada") };
        }).WithResponseWrapper());

        var response = await app.GetAsync("/list");

        response.Json.GetProperty("data")[0].GetProperty("name").GetString().ShouldBe("Ada");
        var pagination = response.Json.GetProperty("metadata").GetProperty("pagination");
        pagination.GetProperty("page").GetInt32().ShouldBe(2);
        pagination.GetProperty("totalItems").GetInt64().ShouldBe(3);
    }

    private static JsonElement Query(TestResponse response) => response.Json.GetProperty("metadata").GetProperty("query");

    private static Task<TestApp> StartWithStatsAsync(Dictionary<string, object> stats) =>
        TestApp.StartAsync(
            o => o.EnableQueryStatistics = true,
            endpoints: e => e.MapGet("/stats", (HttpContext context) =>
            {
                context.Items["QueryStats"] = stats;
                return new UserDto(1, "Ada");
            }).WithResponseWrapper());

    private sealed class NamedProvider(string name, Dictionary<string, object>? values) : IMetadataProvider
    {
        public string Name => name;

        public Task<Dictionary<string, object>?> GetMetadataAsync(HttpContext context) => Task.FromResult(values);
    }

    private sealed class ThrowingProvider : IMetadataProvider
    {
        public string Name => "broken";

        public Task<Dictionary<string, object>?> GetMetadataAsync(HttpContext context) =>
            throw new InvalidOperationException("provider failed");
    }
}
