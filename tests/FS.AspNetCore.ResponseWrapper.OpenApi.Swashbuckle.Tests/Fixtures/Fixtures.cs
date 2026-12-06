using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests.Fixtures;

public sealed record UserDto(int Id, string Name);

/// <summary>Registered in <c>ExcludedTypes</c> by the test app.</summary>
public sealed record InternalDto(string Secret);

/// <summary>An envelope type derived from <c>ApiResponse&lt;T&gt;</c>: written as-is by the runtime.</summary>
public sealed class UserEnvelope : ApiResponse<UserDto>;

public sealed class CreateUserRequest
{
    [System.ComponentModel.DataAnnotations.Required]
    public string? Name { get; set; }
}

/// <summary>Strict duck-typed page: exactly Items plus the six paging properties.</summary>
public sealed class DuckPage<T>
{
    public List<T> Items { get; set; } = [];
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages { get; set; }
    public long TotalItems { get; set; }
    public bool HasNextPage { get; set; }
    public bool HasPreviousPage { get; set; }
}

/// <summary>Not a page: a paging property plus extras.</summary>
public sealed class AlmostPage
{
    public List<UserDto> Items { get; set; } = [];
    public int Page { get; set; }
}

/// <summary>A page the application maps with <c>MapPagination</c>.</summary>
public sealed class CustomPage
{
    public List<UserDto> Rows { get; set; } = [];
    public int Total { get; set; }
}

[ApiController]
[Route("api/users")]
public sealed class UsersController : ControllerBase
{
    [HttpGet("{id:int}")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<UserDto> Get(int id) =>
        id == 404 ? NotFound() : new UserDto(id, "Ada");

    [HttpGet]
    public ActionResult<List<UserDto>> List() => new List<UserDto> { new(1, "Ada") };

    [HttpGet("page")]
    public ActionResult<PagedResult<UserDto>> Page() => new PagedResult<UserDto>
    {
        Items = [new(1, "Ada")],
        Page = 1,
        PageSize = 10,
        TotalPages = 1,
        TotalItems = 1,
    };

    [HttpGet("duck")]
    public ActionResult<DuckPage<UserDto>> Duck() =>
        new DuckPage<UserDto> { Items = [new(1, "Ada")], Page = 1, PageSize = 10, TotalPages = 1, TotalItems = 1 };

    [HttpGet("almost")]
    public ActionResult<AlmostPage> Almost() => new AlmostPage { Items = [new(1, "Ada")], Page = 1 };

    [HttpGet("custom")]
    public ActionResult<CustomPage> Custom() => new CustomPage { Rows = [new(1, "Ada")], Total = 1 };

    [HttpGet("map")]
    public ActionResult<Dictionary<string, int>> Map() => new Dictionary<string, int> { ["a"] = 1 };

    [HttpGet("envelope")]
    public ActionResult<ApiResponse<UserDto>> Envelope() => ApiResponse<UserDto>.SuccessResult(new UserDto(1, "Ada"));

    [HttpGet("derived-envelope")]
    public UserEnvelope DerivedEnvelope() => new() { Success = true, Data = new UserDto(1, "Ada") };

    [HttpGet("envelope-page")]
    public ActionResult<ApiResponse<PagedResult<UserDto>>> EnvelopePage() => ApiResponse<PagedResult<UserDto>>.SuccessResult(
        new PagedResult<UserDto> { Items = [new(1, "Ada")], Page = 1, PageSize = 10, TotalPages = 1, TotalItems = 1 });

    [HttpGet("count")]
    public ActionResult<int> Count() => 3;

    [HttpPost]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public IActionResult Create(CreateUserRequest request) =>
        CreatedAtAction(nameof(Get), new { id = 1 }, new UserDto(1, request.Name!));

    [HttpDelete("{id:int}")]
    public IActionResult Delete(int id) => NoContent();

    [HttpGet("result/{id:int}")]
    public Result<UserDto> ResultOf(int id) =>
        id == 404 ? Error.NotFound("missing") : Result<UserDto>.Success(new UserDto(id, "Ada"));

    [HttpGet("result-void")]
    public Result VoidResult() => Result.Success();

    [HttpGet("skipped")]
    [SkipApiResponseWrapper]
    public ActionResult<UserDto> Skipped() => new UserDto(1, "Ada");

    [HttpGet("internal")]
    public ActionResult<InternalDto> Internal() => new InternalDto("s");

    [HttpGet("fail")]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public ActionResult<UserDto> Fail() => throw new InvalidOperationException("boom");
}

[ApiController]
[Route("api/legacy")]
public sealed class LegacyController : ControllerBase
{
    [HttpGet("ping")]
    public ActionResult<UserDto> Ping() => new UserDto(1, "Ada");
}

/// <summary>Not an [ApiController]: unwrapped unless WrapOnlyApiControllers is off.</summary>
[Route("web/plain")]
public sealed class PlainController : ControllerBase
{
    [HttpGet]
    public ActionResult<UserDto> Get() => new UserDto(1, "Ada");
}

public static class MinimalEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        FS.AspNetCore.ResponseWrapper.OpenApi.Testing.AgreementEndpoints.Map(app);
        app.MapGet("/min/wrapped", () => new UserDto(1, "Ada")).WithResponseWrapper();
        app.MapGet("/min/plain", () => new UserDto(1, "Ada"));
        app.MapGet("/min/skipped", () => new UserDto(1, "Ada")).WithResponseWrapper().SkipResponseWrapper();
        app.MapGet("/min/list", () => new List<UserDto> { new(1, "Ada") }).WithResponseWrapper();
        app.MapGet("/min/typed/{id:int}",
                Results<Ok<UserDto>, NotFound> (int id) => id == 404 ? TypedResults.NotFound() : TypedResults.Ok(new UserDto(id, "Ada")))
            .WithResponseWrapper();
        app.MapPost("/min/validated", (CreateUserRequest request) => TypedResults.Ok(new UserDto(1, request.Name!)))
            .WithResponseWrapper()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapGet("/min/result-void", () => Result.Success());
        app.MapGet("/min/result/{id:int}", Result<UserDto> (int id) => Result<UserDto>.Success(new UserDto(id, "Ada")));
    }
}
