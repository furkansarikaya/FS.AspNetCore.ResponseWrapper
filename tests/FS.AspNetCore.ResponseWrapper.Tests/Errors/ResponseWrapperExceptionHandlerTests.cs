using FS.AspNetCore.ResponseWrapper.Internal;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Tests.Errors;

public sealed class ResponseWrapperExceptionHandlerTests
{
    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    private static (ServiceProvider Provider, IExceptionHandler Handler) CreateHandler(Action<FS.AspNetCore.ResponseWrapper.Models.ResponseWrapperOptions>? configure = null)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddResponseWrapper(configure);
        var provider = services.BuildServiceProvider();
        var handler = provider.GetServices<IExceptionHandler>().OfType<ResponseWrapperExceptionHandler>().Single();
        return (provider, handler);
    }

    private static DefaultHttpContext CreateContext(IServiceProvider services, bool started = false)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();
        if (started)
        {
            context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature { Body = context.Response.Body });
        }

        return context;
    }

    [Fact]
    public async Task TryHandleAsync_ResponseAlreadyStarted_ReturnsFalseAndWritesNothing()
    {
        var (provider, handler) = CreateHandler();
        await using var _ = provider;
        var context = CreateContext(provider, started: true);

        var handled = await handler.TryHandleAsync(context, new InvalidOperationException("late"), TestContext.Current.CancellationToken);

        handled.ShouldBeFalse();
        context.Response.Body.Length.ShouldBe(0);
    }

    [Fact]
    public async Task TryHandleAsync_WrapErrorResponsesDisabled_ReturnsFalse()
    {
        var (provider, handler) = CreateHandler(o => o.WrapErrorResponses = false);
        await using var _ = provider;
        var context = CreateContext(provider);

        var handled = await handler.TryHandleAsync(context, new InvalidOperationException("x"), TestContext.Current.CancellationToken);

        handled.ShouldBeFalse();
        context.Response.Body.Length.ShouldBe(0);
    }

    [Fact]
    public async Task TryHandleAsync_ExcludedPath_ReturnsFalse()
    {
        var (provider, handler) = CreateHandler(o => o.ExcludedPaths = ["/health"]);
        await using var _ = provider;
        var context = CreateContext(provider);
        context.Request.Path = "/health/live";

        var handled = await handler.TryHandleAsync(context, new InvalidOperationException("x"), TestContext.Current.CancellationToken);

        handled.ShouldBeFalse();
    }

    [Fact]
    public async Task TryHandleAsync_Exception_WritesErrorEnvelope()
    {
        var (provider, handler) = CreateHandler();
        await using var _ = provider;
        var context = CreateContext(provider);

        var handled = await handler.TryHandleAsync(context, new FS.AspNetCore.ResponseWrapper.Exceptions.NotFoundException("gone"), TestContext.Current.CancellationToken);

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(404);
        context.Response.Body.Position = 0;
        var json = await System.Text.Json.JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        json.RootElement.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.RootElement.GetProperty("statusCode").GetString().ShouldBe("NOT_FOUND");
    }
}
