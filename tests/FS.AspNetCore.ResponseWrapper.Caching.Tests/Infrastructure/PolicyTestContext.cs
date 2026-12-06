using FS.AspNetCore.ResponseWrapper.Caching.Internal;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;

/// <summary>Runs a policy against a <see cref="DefaultHttpContext"/> prepared as the caching middleware would.</summary>
public static class PolicyTestContext
{
    public static async Task<OutputCacheContext> RunCacheRequestAsync(IOutputCachePolicy policy, Action<HttpContext>? configure = null)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Get;
        configure?.Invoke(httpContext);
        httpContext.Features.Set(new CacheRequestState(httpContext, CachingTestApp.Start, 0));
        var context = new OutputCacheContext { HttpContext = httpContext };

        await policy.CacheRequestAsync(context, TestContext.Current.CancellationToken);
        return context;
    }
}
