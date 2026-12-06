using System.Net;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests;

/// <summary>A cached envelope is replayed with its data untouched and the request metadata of the current request.</summary>
public sealed class CacheHitTests
{
    [Fact]
    public async Task Get_SecondRequest_ServesCachedDataWithoutRunningAction()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products");

        app.Calls.Count.ShouldBe(1);
        hit.StatusCode.ShouldBe(HttpStatusCode.OK);
        hit.RawData.ShouldBe(miss.RawData);
        hit.Json.GetProperty("success").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Get_CacheHit_DataIsByteIdenticalToMiss()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products");

        var missData = miss.Body[..miss.Body.IndexOf("\"metadata\"", StringComparison.Ordinal)];
        var hitData = hit.Body[..hit.Body.IndexOf("\"metadata\"", StringComparison.Ordinal)];
        hitData.ShouldBe(missData);
        hit.RawData.ShouldContain("ünïcode");
    }

    [Fact]
    public async Task Get_WrappedActionReturningExcludedTypeShapedLikeEnvelope_HitIsReplayedUnchanged()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: services => services.Configure<Models.ResponseWrapperOptions>(o => o.ExcludedTypes = [.. o.ExcludedTypes, typeof(EnvelopeShapedReport)]));
        var miss = await app.GetAsync("/api/cached/excluded-report", r => r.WithCorrelationId("corr-1"));
        app.Time.Advance(TimeSpan.FromSeconds(3));

        var hit = await app.GetAsync("/api/cached/excluded-report", r => r.WithCorrelationId("corr-2"));

        app.Calls.Count.ShouldBe(1);
        miss.Body.ShouldBe("""{"success":true,"calls":1,"metadata":{"requestId":"report-request","timestamp":"report-time"}}""");
        hit.Body.ShouldBe(miss.Body);
        hit.Header("X-Correlation-ID").ShouldBe("corr-2");
        hit.Header("X-ResponseWrapper-Envelope").ShouldBeNull();
    }

    [Fact]
    public async Task Get_CacheHit_DoesNotExposeInternalEnvelopeHeader()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products");

        miss.Header("X-ResponseWrapper-Envelope").ShouldBeNull();
        hit.Header("X-ResponseWrapper-Envelope").ShouldBeNull();
        hit.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Get_CacheHit_RefreshesRequestIdAndTimestamp()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/products");
        app.Time.Advance(TimeSpan.FromSeconds(30));

        var hit = await app.GetAsync("/api/cached/products");

        hit.Metadata.GetProperty("requestId").GetString().ShouldNotBe(miss.Metadata.GetProperty("requestId").GetString());
        hit.Metadata.GetProperty("requestId").GetString().ShouldNotBeNullOrEmpty();
        miss.Metadata.GetProperty("timestamp").GetDateTime().ShouldBe(CachingTestApp.Start.UtcDateTime);
        hit.Metadata.GetProperty("timestamp").GetDateTime().ShouldBe(CachingTestApp.Start.UtcDateTime.AddSeconds(30));
        hit.Metadata.GetProperty("timestamp").GetDateTime().Kind.ShouldBe(DateTimeKind.Utc);
    }

    [Fact]
    public async Task Get_CacheHit_ReportsVersionOfCurrentRequest()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/products", r => r.Headers.Add("X-API-Version", "2.0"));

        var hit = await app.GetAsync("/api/cached/products", r => r.Headers.Add("X-API-Version", "3.0"));
        var hitWithoutHeader = await app.GetAsync("/api/cached/products");
        var hitWithInvalidHeader = await app.GetAsync("/api/cached/products", r => r.Headers.Add("X-API-Version", "<b>"));

        app.Calls.Count.ShouldBe(1);
        miss.Metadata.GetProperty("version").GetString().ShouldBe("2.0");
        hit.Metadata.GetProperty("version").GetString().ShouldBe("3.0");
        hitWithoutHeader.Metadata.GetProperty("version").GetString().ShouldBe("1.0");
        hitWithInvalidHeader.Metadata.GetProperty("version").GetString().ShouldBe("1.0");
    }

    [Fact]
    public async Task Get_CacheHit_RefreshesCorrelationIdInBodyAndHeader()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/products", r => r.WithCorrelationId("corr-1"));

        var hit = await app.GetAsync("/api/cached/products", r => r.WithCorrelationId("corr-2"));

        app.Calls.Count.ShouldBe(1);
        hit.Metadata.GetProperty("correlationId").GetString().ShouldBe("corr-2");
        hit.Header("X-Correlation-ID").ShouldBe("corr-2");
    }

    [Fact]
    public async Task Get_CacheHitWithoutCorrelationHeader_UsesNewGeneratedCorrelationId()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products");

        var correlationId = hit.Metadata.GetProperty("correlationId").GetString();
        correlationId.ShouldNotBeNullOrEmpty();
        correlationId.ShouldNotBe(miss.Metadata.GetProperty("correlationId").GetString());
        hit.Header("X-Correlation-ID").ShouldBe(correlationId);
    }

    [Fact]
    public async Task Get_CacheHitWithInvalidCorrelationHeader_IgnoresHeaderValue()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products", r => r.WithCorrelationId("bad value with spaces"));

        hit.Metadata.GetProperty("correlationId").GetString().ShouldNotBe("bad value with spaces");
    }

    [Fact]
    public async Task Get_CorrelationIdDisabled_HitAddsNoCorrelationId()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s.Configure<FS.AspNetCore.ResponseWrapper.Models.ResponseWrapperOptions>(o => o.EnableCorrelationId = false));
        await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products", r => r.WithCorrelationId("corr-2"));

        hit.Metadata.TryGetProperty("correlationId", out _).ShouldBeFalse();
        hit.Header("X-Correlation-ID").ShouldBeNull();
    }

    [Fact]
    public async Task Get_CacheHit_ExecutionTimeMsMeasuresTheHit()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/slow");

        var hit = await app.GetAsync("/api/cached/slow");

        miss.Metadata.GetProperty("executionTimeMs").GetInt64().ShouldBe(500);
        hit.Metadata.GetProperty("executionTimeMs").GetInt64().ShouldBe(0);
    }

    [Fact]
    public async Task Get_CacheHit_AddsCacheMetadataWithStoredAtAndAge()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/products");
        app.Time.Advance(TimeSpan.FromSeconds(42));

        var hit = await app.GetAsync("/api/cached/products");

        var cache = hit.Metadata.GetProperty("cache");
        cache.GetProperty("hit").GetBoolean().ShouldBeTrue();
        cache.GetProperty("storedAt").GetDateTime().ShouldBe(CachingTestApp.Start.UtcDateTime);
        cache.GetProperty("age").GetInt64().ShouldBe(42);
    }

    [Fact]
    public async Task Get_CacheMiss_OmitsCacheMetadata()
    {
        await using var app = await CachingTestApp.StartAsync();

        var miss = await app.GetAsync("/api/cached/products");

        miss.Metadata.TryGetProperty("cache", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Get_CacheMetadataDisabled_HitOmitsCacheBlockButRefreshesRequestId()
    {
        await using var app = await CachingTestApp.StartAsync(o => o.IncludeCacheMetadata = false);
        var miss = await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products");

        hit.Metadata.TryGetProperty("cache", out _).ShouldBeFalse();
        hit.Metadata.GetProperty("requestId").GetString().ShouldNotBe(miss.Metadata.GetProperty("requestId").GetString());
    }

    [Fact]
    public async Task Get_CacheHit_DoesNotExposeInternalStoredAtHeader()
    {
        await using var app = await CachingTestApp.StartAsync();
        var miss = await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products");

        miss.Headers.Select(h => h.Key).ShouldNotContain(h => h.StartsWith("X-ResponseWrapper", StringComparison.OrdinalIgnoreCase));
        hit.Headers.Select(h => h.Key).ShouldNotContain(h => h.StartsWith("X-ResponseWrapper", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Get_CacheHit_ContentLengthMatchesRewrittenBody()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products");

        hit.ContentHeaders.ContentLength.ShouldBe(System.Text.Encoding.UTF8.GetByteCount(hit.Body));
        hit.ContentHeaders.ContentType!.MediaType.ShouldBe("application/json");
    }

    [Fact]
    public async Task Get_PascalCaseJson_RewritesMetadataAndAddsPascalCaseCacheBlock()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s.Configure<JsonOptions>(o => o.JsonSerializerOptions.PropertyNamingPolicy = null));
        var miss = await app.GetAsync("/api/cached/products");
        app.Time.Advance(TimeSpan.FromSeconds(5));

        var hit = await app.GetAsync("/api/cached/products");

        var metadata = hit.Json.GetProperty("Metadata");
        metadata.GetProperty("RequestId").GetString().ShouldNotBe(miss.Json.GetProperty("Metadata").GetProperty("RequestId").GetString());
        metadata.GetProperty("Cache").GetProperty("Hit").GetBoolean().ShouldBeTrue();
        metadata.GetProperty("Cache").GetProperty("Age").GetInt64().ShouldBe(5);
    }

    [Fact]
    public async Task Get_HitWithOtherPathCasing_ReportsItsOwnPath()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/API/Cached/Products");

        app.Calls.Count.ShouldBe(1);
        hit.Json.GetProperty("metadata").GetProperty("path").GetString().ShouldBe("/API/Cached/Products");
    }

    [Fact]
    public async Task Get_SnakeCaseJson_HitGetsFreshRequestIdAndCorrelationId()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s.Configure<JsonOptions>(
                o => o.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower));
        var miss = await app.GetAsync("/api/cached/products", r => r.WithCorrelationId("corr-1"));

        var hit = await app.GetAsync("/api/cached/products", r => r.WithCorrelationId("corr-2"));

        var metadata = hit.Json.GetProperty("metadata");
        metadata.GetProperty("request_id").GetString()
            .ShouldNotBe(miss.Json.GetProperty("metadata").GetProperty("request_id").GetString());
        metadata.GetProperty("correlation_id").GetString().ShouldBe("corr-2");
        metadata.GetProperty("cache").GetProperty("stored_at").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.String);
    }

    [Fact]
    public async Task Head_SecondRequest_IsServedFromCache()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.SendAsync(HttpMethod.Head, "/minimal/head");

        var hit = await app.SendAsync(HttpMethod.Head, "/minimal/head");

        app.Calls.Count.ShouldBe(1);
        hit.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Head_WrappedEndpointHit_GetsFreshCorrelationIdWithoutMarkerHeader()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.SendAsync(HttpMethod.Head, "/minimal/head-wrapped", r => r.WithCorrelationId("corr-1"));

        var hit = await app.SendAsync(HttpMethod.Head, "/minimal/head-wrapped", r => r.WithCorrelationId("corr-2"));

        app.Calls.Count.ShouldBe(1);
        hit.Header("X-Correlation-ID").ShouldBe("corr-2");
        hit.Header("X-ResponseWrapper-Envelope").ShouldBeNull();
    }

    [Fact]
    public async Task Get_CacheHit_LogsServedFromCache()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/products");

        await app.GetAsync("/api/cached/products");

        app.Logs.Entries.ShouldContain(e => e.EventId.Id == 4001);
    }

    [Fact]
    public async Task Get_MetadataJsonShape_IsStillAValidEnvelope()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products");

        var names = hit.Metadata.EnumerateObject().Select(p => p.Name).ToArray();
        names.ShouldBe(["requestId", "timestamp", "executionTimeMs", "version", "correlationId", "path", "method", "cache"]);
        hit.Json.ValueKind.ShouldBe(JsonValueKind.Object);
    }
}
