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
        group.MapGet("/bad-request", Results<Ok<AgreementUser>, BadRequest<string>> () => TypedResults.BadRequest("The name is taken."));
        group.MapGet("/conflict", Results<Ok<AgreementUser>, Conflict<AgreementUser>> () => TypedResults.Conflict(AgreementData.Ada));
        group.MapGet("/file", () => TypedResults.File(AgreementData.Csv, "text/csv"));
        endpoints.MapGet("/agreement/result-void", () => Result.Success());
    }
}
