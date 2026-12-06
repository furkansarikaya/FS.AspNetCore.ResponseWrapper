using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests;

/// <summary>What must never be stored or replayed: errors, cookies, no-store and other users' responses.</summary>
public sealed class CacheSafetyTests
{
    [Fact]
    public async Task Get_ErrorEnvelope_IsNotCached()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/missing");

        var second = await app.GetAsync("/api/cached/missing");

        app.Calls.Count.ShouldBe(2);
        second.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        second.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Get_ErrorEnvelope_HasNoETag()
    {
        await using var app = await CachingTestApp.StartAsync();

        var response = await app.GetAsync("/api/cached/missing");

        response.Headers.ETag.ShouldBeNull();
    }

    [Fact]
    public async Task Get_SuccessFalseEnvelopeWithStatus200_IsNotCached()
    {
        await using var app = await CachingTestApp.StartAsync();
        var first = await app.GetAsync("/api/cached/failed");

        await app.GetAsync("/api/cached/failed");

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        first.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Get_ResponseWithSetCookie_IsNotCached()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/cookie");

        await app.GetAsync("/api/cached/cookie");

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Get_ResponseWithCacheControlNoStore_IsNotCached()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/no-store");

        await app.GetAsync("/api/cached/no-store");

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Get_RequestWithCacheControlNoStore_IsNotStored()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/products", r => r.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true });

        await app.GetAsync("/api/cached/products");

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Get_AuthenticatedUser_DefaultPolicy_IsNotCached()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/me", r => r.AsUser("alice"));

        var second = await app.GetAsync("/api/cached/me", r => r.AsUser("alice"));

        app.Calls.Count.ShouldBe(2);
        second.Json.GetProperty("data").GetProperty("calls").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task Get_AuthenticatedUser_IsNotServedAnonymousEntry()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/me");

        var authenticated = await app.GetAsync("/api/cached/me", r => r.AsUser("alice"));

        authenticated.Json.GetProperty("data").GetProperty("user").GetString().ShouldBe("alice");
        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Get_AuthorizationHeaderWithoutAuthenticatedUser_IsNotCached()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/products", r => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token"));

        await app.GetAsync("/api/cached/products", r => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token"));

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Get_VaryByUserPolicy_CachesPerUser()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/me-per-user", r => r.AsUser("alice"));
        await app.GetAsync("/api/cached/me-per-user", r => r.AsUser("bob"));

        var alice = await app.GetAsync("/api/cached/me-per-user", r => r.AsUser("alice"));
        var bob = await app.GetAsync("/api/cached/me-per-user", r => r.AsUser("bob"));

        app.Calls.Count.ShouldBe(2);
        alice.Json.GetProperty("data").GetProperty("user").GetString().ShouldBe("alice");
        bob.Json.GetProperty("data").GetProperty("user").GetString().ShouldBe("bob");
        alice.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Get_VaryByUserPolicy_AnonymousIsNotServedUserEntry()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/me-per-user", r => r.AsUser("alice"));

        var anonymous = await app.GetAsync("/api/cached/me-per-user");

        anonymous.Json.GetProperty("data").GetProperty("user").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        app.Calls.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(TestAuthHandler.SubPrefix)]
    [InlineData(TestAuthHandler.NamePrefix)]
    public async Task Get_VaryByUserPolicy_UserIdentifiedBySubOrName_IsCachedPerUser(string prefix)
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/me-per-user", r => r.AsUser(prefix + "alice"));
        await app.GetAsync("/api/cached/me-per-user", r => r.AsUser(prefix + "bob"));

        await app.GetAsync("/api/cached/me-per-user", r => r.AsUser(prefix + "alice"));

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Get_VaryByUserPolicy_UserWithoutIdentifier_IsNotCached()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.GetAsync("/api/cached/me-per-user", r => r.AsUser(TestAuthHandler.NoIdentifier));

        await app.GetAsync("/api/cached/me-per-user", r => r.AsUser(TestAuthHandler.NoIdentifier));

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Get_VaryByUserPolicy_StoreKeyDoesNotContainUserId()
    {
        var store = new FakeOutputCacheStore(new FakeTimeProvider(CachingTestApp.Start));
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s.AddSingleton<Microsoft.AspNetCore.OutputCaching.IOutputCacheStore>(store));

        await app.GetAsync("/api/cached/me-per-user", r => r.AsUser("alice-secret-id"));

        store.Entries.Count.ShouldBe(1);
        store.Entries.Keys.Single().ShouldNotContain("alice-secret-id");
    }

    [Fact]
    public async Task Get_IncludeUserAgent_HitIsNotServedToOtherUserAgent()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s.Configure<ResponseWrapperOptions>(o => o.IncludeUserAgent = true));
        await app.GetAsync("/api/cached/products", r => r.Headers.UserAgent.ParseAdd("alice/1.0"));

        var other = await app.GetAsync("/api/cached/products", r => r.Headers.UserAgent.ParseAdd("bob/1.0"));

        app.Calls.Count.ShouldBe(2);
        other.Metadata.GetProperty("additional").GetProperty("userAgent").GetString().ShouldBe("bob/1.0");
    }

    [Fact]
    public async Task Get_IncludeUserAgent_SameUserAgentIsServedFromCache()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s.Configure<ResponseWrapperOptions>(o => o.IncludeUserAgent = true));
        await app.GetAsync("/api/cached/products", r => r.Headers.UserAgent.ParseAdd("alice/1.0"));

        var hit = await app.GetAsync("/api/cached/products", r => r.Headers.UserAgent.ParseAdd("alice/1.0"));

        app.Calls.Count.ShouldBe(1);
        hit.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Get_IncludeRequestSize_HitIsNotServedToOtherRequestSize()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s.Configure<ResponseWrapperOptions>(o => o.IncludeRequestSize = true));
        await app.GetAsync("/api/cached/products", r => r.Content = new StringContent("abc"));

        var other = await app.GetAsync("/api/cached/products", r => r.Content = new StringContent("abcdefgh"));

        app.Calls.Count.ShouldBe(2);
        other.Metadata.GetProperty("additional").GetProperty("requestSizeBytes").GetInt64().ShouldBe(8);
    }

    [Fact]
    public async Task Get_EchoedRequestHeader_HitIsNotServedToOtherHeaderValue()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s.Configure<ResponseWrapperOptions>(o => o.EchoedRequestHeaders = ["X-Tenant"]));
        await app.GetAsync("/api/cached/products", r => r.Headers.Add("X-Tenant", "tenant-a"));

        var other = await app.GetAsync("/api/cached/products", r => r.Headers.Add("X-Tenant", "tenant-b"));

        app.Calls.Count.ShouldBe(2);
        other.Metadata.GetProperty("additional").GetProperty("X-Tenant").GetString().ShouldBe("tenant-b");
    }

    [Fact]
    public async Task Get_IncludeClientIp_HitIsNotServedToOtherClient()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s.Configure<ResponseWrapperOptions>(o => o.IncludeClientIp = true),
            usePipelineCaching: UseClientIpFromHeader);
        await app.GetAsync("/api/cached/products", r => r.Headers.Add(ClientIpHeader, "10.0.0.1"));

        var other = await app.GetAsync("/api/cached/products", r => r.Headers.Add(ClientIpHeader, "10.0.0.2"));

        app.Calls.Count.ShouldBe(2);
        other.Metadata.GetProperty("additional").GetProperty("clientIp").GetString().ShouldBe("10.0.0.2");
    }

    [Fact]
    public async Task Get_IncludeClientIp_StoreKeyDoesNotContainIp()
    {
        var store = new FakeOutputCacheStore(new FakeTimeProvider(CachingTestApp.Start));
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s
                .Configure<ResponseWrapperOptions>(o => o.IncludeClientIp = true)
                .AddSingleton<Microsoft.AspNetCore.OutputCaching.IOutputCacheStore>(store),
            usePipelineCaching: UseClientIpFromHeader);

        await app.GetAsync("/api/cached/products", r => r.Headers.Add(ClientIpHeader, "10.0.0.1"));

        store.Entries.Count.ShouldBe(1);
        store.Entries.Keys.Single().ShouldNotContain("10.0.0.1");
    }

    private const string ClientIpHeader = "X-Test-Client-Ip";

    /// <summary>TestServer requests have no remote address; the test sets one per request.</summary>
    private static void UseClientIpFromHeader(WebApplication app)
    {
        app.Use((context, next) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers[ClientIpHeader].ToString());
            return next(context);
        });
        app.UseResponseWrapperCaching();
    }

    [Fact]
    public async Task Get_MetadataProviderValue_IsReplayedOnHit()
    {
        await using var app = await CachingTestApp.StartAsync(configureServices: s =>
            s.Configure<ResponseWrapperOptions>(o => o.MetadataProviders.Add(new TenantMetadataProvider())));
        await app.GetAsync("/minimal/tenant", r => r.Headers.Add(TenantMetadataProvider.Header, "alpha"));

        var other = await app.GetAsync("/minimal/tenant", r => r.Headers.Add(TenantMetadataProvider.Header, "beta"));

        app.Calls.Count.ShouldBe(1);
        other.Metadata.GetProperty("additional").GetProperty("tenant_id").GetString().ShouldBe("alpha");
    }

    [Fact]
    public async Task Get_MetadataProviderValueWithPolicyVaryingOnItsInput_IsFreshPerValue()
    {
        await using var app = await CachingTestApp.StartAsync(configureServices: s =>
            s.Configure<ResponseWrapperOptions>(o => o.MetadataProviders.Add(new TenantMetadataProvider())));
        await app.GetAsync("/minimal/tenant-varied", r => r.Headers.Add(TenantMetadataProvider.Header, "alpha"));

        var other = await app.GetAsync("/minimal/tenant-varied", r => r.Headers.Add(TenantMetadataProvider.Header, "beta"));
        var again = await app.GetAsync("/minimal/tenant-varied", r => r.Headers.Add(TenantMetadataProvider.Header, "beta"));

        app.Calls.Count.ShouldBe(2);
        other.Metadata.GetProperty("additional").GetProperty("tenant_id").GetString().ShouldBe("beta");
        again.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Post_Request_IsNotCached()
    {
        await using var app = await CachingTestApp.StartAsync();
        await app.SendAsync(HttpMethod.Post, "/minimal/post");

        await app.SendAsync(HttpMethod.Post, "/minimal/post");

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Get_XmlEnvelopeHitReplayedStoredRequestMetadata_IsNotStored()
    {
        await using var app = await CachingTestApp.StartAsync(configureServices: AddXmlFormatter);
        await app.GetAsync("/api/cached/part", r => Xml(r, "first-request"));

        var second = await app.GetAsync("/api/cached/part", r => Xml(r, "second-request"));

        app.Calls.Count.ShouldBe(2);
        second.ContentHeaders.ContentType!.MediaType.ShouldBe("application/xml");
        second.Body.ShouldContain("<CorrelationId>second-request</CorrelationId>");
        second.Body.ShouldNotContain("first-request");
    }

    [Fact]
    public async Task Get_JsonClientAfterXmlClient_GetsJsonEnvelope()
    {
        await using var app = await CachingTestApp.StartAsync(configureServices: AddXmlFormatter);
        await app.GetAsync("/api/cached/part", r => Xml(r, "xml-client"));

        var json = await app.GetAsync("/api/cached/part");

        json.ContentHeaders.ContentType!.MediaType.ShouldBe("application/json");
        json.Json.GetProperty("data").GetProperty("name").GetString().ShouldBe("bolt");
    }

    [Fact]
    public async Task Get_JsonEnvelopeWithXmlFormatterRegistered_IsStillCached()
    {
        await using var app = await CachingTestApp.StartAsync(configureServices: AddXmlFormatter);
        await app.GetAsync("/api/cached/part");

        var second = await app.GetAsync("/api/cached/part");

        app.Calls.Count.ShouldBe(1);
        second.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Get_EnvelopeCompressedInsideCachingHitReplayedStoredRequestMetadata_IsNotStored()
    {
        await using var app = await CachingTestApp.StartAsync(
            configureServices: s => s.AddResponseCompression(),
            usePipelineCaching: a =>
            {
                a.UseResponseWrapperCaching();
                a.UseResponseCompression();
            });
        await GetGzipAsync(app, "first-request");

        var second = await GetGzipAsync(app, "second-request");

        app.Calls.Count.ShouldBe(2);
        second.ShouldContain("\"correlationId\":\"second-request\"");
        second.ShouldNotContain("first-request");
    }

    private static async Task<string> GetGzipAsync(CachingTestApp app, string correlationId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/cached/products");
        request.Headers.AcceptEncoding.ParseAdd("gzip");
        request.Headers.Add("X-Correlation-ID", correlationId);
        using var response = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        response.Content.Headers.ContentEncoding.ShouldContain("gzip");
        await using var gzip = new GZipStream(
            await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken),
            CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
    }

    private static void AddXmlFormatter(IServiceCollection services) =>
        services.AddControllers().AddXmlDataContractSerializerFormatters();

    private static void Xml(HttpRequestMessage request, string correlationId)
    {
        request.Headers.Accept.ParseAdd("application/xml");
        request.Headers.Add("X-Correlation-ID", correlationId);
    }
}
