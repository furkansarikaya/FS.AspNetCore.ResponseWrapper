using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Time.Testing;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;

public sealed record Product(int Calls, string Name, string Note, decimal Price);

public sealed record UserView(int Calls, string? User);

/// <summary>A class the XML formatters can write (records without a parameterless constructor fall back to JSON).</summary>
public sealed class Part
{
    public int Calls { get; set; }

    public string? Name { get; set; }
}

/// <summary>
/// A type an application lists in <c>ExcludedTypes</c> whose JSON looks like an envelope: a root <c>success</c> and a
/// root <c>metadata</c> object of its own.
/// </summary>
public sealed record EnvelopeShapedReport(bool Success, int Calls, EnvelopeShapedReport.Info Metadata)
{
    public sealed record Info(string RequestId, string Timestamp);

    public static EnvelopeShapedReport Create(int calls) => new(true, calls, new Info("report-request", "report-time"));
}

[ApiController]
[Route("api/cached")]
[OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]
public sealed class CachedController(CallCounter calls, TimeProvider time) : ControllerBase
{
    // Escaped characters and a decimal check that cached data is replayed byte for byte.
    [HttpGet("products")]
    public Product Products() => new(calls.Increment(), "Widget", "ünïcode \"quoted\" <tag>", 1.50m);

    [HttpGet("slow")]
    public Product Slow()
    {
        ((FakeTimeProvider)time).Advance(TimeSpan.FromMilliseconds(500));
        return new Product(calls.Increment(), "Slow", "", 0m);
    }

    [HttpGet("missing")]
    public IActionResult Missing()
    {
        calls.Increment();
        return NotFound();
    }

    [HttpGet("failed")]
    public ApiResponse<Product> Failed()
    {
        calls.Increment();
        return ApiResponse<Product>.ErrorResult("Not available");
    }

    [HttpGet("cookie")]
    public Product Cookie()
    {
        Response.Cookies.Append("session", "abc");
        return new Product(calls.Increment(), "Cookie", "", 0m);
    }

    [HttpGet("no-store")]
    public Product NoStore()
    {
        Response.Headers.CacheControl = "no-store";
        return new Product(calls.Increment(), "NoStore", "", 0m);
    }

    [HttpGet("excluded-report")]
    public EnvelopeShapedReport ExcludedReport() => EnvelopeShapedReport.Create(calls.Increment());

    [HttpGet("me")]
    public UserView Me() => new(calls.Increment(), User.Identity?.Name);

    [HttpGet("me-per-user")]
    [OutputCache(PolicyName = TestPolicies.PerUser)]
    public UserView MePerUser() => new(calls.Increment(), User.Identity?.Name);

    [HttpGet("no-etag")]
    [OutputCache(PolicyName = TestPolicies.NoETag)]
    public Product NoETag() => new(calls.Increment(), "NoETag", "", 0m);

    [HttpGet("part")]
    public Part GetPart() => new() { Calls = calls.Increment(), Name = "bolt" };

    [HttpGet("with-etag")]
    public Product WithETag()
    {
        Response.Headers.ETag = "\"app-etag\"";
        return new Product(calls.Increment(), "WithETag", "", 0m);
    }
}
