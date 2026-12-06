using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Internal;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Tests.Endpoints;

public sealed class ResponseWrapperEndpointFilterTests
{
    [Fact]
    public async Task InvokeAsync_RequestWithoutEndpoint_WrapsTheValue()
    {
        var services = new ServiceCollection().AddLogging().AddResponseWrapper().BuildServiceProvider();
        await using var _ = services;
        var filter = services.GetRequiredService<ResponseWrapperEndpointFilter>();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();

        var result = await filter.InvokeAsync(new DefaultEndpointFilterInvocationContext(context), _ => ValueTask.FromResult<object?>("hello"));
        await ((IResult)result!).ExecuteAsync(context);

        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        json.RootElement.GetProperty("data").GetString().ShouldBe("hello");
    }
}
