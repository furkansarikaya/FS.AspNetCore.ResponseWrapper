using System.Net;
using System.Net.Http.Headers;
using FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests;

/// <summary>ETag and 304 come from Output Caching; the ResponseWrapper policy only issues the validator.</summary>
public sealed class ConditionalRequestTests
{
    [Fact]
    public async Task Get_StoredResponse_HasWeakETag()
    {
        await using var app = await CachingTestApp.StartAsync();

        var miss = await app.GetAsync("/api/cached/products");

        miss.Headers.ETag.ShouldNotBeNull();
        miss.Headers.ETag.IsWeak.ShouldBeTrue();
    }

    [Fact]
    public async Task Get_CacheHit_KeepsStoredETag()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products");

        hit.Headers.ETag.ShouldBe(miss.Headers.ETag);
    }

    [Fact]
    public async Task Get_IfNoneMatchWithStoredETag_Returns304WithoutBody()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/products");

        var revalidated = await app.GetAsync("/api/cached/products", r => r.Headers.IfNoneMatch.Add(miss.Headers.ETag!));

        revalidated.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        revalidated.Body.ShouldBeEmpty();
        revalidated.Headers.ETag.ShouldBe(miss.Headers.ETag);
        app.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Get_IfNoneMatchWithStoredETag_304CarriesFreshCorrelationId()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/products", r => r.WithCorrelationId("corr-1"));

        var revalidated = await app.GetAsync("/api/cached/products", r =>
        {
            r.Headers.IfNoneMatch.Add(miss.Headers.ETag!);
            r.WithCorrelationId("corr-2");
        });

        revalidated.Header("X-Correlation-ID").ShouldBe("corr-2");
    }

    [Fact]
    public async Task Get_IfNoneMatchWithOtherETag_ReturnsCachedBody()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products", r => r.Headers.IfNoneMatch.Add(new EntityTagHeaderValue("\"other\"", isWeak: true)));

        hit.StatusCode.ShouldBe(HttpStatusCode.OK);
        hit.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Get_ETagDisabled_StoredResponseHasNoETag()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/no-etag");

        var hit = await app.GetAsync("/api/cached/no-etag");

        hit.Headers.ETag.ShouldBeNull();
        app.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Get_ApplicationSetsETag_ApplicationETagIsKept()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/with-etag");

        var revalidated = await app.GetAsync("/api/cached/with-etag", r => r.Headers.IfNoneMatch.Add(new EntityTagHeaderValue("\"app-etag\"")));

        revalidated.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        revalidated.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task Get_ApplicationETagOnNotModified_IsKept()
    {
        await using var app = await CachingTestApp.StartAsync();

        var response = await app.GetAsync("/minimal/own-304");

        response.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        response.Headers.ETag.ShouldBe(new EntityTagHeaderValue("\"v1\""));
    }

    [Theory]
    [InlineData("/api/cached/cookie")]
    [InlineData("/api/cached/no-store")]
    public async Task Get_ResponseNotStored_HasNoGeneratedETag(string url)
    {
        await using var app = await CachingTestApp.StartAsync();

        var response = await app.GetAsync(url);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.ETag.ShouldBeNull();
    }
}
