using System.ComponentModel.DataAnnotations;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Testing;

/// <summary>
/// The same endpoints in each OpenAPI test project, so the three add-ons are checked against the runtime with one list
/// of cases (<c>DocumentedSchemaAgreementTests</c>).
/// </summary>
public sealed record AgreementUser(int Id, string Name, string? Email);

public sealed class AgreementRequest
{
    [Required]
    public string? Name { get; set; }
}

/// <summary>An application's own envelope type: the runtime writes it as it is.</summary>
public sealed class AgreementEnvelope : ApiResponse<AgreementUser>;

/// <summary>An application's own envelope of a page: written as it is, so data is the whole page object.</summary>
public sealed class AgreementPageEnvelope : ApiResponse<PagedResult<AgreementUser>>;

/// <summary>An application's own envelope with properties of its own: written as it is, those properties included.</summary>
public sealed class AgreementTaggedEnvelope : ApiResponse<AgreementUser>
{
    public required string Tag { get; set; }

    public int? Revision { get; set; }
}

public static class AgreementData
{
    public static readonly AgreementUser Ada = new(1, "Ada", "ada@example.com");

    public static readonly byte[] Csv = "id,name\n1,Ada\n"u8.ToArray();

    public static PagedResult<AgreementUser> Page() =>
        new() { Items = [Ada], Page = 1, PageSize = 1, TotalPages = 2, TotalItems = 2, HasNextPage = true };
}

[ApiController]
[Route("api/agreement")]
public sealed class AgreementController : ControllerBase
{
    [HttpGet("user/{id:int}")]
    [ProducesResponseType<AgreementUser>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<AgreementUser> Get(int id) => id == AgreementData.Ada.Id ? AgreementData.Ada : NotFound();

    [HttpPost("user")]
    [ProducesResponseType<AgreementUser>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<AgreementUser> Create(AgreementRequest request) =>
        CreatedAtAction(nameof(Get), new { id = 2 }, new AgreementUser(2, request.Name!, null));

    [HttpGet("derived-envelope")]
    public AgreementEnvelope DerivedEnvelope() => new() { Success = true, Data = AgreementData.Ada, Message = "own" };

    [HttpGet("derived-page-envelope")]
    public AgreementPageEnvelope DerivedPageEnvelope() => new() { Success = true, Data = AgreementData.Page() };

    [HttpGet("tagged-envelope")]
    public AgreementTaggedEnvelope TaggedEnvelope() => new() { Success = true, Data = AgreementData.Ada, Tag = "v1" };

    [HttpGet("typed/ok")]
    public Ok<AgreementUser> TypedOk() => TypedResults.Ok(AgreementData.Ada);

    [HttpPost("typed/user")]
    public Created<AgreementUser> TypedCreated() => TypedResults.Created("/api/agreement/user/2", AgreementData.Ada);

    [HttpGet("typed/user/{id:int}")]
    public Results<Ok<AgreementUser>, NotFound> TypedUser(int id) =>
        id == AgreementData.Ada.Id ? TypedResults.Ok(AgreementData.Ada) : TypedResults.NotFound();

    [HttpGet("typed/conflict")]
    public Task<Results<Ok<AgreementUser>, Conflict<AgreementUser>>> TypedConflict() =>
        Task.FromResult<Results<Ok<AgreementUser>, Conflict<AgreementUser>>>(TypedResults.Conflict(AgreementData.Ada));

    [HttpGet("typed/no-content")]
    public NoContent TypedNoContent() => TypedResults.NoContent();

    [HttpGet("typed/any")]
    public IResult TypedAny() => TypedResults.Ok(AgreementData.Ada);

    [HttpGet("result-void")]
    public Result ResultVoid() => Result.Success();

    [HttpGet("file")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv")]
    public IActionResult File() => File(AgreementData.Csv, "text/csv");

    [HttpGet("stream")]
    [Produces("text/csv")]
    public Stream Stream() => new MemoryStream(AgreementData.Csv);

    [HttpGet("conflict")]
    [ProducesResponseType<AgreementUser>(StatusCodes.Status409Conflict)]
    public IActionResult ConflictWithBody() => Conflict(AgreementData.Ada);

    [HttpGet("bad-request")]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public IActionResult BadRequestWithMessage() => BadRequest("The name is taken.");

    [HttpGet("fail")]
    public ActionResult<AgreementUser> Fail() => throw new InvalidOperationException("boom");
}

public static class AgreementEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/agreement").WithResponseWrapper();
        group.MapGet("/text", () => "hello");
        group.MapGet("/user/{id:int}", Results<Ok<AgreementUser>, NotFound> (int id) =>
            id == AgreementData.Ada.Id ? TypedResults.Ok(AgreementData.Ada) : TypedResults.NotFound());
        group.MapPost("/user", () => TypedResults.Created("/agreement/user/2", AgreementData.Ada));
        group.MapGet("/derived-envelope", () => new AgreementEnvelope { Success = true, Data = AgreementData.Ada });
        group.MapGet("/tagged-envelope", () => new AgreementTaggedEnvelope { Success = true, Data = AgreementData.Ada, Tag = "v1" });
        group.MapGet("/bad-request", Results<Ok<AgreementUser>, BadRequest<string>> () => TypedResults.BadRequest("The name is taken."));
        group.MapGet("/conflict", Results<Ok<AgreementUser>, Conflict<AgreementUser>> () => TypedResults.Conflict(AgreementData.Ada));
        group.MapGet("/file", () => TypedResults.File(AgreementData.Csv, "text/csv"));
        endpoints.MapGet("/agreement/result-void", () => Result.Success());
        endpoints.MapGet("/agreement/result-void-skipped", () => Result.Success()).SkipResponseWrapper();
        group.MapGet("/any", IResult () => TypedResults.Ok(AgreementData.Ada));
    }
}
