using System.ComponentModel.DataAnnotations;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Tests.Infrastructure;

public sealed record UserDto(int Id, string Name, string? Email);

public sealed class CreateUserRequest
{
    [Required]
    public string Name { get; set; } = "";
}

/// <summary>Strict duck-typed page: Items plus the six paging properties and nothing else.</summary>
public sealed class UserPage
{
    public List<UserDto> Items { get; set; } = [];

    public int Page { get; set; }

    public int PageSize { get; set; }

    public int TotalPages { get; set; }

    public long TotalItems { get; set; }

    public bool HasNextPage { get; set; }

    public bool HasPreviousPage { get; set; }
}

/// <summary>A third-party page shape registered with <c>MapPagination</c>.</summary>
public sealed class ExternalPage
{
    public List<UserDto> Rows { get; set; } = [];

    public int Total { get; set; }
}

/// <summary>A generic, non-collection data type.</summary>
public sealed record Box<T>(T Value);

/// <summary>Appears only as the item of a mapped page, so nothing else registers its component.</summary>
public sealed record OrderLine(string Sku, int Quantity);

public sealed class OrderBook
{
    public List<OrderLine> Lines { get; set; } = [];
}

/// <summary>Listed in <c>ExcludedTypes</c>: documented and returned unwrapped.</summary>
public sealed class ExportFile
{
    public string FileName { get; set; } = "";
}

/// <summary>An envelope type derived from <c>ApiResponse&lt;T&gt;</c>: written as-is by the runtime.</summary>
public sealed class UserEnvelope : ApiResponse<UserDto>;

public static class Users
{
    public static readonly UserDto Ada = new(1, "Ada", "ada@example.com");

    public static readonly UserDto Alan = new(2, "Alan", null);

    public static PagedResult<UserDto> Paged() => new()
    {
        Items = [Ada, Alan],
        Page = 1,
        PageSize = 2,
        TotalPages = 3,
        TotalItems = 6,
        HasNextPage = true,
    };
}

[ApiController]
[Route("api/users")]
public sealed class UsersController : ControllerBase
{
    [HttpGet("{id:int}")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<UserDto> Get(int id) => id == Users.Ada.Id ? Users.Ada : NotFound();

    [HttpGet]
    public List<UserDto> List() => [Users.Ada, Users.Alan];

    [HttpGet("paged")]
    public PagedResult<UserDto> Paged() => Users.Paged();

    [HttpGet("duck")]
    public UserPage Duck() => new() { Items = [Users.Ada], Page = 1, PageSize = 1, TotalPages = 1, TotalItems = 1 };

    [HttpGet("mapped")]
    public ExternalPage Mapped() => new() { Rows = [Users.Ada], Total = 1 };

    [HttpPost]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public ActionResult<UserDto> Create(CreateUserRequest request) =>
        CreatedAtAction(nameof(Get), new { id = 3 }, new UserDto(3, request.Name, null));

    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public IActionResult Delete(int id) => NoContent();

    [HttpGet("skipped")]
    [SkipApiResponseWrapper("raw payload")]
    public UserDto Skipped() => Users.Ada;

    [HttpGet("result")]
    public Result<UserDto> FromResult() => Users.Ada;

    [HttpGet("envelope")]
    public ApiResponse<UserDto> Envelope() => ApiResponse<UserDto>.SuccessResult(Users.Ada, "ready");

    [HttpGet("envelope-page")]
    public ApiResponse<PagedResult<UserDto>> EnvelopePage() => ApiResponse<PagedResult<UserDto>>.SuccessResult(Users.Paged());

    [HttpDelete("result-void")]
    public Result VoidResult() => Result.Success();

    [HttpGet("derived-envelope")]
    public UserEnvelope DerivedEnvelope() => new() { Success = true, Data = Users.Ada };

    [HttpGet("export")]
    public ExportFile Export() => new() { FileName = "users.csv" };

    [HttpGet("count")]
    public int Count() => 2;
}

[ApiController]
[Route("api/legacy")]
public sealed class LegacyController : ControllerBase
{
    [HttpGet("user")]
    public UserDto GetUser() => Users.Ada;
}

/// <summary>Not an [ApiController]: unwrapped while <c>WrapOnlyApiControllers</c> is on.</summary>
[ApiExplorerSettings(IgnoreApi = false)]
[Route("pages")]
public sealed class PagesController : Controller
{
    [HttpGet("user")]
    public UserDto GetUser() => Users.Ada;
}
