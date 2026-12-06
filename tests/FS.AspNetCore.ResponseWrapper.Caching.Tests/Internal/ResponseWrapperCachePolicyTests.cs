using FS.AspNetCore.ResponseWrapper.Caching.Internal;
using FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Internal;

public sealed class ResponseWrapperCachePolicyTests
{
    [Fact]
    public async Task ServeResponseAsync_RequestNotAttached_LeavesStorageDecisionAlone()
    {
        IOutputCachePolicy policy = new ResponseWrapperCachePolicy();
        var httpContext = new DefaultHttpContext();
        httpContext.Features.Set(new CacheRequestState(httpContext, CachingTestApp.Start, 0));
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        var context = new OutputCacheContext { HttpContext = httpContext, AllowCacheStorage = true };

        await policy.ServeResponseAsync(context, TestContext.Current.CancellationToken);

        context.AllowCacheStorage.ShouldBeTrue();
    }

    [Fact]
    public async Task ServeFromCacheAsync_WithoutMiddlewareState_DoesNothing()
    {
        IOutputCachePolicy policy = new ResponseWrapperCachePolicy();
        var context = new OutputCacheContext { HttpContext = new DefaultHttpContext() };

        await policy.ServeFromCacheAsync(context, TestContext.Current.CancellationToken);

        context.HttpContext.Features.Get<CacheRequestState>().ShouldBeNull();
    }

    [Fact]
    public async Task ServeFromCacheAsync_EntryWithoutStoredAt_DoesNotReportHitTimeAsStoredAt()
    {
        IOutputCachePolicy policy = new ResponseWrapperCachePolicy();
        var context = await PolicyTestContext.RunCacheRequestAsync(policy);
        context.HttpContext.Response.Headers[CacheRequestState.StoredAtHeader].ToString().ShouldNotBeEmpty();

        await policy.ServeFromCacheAsync(context, TestContext.Current.CancellationToken);

        context.HttpContext.Response.Headers.ContainsKey(CacheRequestState.StoredAtHeader).ShouldBeFalse();
        context.HttpContext.Features.Get<CacheRequestState>()!.IsHit.ShouldBeTrue();
    }

    [Fact]
    public async Task ServeFromCacheAsync_EntryWithoutETag_DoesNotKeepETagIssuedForThisRequest()
    {
        IOutputCachePolicy policy = new ResponseWrapperCachePolicy();
        var context = await PolicyTestContext.RunCacheRequestAsync(policy);
        context.HttpContext.Response.Headers.ETag.ToString().ShouldNotBeEmpty();

        await policy.ServeFromCacheAsync(context, TestContext.Current.CancellationToken);

        context.HttpContext.Response.Headers.ETag.ToString().ShouldBeEmpty();
    }

    [Fact]
    public async Task ServeFromCacheAsync_ApplicationETag_IsLeftToOutputCaching()
    {
        IOutputCachePolicy policy = new ResponseWrapperCachePolicy();
        var context = await PolicyTestContext.RunCacheRequestAsync(policy, c => c.Response.Headers.ETag = "\"app\"");

        await policy.ServeFromCacheAsync(context, TestContext.Current.CancellationToken);

        context.HttpContext.Response.Headers.ETag.ToString().ShouldBe("\"app\"");
    }

    [Fact]
    public async Task CacheRequestAsync_SecondPolicy_DoesNotAttachTwice()
    {
        IOutputCachePolicy first = new ResponseWrapperCachePolicy();
        IOutputCachePolicy second = new ResponseWrapperCachePolicy(new ResponseWrapperCachePolicyOptions { Expiration = TimeSpan.FromMinutes(1) });
        var context = await PolicyTestContext.RunCacheRequestAsync(first);
        var state = context.HttpContext.Features.Get<CacheRequestState>()!;
        var bodyFeature = state.BodyFeature;

        await second.CacheRequestAsync(context, TestContext.Current.CancellationToken);

        state.BodyFeature.ShouldBeSameAs(bodyFeature);
        context.ResponseExpirationTimeSpan.ShouldBe(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task CacheRequestAsync_ExistingQueryKeys_AreKept()
    {
        var context = await PolicyTestContext.RunCacheRequestAsync(new ResponseWrapperCachePolicy());
        context.CacheVaryByRules.QueryKeys = "page";

        await ((IOutputCachePolicy)new ResponseWrapperCachePolicy()).CacheRequestAsync(context, TestContext.Current.CancellationToken);

        context.CacheVaryByRules.QueryKeys.ToString().ShouldBe("page");
    }
}
