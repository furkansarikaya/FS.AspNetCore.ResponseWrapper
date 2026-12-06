using FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests;

/// <summary>Minimal API endpoints use the same named policy through <c>CacheOutput</c>.</summary>
public sealed class MinimalApiTests
{
    [Fact]
    public async Task MapGet_PlainObject_HitIsReplayedUnchanged()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/minimal/plain");

        var hit = await app.GetAsync("/minimal/plain");

        app.Calls.Count.ShouldBe(1);
        hit.Body.ShouldBe(miss.Body);
    }

    [Fact]
    public async Task MapGet_NonEnvelopeWithMetadataProperty_HitIsReplayedUnchanged()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/minimal/own-metadata");

        var hit = await app.GetAsync("/minimal/own-metadata");

        app.Calls.Count.ShouldBe(1);
        hit.Body.ShouldBe("""{"calls":1,"metadata":{"requestId":"user-request","timestamp":"user-time","executionTimeMs":42}}""");
        hit.Body.ShouldBe(miss.Body);
    }

    [Fact]
    public async Task MapGet_UnwrappedEndpointShapedLikeEnvelope_HitIsReplayedUnchanged()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/minimal/own-envelope-shape");

        var hit = await app.GetAsync("/minimal/own-envelope-shape");

        app.Calls.Count.ShouldBe(1);
        hit.Body.ShouldBe("""{"success":true,"calls":1,"metadata":{"requestId":"user-request","timestamp":"user-time"}}""");
        hit.Body.ShouldBe(miss.Body);
        hit.Header("X-Correlation-ID").ShouldBeNull();
    }

    [Fact]
    public async Task MapGet_WrappedEndpointOnExcludedPath_HitIsReplayedUnchanged()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: services => services.Configure<ResponseWrapperOptions>(o => o.ExcludedPaths = ["/minimal/envelope"]));
        var miss = await app.GetAsync("/minimal/envelope");
        app.Time.Advance(TimeSpan.FromSeconds(3));

        var hit = await app.GetAsync("/minimal/envelope");

        app.Calls.Count.ShouldBe(1);
        hit.Body.ShouldBe(miss.Body);
    }

    [Fact]
    public async Task MapGet_WrappedEndpointReturningExcludedTypeShapedLikeEnvelope_HitIsReplayedUnchanged()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: services => services.Configure<ResponseWrapperOptions>(o => o.ExcludedTypes = [.. o.ExcludedTypes, typeof(EnvelopeShapedReport)]));
        var miss = await app.GetAsync("/minimal/excluded-report", r => r.WithCorrelationId("corr-1"));
        app.Time.Advance(TimeSpan.FromSeconds(3));

        var hit = await app.GetAsync("/minimal/excluded-report", r => r.WithCorrelationId("corr-2"));

        app.Calls.Count.ShouldBe(1);
        miss.Body.ShouldBe("""{"success":true,"calls":1,"metadata":{"requestId":"report-request","timestamp":"report-time"}}""");
        hit.Body.ShouldBe(miss.Body);
        hit.Header("X-Correlation-ID").ShouldBe("corr-2");
    }

    [Fact]
    public async Task MapGet_TextResponse_HitIsReplayedUnchanged()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/minimal/text");

        var hit = await app.GetAsync("/minimal/text");

        app.Calls.Count.ShouldBe(1);
        hit.Body.ShouldBe(miss.Body);
    }

    [Fact]
    public async Task MapGet_ResultsOkEnvelope_HitRefreshesMetadata()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/minimal/envelope");
        app.Time.Advance(TimeSpan.FromSeconds(3));

        var hit = await app.GetAsync("/minimal/envelope");

        app.Calls.Count.ShouldBe(1);
        hit.RawData.ShouldBe(miss.RawData);
        hit.Metadata.GetProperty("requestId").GetString().ShouldNotBe(miss.Metadata.GetProperty("requestId").GetString());
        hit.Metadata.GetProperty("timestamp").GetDateTime().ShouldBe(CachingTestApp.Start.UtcDateTime.AddSeconds(3));
        hit.Metadata.GetProperty("cache").GetProperty("age").GetInt64().ShouldBe(3);
    }

    [Fact]
    public async Task MapGet_EntryWithoutStoredAt_DerivesStoredAtFromAgeHeader()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/minimal/without-stored-at");

        var hit = await app.GetAsync("/minimal/without-stored-at");

        var cache = hit.Metadata.GetProperty("cache");
        var age = cache.GetProperty("age").GetInt64();
        age.ShouldBe(long.Parse(hit.Header("Age")!, System.Globalization.CultureInfo.InvariantCulture));
        cache.GetProperty("storedAt").GetDateTime().ShouldBe(CachingTestApp.Start.UtcDateTime.AddSeconds(-age));
    }

    [Fact]
    public async Task CacheOutput_TypedPolicy_CachesWithDefaults()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/minimal/typed");

        await app.GetAsync("/minimal/typed");

        app.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task MapGet_DifferentQueryStrings_AreCachedSeparately()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/minimal/plain?page=1");

        await app.GetAsync("/minimal/plain?page=2");
        await app.GetAsync("/minimal/plain?page=1");

        app.Calls.Count.ShouldBe(2);
    }
}
