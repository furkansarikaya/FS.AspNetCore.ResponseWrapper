using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Mvc;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

public sealed record UserDto(int Id, string Name);

public sealed class LoginResult : IHasStatusCode, IHasMessage
{
    public string? Token { get; set; }
    public string? StatusCode { get; set; }
    public string? Message { get; set; }
}

public sealed class PaymentResult : IHasMetadata
{
    public string? TransactionId { get; set; }
    public Dictionary<string, object>? Metadata { get; set; }
}

public sealed class DuckPagedResult
{
    public List<UserDto> Items { get; set; } = [];
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages { get; set; }
    public int TotalItems { get; set; }
    public bool HasNextPage { get; set; }
    public bool HasPreviousPage { get; set; }
}

[ApiController]
[Route("api/users")]
public sealed class UsersController : ControllerBase
{
    [HttpGet("{id:int}")]
    public UserDto Get(int id) => new(id, "Ada");

    [HttpGet]
    public List<UserDto> List() => [new(1, "Ada"), new(2, "Linus")];

    [HttpGet("action-result/{id:int}")]
    public ActionResult<UserDto> GetActionResult(int id) => Ok(new UserDto(id, "Ada"));

    [HttpPost]
    public IActionResult Create() => CreatedAtAction(nameof(Get), new { id = 7 }, new UserDto(7, "Grace"));

    [HttpGet("wrapped")]
    public ApiResponse<UserDto> AlreadyWrapped() => ApiResponse<UserDto>.SuccessResult(new UserDto(1, "Ada"), "custom");

    [HttpGet("file")]
    public IActionResult File() => File("hello"u8.ToArray(), "text/plain", "hello.txt");

    [HttpGet("redirect")]
    public IActionResult RedirectAway() => Redirect("https://example.com/");

    [HttpGet("no-content")]
    public new IActionResult Empty() => NoContent();

    [HttpGet("string")]
    public string Text() => "plain";

    [HttpGet("login")]
    public LoginResult Login() => new() { Token = "t", StatusCode = "TWO_FACTOR_REQUIRED", Message = "Enter the code" };

    [HttpGet("payment")]
    public PaymentResult Payment() => new() { TransactionId = "TX1", Metadata = new() { ["paymentMethod"] = "card" } };

    [HttpGet("paged")]
    public DuckPagedResult Paged() => new()
    {
        Items = [new(1, "Ada")],
        Page = 2,
        PageSize = 1,
        TotalPages = 5,
        TotalItems = 5,
        HasNextPage = true,
        HasPreviousPage = true,
    };
}

[ApiController]
[Route("api/errors")]
public sealed class ErrorsController : ControllerBase
{
    [HttpGet("not-found")]
    public UserDto ThrowNotFound() => throw new NotFoundException("User", 42);

    [HttpGet("validation")]
    public UserDto ThrowValidation() => throw new ValidationException(
        [new KeyValuePair<string, string>("Email", "Email is required")]);

    [HttpGet("conflict")]
    public UserDto ThrowConflict() => throw new ConflictException("Email already taken");

    [HttpGet("unauthorized")]
    public UserDto ThrowUnauthorized() => throw new UnauthorizedException("Token expired");

    [HttpGet("forbidden")]
    public UserDto ThrowForbidden() => throw new ForbiddenAccessException("No access");

    [HttpGet("bad-request")]
    public UserDto ThrowBadRequest() => throw new BadRequestException("Bad input");

    [HttpGet("business")]
    public UserDto ThrowBusiness() => throw new BusinessException("Insufficient funds", "INSUFFICIENT_FUNDS");

    [HttpGet("timeout")]
    public UserDto ThrowTimeout() => throw new Exceptions.TimeoutException("Upstream timed out");

    [HttpGet("too-many")]
    public UserDto ThrowTooMany() => throw new TooManyRequestsException("Slow down");

    [HttpGet("unavailable")]
    public UserDto ThrowUnavailable() => throw new ServiceUnavailableException("Maintenance");

    [HttpGet("custom-status")]
    public UserDto ThrowCustomStatus() => throw new CustomHttpStatusException("Gone for good", 410, "RESOURCE_GONE");

    [HttpGet("unhandled")]
    public UserDto ThrowUnhandled() => throw new InvalidOperationException("connection string leaked: Server=db;Password=secret");

    [HttpGet("error-code-in-data")]
    public UserDto ThrowErrorCodeInData()
    {
        var ex = new InvalidOperationException("boom");
        ex.Data["ErrorCode"] = "CUSTOM_CODE";
        throw ex;
    }
}

[Route("plain")]
public sealed class PlainController : ControllerBase
{
    [HttpGet]
    public UserDto Get() => new(1, "Ada");
}

[ApiController]
[Route("health")]
public sealed class HealthController : ControllerBase
{
    [HttpGet]
    public UserDto Get() => new(1, "Ada");

    [HttpGet("boom")]
    public UserDto Boom() => throw new NotFoundException("nope");
}
