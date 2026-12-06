using FS.AspNetCore.ResponseWrapper.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Tests.Filters;

public sealed class ApiResponseWrapperFilterTests
{
    [Fact]
    public async Task OnResultExecutionAsync_RazorPageErrorResultWithWrapAllControllers_KeepsResult()
    {
        var result = new NotFoundResult();
        var context = await RunAsync(new PageActionDescriptor(), result);

        context.Result.ShouldBeSameAs(result);
    }

    [Fact]
    public async Task OnResultExecutionAsync_RazorPageObjectResultWithWrapAllControllers_KeepsValue()
    {
        var result = new ObjectResult(new { id = 1 });
        var value = result.Value;

        await RunAsync(new PageActionDescriptor(), result);

        result.Value.ShouldBeSameAs(value);
    }

    private static async Task<ResultExecutingContext> RunAsync(ActionDescriptor action, IActionResult result)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddResponseWrapper(o => o.WrapOnlyApiControllers = false)
            .BuildServiceProvider();
        await using var _ = services;
        var filter = services.GetRequiredService<ApiResponseWrapperFilter>();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        var context = new ResultExecutingContext(
            new ActionContext(httpContext, new RouteData(), action),
            [],
            result,
            controller: new object());

        await filter.OnResultExecutionAsync(context, () => Task.FromResult<ResultExecutedContext>(null!));
        return context;
    }
}
