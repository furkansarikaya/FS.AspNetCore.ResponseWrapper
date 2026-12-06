using System.Text.Json.Serialization;
using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Mvc;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

public sealed record Comment(int Id, string Message);

public sealed record Post(int Id, string Title, Comment TopComment);

public sealed record HttpLog(string Url, int StatusCode);

public sealed record FileDto(string Name, Dictionary<string, string> Metadata);

/// <summary>An application envelope type derived from <see cref="ApiResponse{T}"/>.</summary>
public sealed class UserEnvelope : ApiResponse<UserDto>;

[JsonPolymorphic]
[JsonDerivedType(typeof(Circle), "circle")]
public abstract record Shape;

public sealed record Circle(double Radius) : Shape;

/// <summary>An <see cref="ObjectResult"/> that opts out of wrapping through <see cref="ISpecialResult"/>.</summary>
public sealed class SpecialObjectResult(object value) : ObjectResult(value), ISpecialResult;

public sealed class OrderResult : IHasStatusCode, IHasMessage
{
    public string? OrderId { get; set; }

    [JsonIgnore]
    public string? StatusCode { get; set; }

    [JsonIgnore]
    public string? Message { get; set; }
}

public sealed class PagedWithSummary
{
    public List<UserDto> Items { get; set; } = [];
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages { get; set; }
    public int TotalItems { get; set; }
    public bool HasNextPage { get; set; }
    public bool HasPreviousPage { get; set; }
    public string Summary { get; set; } = "";
}

public sealed class ExternalPage
{
    public UserDto[] Rows { get; init; } = [];
    public int Number { get; init; }
    public long Count { get; init; }
}

[ApiController]
[Route("api/envelope")]
public sealed class EnvelopeController(IResponseContext responseContext) : ControllerBase
{
    [HttpGet("comments")]
    public List<Comment> Comments() => [new(1, "first"), new(2, "second")];

    [HttpGet("derived-envelope")]
    public UserEnvelope DerivedEnvelope() => new() { Success = true, Data = new UserDto(1, "Ada"), Message = "own" };

    [HttpGet("shape")]
    public Shape GetShape() => new Circle(2);

    [HttpGet("shapes")]
    public List<Shape> GetShapes() => [new Circle(1)];

    [HttpGet("post")]
    public Post GetPost() => new(1, "Title", new Comment(9, "inner"));

    [HttpGet("http-log")]
    public HttpLog Log() => new("/x", 404);

    [HttpGet("file")]
    public FileDto File() => new("a.pdf", new() { ["author"] = "Ada" });

    [HttpGet("order")]
    public OrderResult Order() => new() { OrderId = "ORD-1", StatusCode = "ORDER_CREATED", Message = "Created" };

    [HttpGet("login")]
    public LoginResult Login() => new() { Token = "t", StatusCode = "TWO_FACTOR_REQUIRED", Message = "Enter the code" };

    [HttpGet("payment")]
    public PaymentResult Payment() => new() { TransactionId = "TX1", Metadata = new() { ["paymentMethod"] = "card" } };

    [HttpGet("paged-with-summary")]
    public PagedWithSummary PagedWithSummary() => new()
    {
        Items = [new(1, "Ada")],
        Page = 1,
        PageSize = 10,
        TotalPages = 1,
        TotalItems = 1,
        Summary = "kept",
    };

    [HttpGet("paged-interface")]
    public PagedResult<UserDto> PagedInterface() => new()
    {
        Items = [new(1, "Ada"), new(2, "Linus")],
        Page = 1,
        PageSize = 2,
        TotalPages = 3,
        TotalItems = 6_000_000_000,
        HasNextPage = true,
    };

    [HttpGet("external-page")]
    public ExternalPage External() => new() { Rows = [new(3, "Grace")], Number = 4, Count = 31 };

    [HttpGet("context")]
    public UserDto WithContext()
    {
        responseContext.Message = "From context";
        responseContext.StatusCode = "CONTEXT_CODE";
        responseContext.Metadata["source"] = "service";
        return new UserDto(1, "Ada");
    }

    [HttpGet("context-overrides-dto")]
    public LoginResult ContextOverridesDto()
    {
        responseContext.Message = "Context wins";
        responseContext.Metadata["paymentMethod"] = "context";
        return new LoginResult { StatusCode = "DTO_CODE", Message = "DTO message" };
    }

    [HttpGet("skip")]
    [SkipApiResponseWrapper("raw contract")]
    public UserDto Skipped() => new(1, "Ada");

    [HttpGet("null")]
    public UserDto? Null() => null;

    [HttpGet("stream")]
    public Stream Stream() => new MemoryStream("raw bytes"u8.ToArray());

    [HttpGet("ok-stream")]
    public IActionResult OkStream() => Ok(new MemoryStream("raw bytes"u8.ToArray()));

    [HttpGet("special")]
    public IActionResult Special() => new SpecialObjectResult(new UserDto(1, "Ada"));

    [HttpGet("special-error")]
    public IActionResult SpecialError() => new SpecialObjectResult(new { reason = "locked" }) { StatusCode = 409 };
}

[ApiController]
[Route("api/skipped-controller")]
[SkipApiResponseWrapper]
public sealed class SkippedController : ControllerBase
{
    [HttpGet]
    public UserDto Get() => new(1, "Ada");
}
