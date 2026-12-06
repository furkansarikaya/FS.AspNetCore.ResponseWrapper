using FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests;

/// <summary>Expiration, tags, registration and middleware order.</summary>
public sealed class PolicyConfigurationTests
{
    [Fact]
    public async Task Get_AfterExpiration_RunsActionAgain()
    {
        await using var app = await StartWithFakeStoreAsync(o => o.AddPolicy(TestPolicies.Expiring, p => p.Expiration = TimeSpan.FromSeconds(10)));
        await app.GetAsync("/minimal/short");
        app.Time.Advance(TimeSpan.FromSeconds(9));
        await app.GetAsync("/minimal/short");
        app.Time.Advance(TimeSpan.FromSeconds(1));

        var afterExpiry = await app.GetAsync("/minimal/short");

        app.Calls.Count.ShouldBe(2);
        afterExpiry.Body.ShouldContain("\"calls\":2");
    }

    [Fact]
    public async Task Get_DefaultPolicyExpiration_IsPassedToStore()
    {
        FakeOutputCacheStore? store = null;
        await using var app = await StartWithFakeStoreAsync(o => o.DefaultPolicy.Expiration = TimeSpan.FromMinutes(5), s => store = s);

        await app.GetAsync("/minimal/plain");

        store!.Entries.Values.Single().ExpiresAt.ShouldBe(CachingTestApp.Start.AddMinutes(5));
    }

    [Fact]
    public async Task EvictByTag_TaggedEntry_IsRemoved()
    {
        await using var app = await CachingTestApp.StartAsync(o => o.AddPolicy(TestPolicies.Tagged, p => p.Tags.Add("products")));
        await app.GetAsync("/minimal/tagged");
        var store = app.Services.GetRequiredService<IOutputCacheStore>();

        await store.EvictByTagAsync("products", TestContext.Current.CancellationToken);
        await app.GetAsync("/minimal/tagged");

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task UseOutputCacheWithoutResponseWrapperCaching_DoesNotCacheAndLogsError()
    {
        await using var app = await CachingTestApp.StartAsync(usePipelineCaching: a => a.UseOutputCache());
        await app.GetAsync("/api/cached/products");

        await app.GetAsync("/api/cached/products");

        app.Calls.Count.ShouldBe(2);
        app.Logs.Entries.Count(e => e.Level == LogLevel.Error && e.EventId.Id == 4101).ShouldBe(1);
    }

    [Fact]
    public async Task UseResponseWrapperCaching_WithoutServices_Throws()
    {
        var exception = await Should.ThrowAsync<InvalidOperationException>(() =>
            CachingTestApp.StartAsync(addCachingServices: false, configureServices: s => s.AddOutputCache()));

        exception.Message.ShouldContain("AddResponseWrapperCaching");
    }

    [Fact]
    public async Task AddResponseWrapperCaching_CalledTwice_AppliesBothConfigurations()
    {
        await using var app = await CachingTestApp.StartAsync(
            o => o.IncludeCacheMetadata = false,
            s => s.AddResponseWrapperCaching(o => o.DefaultPolicy.EnableETag = false));
        await app.GetAsync("/api/cached/products");

        var hit = await app.GetAsync("/api/cached/products");

        hit.Headers.ETag.ShouldBeNull();
        hit.Metadata.TryGetProperty("cache", out _).ShouldBeFalse();
        app.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public void AddResponseWrapperCaching_NullServices_Throws() =>
        Should.Throw<ArgumentNullException>(() => DependencyInjection.AddResponseWrapperCaching(null!));

    [Fact]
    public void UseResponseWrapperCaching_NullApp_Throws() =>
        Should.Throw<ArgumentNullException>(() => DependencyInjection.UseResponseWrapperCaching(null!));

    [Fact]
    public void Expiration_ZeroOrNegative_Throws()
    {
        var options = new ResponseWrapperCachePolicyOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.Expiration = TimeSpan.Zero);
        Should.Throw<ArgumentOutOfRangeException>(() => options.Expiration = TimeSpan.FromSeconds(-1));
    }

    [Fact]
    public void Expiration_Null_UsesOutputCacheDefault()
    {
        var options = new ResponseWrapperCachePolicyOptions { Expiration = TimeSpan.FromSeconds(1) };

        options.Expiration = null;

        options.Expiration.ShouldBeNull();
    }

    [Fact]
    public void AddPolicy_DefaultPolicyName_ConfiguresDefaultPolicy()
    {
        var options = new ResponseWrapperCachingOptions();

        options.AddPolicy("responsewrapper", p => p.VaryByUser = true);

        options.DefaultPolicy.VaryByUser.ShouldBeTrue();
        options.Policies.ShouldBeEmpty();
    }

    [Fact]
    public void AddPolicy_SameNameTwice_ConfiguresOnePolicy()
    {
        var options = new ResponseWrapperCachingOptions();

        options.AddPolicy("a", p => p.VaryByUser = true).AddPolicy("A", p => p.EnableETag = false);

        options.Policies.Count.ShouldBe(1);
        options.Policies["a"].VaryByUser.ShouldBeTrue();
        options.Policies["a"].EnableETag.ShouldBeFalse();
    }

    [Fact]
    public void AddPolicy_InvalidArguments_Throw()
    {
        var options = new ResponseWrapperCachingOptions();

        Should.Throw<ArgumentException>(() => options.AddPolicy(" ", _ => { }));
        Should.Throw<ArgumentNullException>(() => options.AddPolicy("a", null!));
    }

    [Fact]
    public void Constructor_NullOptions_Throws() =>
        Should.Throw<ArgumentNullException>(() => new ResponseWrapperCachePolicy(null!));

    [Fact]
    public async Task Constructor_OptionsChangedLater_PolicyKeepsSnapshot()
    {
        var options = new ResponseWrapperCachePolicyOptions { EnableETag = false };
        options.Tags.Add("a");
        var policy = new ResponseWrapperCachePolicy(options);

        options.EnableETag = true;
        options.Tags.Add("b");
        var context = await PolicyTestContext.RunCacheRequestAsync(policy);

        context.Tags.ShouldBe(["a"]);
        context.HttpContext.Response.Headers.ETag.ToString().ShouldBeEmpty();
    }

    private static Task<CachingTestApp> StartWithFakeStoreAsync(
        Action<ResponseWrapperCachingOptions> configure,
        Action<FakeOutputCacheStore>? onStore = null) =>
        CachingTestApp.StartAsync(configure, s => s.AddSingleton<IOutputCacheStore>(sp =>
        {
            var store = new FakeOutputCacheStore(sp.GetRequiredService<TimeProvider>());
            onStore?.Invoke(store);
            return store;
        }));
}
