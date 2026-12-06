using FS.AspNetCore.ResponseWrapper.Caching.Internal;
using FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Context;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.OutputCaching;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Internal;

/// <summary>While attached, the request state is the <see cref="IResponseEnvelopeFeature"/> that records the core's answer.</summary>
public sealed class CacheRequestStateEnvelopeTests
{
    [Fact]
    public void IsEnvelope_SetTrue_AddsMarkerHeader()
    {
        var (httpContext, feature) = Attach();

        feature.IsEnvelope = true;

        feature.IsEnvelope.ShouldBeTrue();
        httpContext.Response.Headers[CacheRequestState.EnvelopeHeader].ToString().ShouldBe("1");
    }

    [Fact]
    public void IsEnvelope_SetFalse_RemovesMarkerHeader()
    {
        var (httpContext, feature) = Attach();
        feature.IsEnvelope = true;

        feature.IsEnvelope = false;

        feature.IsEnvelope.ShouldBeFalse();
        httpContext.Response.Headers.ContainsKey(CacheRequestState.EnvelopeHeader).ShouldBeFalse();
    }

    [Fact]
    public void IsEnvelope_ResponseStarted_AddsNoHeader()
    {
        var (httpContext, feature) = Attach(started: true);

        feature.IsEnvelope = true;

        feature.IsEnvelope.ShouldBeTrue();
        httpContext.Response.Headers.ContainsKey(CacheRequestState.EnvelopeHeader).ShouldBeFalse();
    }

    [Fact]
    public void IsEnvelope_PriorFeature_IsForwardedAndRestoredOnDetach()
    {
        var prior = new PriorFeature();
        var (httpContext, feature) = Attach(prior: prior);

        feature.IsEnvelope = true;
        httpContext.Features.Get<CacheRequestState>()!.Detach();

        prior.IsEnvelope.ShouldBeTrue();
        httpContext.Features.Get<IResponseEnvelopeFeature>().ShouldBeSameAs(prior);
    }

    private static (HttpContext HttpContext, IResponseEnvelopeFeature Feature) Attach(bool started = false, IResponseEnvelopeFeature? prior = null)
    {
        var httpContext = new DefaultHttpContext();
        if (started)
        {
            httpContext.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
        }

        if (prior is not null)
        {
            httpContext.Features.Set(prior);
        }

        var state = new CacheRequestState(httpContext, CachingTestApp.Start, 0);
        httpContext.Features.Set(state);
        state.Attach(new OutputCacheContext { HttpContext = httpContext, AllowCacheStorage = true }, wasAuthenticated: false);
        return (httpContext, httpContext.Features.Get<IResponseEnvelopeFeature>()!);
    }

    private sealed class PriorFeature : IResponseEnvelopeFeature
    {
        public bool IsEnvelope { get; set; }
    }

    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;

        public override void OnStarting(Func<object, Task> callback, object state)
        {
        }
    }
}
