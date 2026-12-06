using System.ComponentModel.DataAnnotations;
using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ValidationException = FS.AspNetCore.ResponseWrapper.Exceptions.ValidationException;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

// MVC reads validation attributes of record primary-constructor parameters, not of the generated properties.
public sealed record SignUpRequest([Required] string? Email, [Range(1, 120)] int Age);

public sealed class PaymentDeclinedException(string message) : Exception(message);

public class DomainException(string message) : Exception(message);

public sealed class OrderLockedException(string message) : DomainException(message);

public sealed class PaymentFailedException(string message) : ApplicationExceptionBase(message, "PAYMENT_FAILED");

[ApiController]
[Route("api/error-paths")]
public sealed class ErrorPathsController(IResponseContext responseContext) : ControllerBase
{
    [HttpPost("sign-up")]
    public UserDto SignUp(SignUpRequest request) => new(1, request.Email!);

    [HttpGet("not-found-message")]
    public IActionResult NotFoundMessage() => NotFound("User 5 missing");

    [HttpGet("not-found-empty")]
    public IActionResult NotFoundEmpty() => NotFound();

    [HttpGet("blocking-not-found")]
    public UserDto BlockingNotFound() =>
        Task.FromException<UserDto>(new Exceptions.NotFoundException("User", 5)).Result;

    [HttpGet("typed-problem")]
    public IActionResult TypedProblem()
    {
        var problem = new ProblemDetails
        {
            Status = 402,
            Title = "Out of credit",
            Detail = "Your balance is 30, the order costs 50.",
            Type = "https://example.com/probs/out-of-credit",
            Instance = "/accounts/12345/orders/7",
        };
        problem.Extensions["balance"] = 30;
        return new ObjectResult(problem) { StatusCode = 402 };
    }

    [HttpGet("bad-request-object")]
    public IActionResult BadRequestObject() => BadRequest(new { reason = "quota" });

    [HttpGet("validation-message")]
    public UserDto ValidationMessage() => throw new ValidationException("Email is required");

    [HttpGet("validation-fields")]
    public UserDto ValidationFields() => throw new ValidationException(
        new Dictionary<string, string[]> { ["email"] = ["required"], ["age"] = ["too low"] });

    [HttpGet("validation-fields-message")]
    public UserDto ValidationFieldsMessage() => throw new ValidationException(
        new Dictionary<string, string[]> { ["email"] = ["already taken"] }, "Registration failed");

    [HttpGet("system-unauthorized")]
    public UserDto SystemUnauthorized() => throw new UnauthorizedAccessException("Access to C:\\secrets\\key.pem denied");

    // What Kestrel throws when an action reads a body over MaxRequestBodySize.
    [HttpGet("body-too-large")]
    public UserDto BodyTooLarge() =>
        throw new BadHttpRequestException("Request body too large. The max request body size is 100 bytes.", 413);

    [HttpGet("application-exception")]
    public UserDto ApplicationError() => throw new ApplicationException("db host 10.0.0.5 unreachable");

    [HttpGet("payment-declined")]
    public UserDto PaymentDeclined() => throw new PaymentDeclinedException("Card declined");

    [HttpGet("order-locked")]
    public UserDto OrderLocked() => throw new OrderLockedException("Order is locked");

    [HttpGet("payment-failed")]
    public UserDto PaymentFailed() => throw new PaymentFailedException("gateway internals");

    [HttpGet("expose-message")]
    public UserDto ExposeMessage()
    {
        var ex = new InvalidOperationException("Order already shipped");
        ex.Data["ExposeMessage"] = true;
        throw ex;
    }

    [HttpGet("timeout")]
    public UserDto ThrowTimeout() => throw new Exceptions.TimeoutException("upstream");

    [HttpGet("started")]
    public async Task Started()
    {
        Response.ContentType = "text/plain";
        await Response.WriteAsync("partial");
        await Response.Body.FlushAsync();
        throw new InvalidOperationException("after start");
    }

    [HttpGet("result/ok")]
    public Result<UserDto> ResultOk() => new UserDto(1, "Ada");

    [HttpGet("result/ok-with-envelope")]
    public Result<UserDto> ResultOkWithEnvelope() =>
        Result<UserDto>.Success(new UserDto(1, "Ada"))
            .WithMessage("Loaded")
            .WithStatusCode("USER_LOADED")
            .WithMetadata("cache", "miss");

    [HttpGet("result/created")]
    public Result<UserDto> ResultCreated() => Result<UserDto>.Success(new UserDto(9, "Grace")).WithHttpStatus(201);

    [HttpGet("result/not-found")]
    public Result<UserDto> ResultNotFound() => Error.NotFound("User 7 was not found", "USER_NOT_FOUND");

    [HttpGet("result/validation")]
    public Result<UserDto> ResultValidation() =>
        Error.Validation(new Dictionary<string, string[]> { ["email"] = ["invalid"] });

    [HttpGet("result/bind")]
    public Result<UserDto> ResultBind() =>
        Result<int>.Success(7)
            .WithMessage("Customer found")
            .WithMetadata("step", "customer")
            .Bind(id => Result<UserDto>.Success(new UserDto(id, "Ada")));

    [HttpGet("result/created-excluded")]
    public Result<UserDto> ResultCreatedExcluded() => Result<UserDto>.Success(new UserDto(9, "Grace")).WithHttpStatus(201);

    [HttpGet("result/no-value")]
    public Result ResultNoValue() => Result.Success().WithMessage("Deleted");

    [HttpGet("result/not-found-with-metadata")]
    public Result<UserDto> ResultNotFoundWithMetadata() =>
        Result<UserDto>.Failure(Error.NotFound("User 9 does not exist", "USER_NOT_FOUND"))
            .WithMetadata("retryable", false)
            .WithMetadata("code", "IGNORED");

    [HttpGet("problem-object-without-status")]
    public ObjectResult ProblemObjectWithoutStatus() => new(new ProblemDetails { Status = 409, Title = "Locked" });

    [HttpGet("not-found-envelope")]
    public IActionResult NotFoundEnvelope() => NotFound(Models.ApiResponse<UserDto>.ErrorResult("own envelope"));

    [HttpGet("result/null-envelope")]
    public Result<Models.ApiResponse<UserDto>?> ResultNullEnvelope() => Result<Models.ApiResponse<UserDto>?>.Success(null);

    [HttpGet("result/overrides-context")]
    public Result<UserDto> ResultOverridesContext()
    {
        responseContext.Message = "from context";
        responseContext.StatusCode = "CONTEXT";
        return Result<UserDto>.Success(new UserDto(1, "Ada")).WithMessage("from result");
    }
}

/// <summary>A controller without <c>[ApiController]</c>: not wrapped while <c>WrapOnlyApiControllers</c> is on.</summary>
[Route("plain-error-paths")]
public sealed class PlainErrorPathsController : ControllerBase
{
    [HttpGet("not-found")]
    public UserDto NotFoundError() => throw new NotFoundException("Order", 7);

    [HttpGet("result-not-found")]
    public Result<UserDto> ResultNotFound() => Error.NotFound("User 7 was not found");
}
