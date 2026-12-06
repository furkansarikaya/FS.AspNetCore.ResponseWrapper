using System.ComponentModel.DataAnnotations;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests.Infrastructure;

public sealed record UserDto(int Id, string Name);

public sealed class CreateUserRequest
{
    [Required]
    public string? Name { get; set; }
}

/// <summary>Payload type that the snapshot configuration lists in <c>ExcludedTypes</c>.</summary>
public class ExcludedPayload
{
    public string Value { get; set; } = "";
}

public sealed class DerivedExcludedPayload : ExcludedPayload;

/// <summary>Registered through <c>MapPagination</c>.</summary>
public sealed class CustomPage
{
    public List<UserDto> Rows { get; set; } = [];

    public int Total { get; set; }
}

/// <summary>Matches the strict duck-typed page shape.</summary>
public sealed class DuckPage
{
    public List<UserDto> Items { get; set; } = [];

    public int Page { get; set; }

    public int PageSize { get; set; }

    public int TotalPages { get; set; }

    public int TotalItems { get; set; }

    public bool HasNextPage { get; set; }

    public bool HasPreviousPage { get; set; }
}

/// <summary>Has all the paging members and one more, so it is an ordinary object.</summary>
public sealed class AlmostPage
{
    public List<UserDto> Items { get; set; } = [];

    public int Page { get; set; }

    public int PageSize { get; set; }

    public int TotalPages { get; set; }

    public int TotalItems { get; set; }

    public bool HasNextPage { get; set; }

    public bool HasPreviousPage { get; set; }

    public string Extra { get; set; } = "";
}

[ApiController]
[Route("api/users")]
public sealed class UsersController : ControllerBase
{
    [HttpGet("{id:int}")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<UserDto> Get(int id) =>
        id == 1 ? new UserDto(1, "Ada") : throw new NotFoundException("User not found");

    [HttpGet]
    public ActionResult<List<UserDto>> List() => new List<UserDto> { new(1, "Ada") };

    [HttpGet("paged")]
    public ActionResult<PagedResult<UserDto>> Paged() =>
        new PagedResult<UserDto> { Items = [new(1, "Ada")], Page = 1, PageSize = 10, TotalPages = 1, TotalItems = 1 };

    [HttpGet("duck")]
    public ActionResult<DuckPage> Duck() =>
        new DuckPage { Items = [new(1, "Ada")], Page = 1, PageSize = 10, TotalPages = 1, TotalItems = 1 };

    [HttpGet("almost")]
    public ActionResult<AlmostPage> Almost() => new AlmostPage();

    [HttpGet("custom")]
    public ActionResult<CustomPage> Custom() => new CustomPage { Rows = [new(1, "Ada")], Total = 1 };

    [HttpGet("count")]
    public ActionResult<int> Count() => 3;

    [HttpPost]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public ActionResult<UserDto> Create(CreateUserRequest request) =>
        CreatedAtAction(nameof(Get), new { id = 2 }, new UserDto(2, request.Name!));

    [HttpDelete("{id:int}")]
    public IActionResult Delete(int id) => NoContent();

    [HttpGet("skipped")]
    [SkipApiResponseWrapper]
    public ActionResult<UserDto> Skipped() => new UserDto(1, "Ada");

    [HttpGet("excluded-type")]
    public ActionResult<ExcludedPayload> ExcludedType() => new ExcludedPayload();

    [HttpGet("derived-excluded-type")]
    public ActionResult<DerivedExcludedPayload> DerivedExcludedType() => new DerivedExcludedPayload();

    [HttpGet("envelope")]
    public ActionResult<ApiResponse<UserDto>> Envelope() => ApiResponse<UserDto>.SuccessResult(new UserDto(1, "Ada"));

    [HttpGet("derived-envelope")]
    public UserEnvelope DerivedEnvelope() => new() { Success = true, Data = new UserDto(1, "Ada") };

    [HttpGet("envelope-page")]
    public ActionResult<ApiResponse<PagedResult<UserDto>>> EnvelopePage() => ApiResponse<PagedResult<UserDto>>.SuccessResult(
        new PagedResult<UserDto> { Items = [new(1, "Ada")], Page = 1, PageSize = 10, TotalPages = 1, TotalItems = 1 });

    [HttpGet("result-void")]
    public Result VoidResult() => Result.Success();

    [HttpGet("result")]
    public Result<UserDto> ResultOf() => new UserDto(1, "Ada");

    [HttpGet("boom")]
    public ActionResult<UserDto> Boom() => throw new InvalidOperationException("boom");

    [HttpGet("declared-server-error")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public ActionResult<UserDto> DeclaredServerError() => new UserDto(1, "Ada");
}

[ApiController]
[Route("api/internal")]
public sealed class InternalController : ControllerBase
{
    [HttpGet("ping")]
    public ActionResult<UserDto> Ping() => new UserDto(0, "internal");
}

/// <summary>No <c>[ApiController]</c>: the runtime does not wrap it.</summary>
[Route("legacy")]
public sealed class LegacyController : ControllerBase
{
    [HttpGet]
    public ActionResult<UserDto> Get() => new UserDto(1, "Ada");
}

public static class TestMinimalEndpoints
{
    public static void Map(WebApplication app)
    {
        FS.AspNetCore.ResponseWrapper.OpenApi.Testing.AgreementEndpoints.Map(app);
        app.MapGet("/min/wrapped", () => TypedResults.Ok(new UserDto(1, "Ada")))
            .WithResponseWrapper();
        app.MapGet("/min/plain", () => TypedResults.Ok(new UserDto(1, "Ada")));
        app.MapGet("/min/skipped", () => TypedResults.Ok(new UserDto(1, "Ada")))
            .WithResponseWrapper()
            .SkipResponseWrapper();
        app.MapGet("/min/result-void", () => Result.Success());
        app.MapGet("/min/result", () => Result<UserDto>.Success(new UserDto(1, "Ada")));
        app.MapGet("/min/result-error", () => Result<UserDto>.Failure(Error.NotFound("User not found")));
        app.MapGet("/min/list", () => TypedResults.Ok(new List<UserDto> { new(1, "Ada") }))
            .WithResponseWrapper();
        app.MapGet("/min/paged", () => TypedResults.Ok(
                new PagedResult<UserDto> { Items = [new(1, "Ada")], Page = 1, PageSize = 10, TotalPages = 1, TotalItems = 1 }))
            .WithResponseWrapper();
        app.MapGet("/min/not-found/{id:int}", Results<Ok<UserDto>, NotFound> (int id) =>
                id == 1 ? TypedResults.Ok(new UserDto(1, "Ada")) : TypedResults.NotFound())
            .WithResponseWrapper();
        app.MapGet("/min/problem", () => TypedResults.Ok(new UserDto(1, "Ada")))
            .WithResponseWrapper()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem();
        app.MapGroup("/min/group").WithResponseWrapper().MapGet("/", () => TypedResults.Ok(new UserDto(1, "Ada")));
    }
}

/// <summary>An envelope type derived from <c>ApiResponse&lt;T&gt;</c>: written as-is by the runtime.</summary>
public sealed class UserEnvelope : ApiResponse<UserDto>;
