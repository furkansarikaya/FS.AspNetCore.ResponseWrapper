using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// An <see cref="IResult"/> returned by an MVC action (<c>TypedResults.Ok(...)</c>, <c>Results&lt;...&gt;</c>), as
/// produced by <see cref="HttpResultTypeMapper"/>. Executes the result exactly as MVC does, and exposes it so
/// <c>ApiResponseWrapperFilter</c> can apply the Minimal API wrapping rules to it.
/// </summary>
internal sealed class HttpResultActionResult(IResult result) : IActionResult
{
    public IResult Result { get; } = result;

    public Task ExecuteResultAsync(ActionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Result.ExecuteAsync(context.HttpContext);
    }
}
