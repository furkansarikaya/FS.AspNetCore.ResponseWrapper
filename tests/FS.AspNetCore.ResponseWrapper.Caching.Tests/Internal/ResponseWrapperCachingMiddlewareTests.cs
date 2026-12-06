using FS.AspNetCore.ResponseWrapper.Caching.Internal;
using FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Internal;

public sealed class ResponseWrapperCachingMiddlewareTests
{
    [Fact]
    public void ReadStoredAt_StoredAtHeader_ReturnsItAndRemovesHeader()
    {
        var response = new DefaultHttpContext().Response;
        response.Headers[CacheRequestState.StoredAtHeader] = "2026-12-06T09:59:00.0000000+00:00";

        var storedAt = ResponseWrapperCachingMiddleware.ReadStoredAt(response, CachingTestApp.Start);

        storedAt.ShouldBe(CachingTestApp.Start.AddMinutes(-1));
        response.Headers.ContainsKey(CacheRequestState.StoredAtHeader).ShouldBeFalse();
    }

    [Fact]
    public void ReadStoredAt_OnlyAgeHeader_SubtractsAgeFromNow()
    {
        var response = new DefaultHttpContext().Response;
        response.Headers.Age = "7";

        var storedAt = ResponseWrapperCachingMiddleware.ReadStoredAt(response, CachingTestApp.Start);

        storedAt.ShouldBe(CachingTestApp.Start.AddSeconds(-7));
    }

    [Fact]
    public void ReadStoredAt_NoHeaders_ReturnsNow()
    {
        var response = new DefaultHttpContext().Response;

        var storedAt = ResponseWrapperCachingMiddleware.ReadStoredAt(response, CachingTestApp.Start);

        storedAt.ShouldBe(CachingTestApp.Start);
    }
}
