using FS.AspNetCore.ResponseWrapper.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

/// <summary>An <c>[ApiController]</c> that returns Minimal API results (<c>TypedResults</c>, <c>IResult</c>).</summary>
[ApiController]
[Route("api/http-results")]
public sealed class HttpResultsController : ControllerBase
{
    [HttpGet("ok")]
    public Ok<UserDto> OkUser() => TypedResults.Ok(new UserDto(1, "Ada"));

    [HttpPost("created")]
    public Created<UserDto> CreatedUser() => TypedResults.Created("/api/users/7", new UserDto(7, "Grace"));

    [HttpGet("union/{id:int}")]
    public Results<Ok<UserDto>, NotFound> Union(int id) =>
        id == 1 ? TypedResults.Ok(new UserDto(1, "Ada")) : TypedResults.NotFound();

    [HttpGet("iresult-not-found")]
    public async Task<IResult> NotFoundResult()
    {
        await Task.Yield();
        return TypedResults.NotFound();
    }

    [HttpGet("problem")]
    public IResult ProblemResult() => TypedResults.Problem(detail: "Quota exceeded", statusCode: 409);

    [HttpGet("bad-request-object")]
    public IResult BadRequestObject() => TypedResults.BadRequest(new UserDto(3, "Invalid"));

    [HttpGet("polymorphic")]
    public Ok<Shape> Polymorphic() => TypedResults.Ok<Shape>(new Circle(2));

    [HttpGet("text")]
    public IResult Text() => TypedResults.Text("plain text");

    [HttpGet("no-content")]
    public IResult NoContentResult() => TypedResults.NoContent();

    [HttpGet("skipped")]
    [SkipApiResponseWrapper]
    public Ok<UserDto> Skipped() => TypedResults.Ok(new UserDto(2, "Linus"));
}

/// <summary>A controller without <c>[ApiController]</c> returning a typed result: not wrapped by default.</summary>
[Route("plain-http-results")]
public sealed class PlainHttpResultsController : ControllerBase
{
    [HttpGet("ok")]
    public Ok<UserDto> OkUser() => TypedResults.Ok(new UserDto(4, "Plain"));
}
