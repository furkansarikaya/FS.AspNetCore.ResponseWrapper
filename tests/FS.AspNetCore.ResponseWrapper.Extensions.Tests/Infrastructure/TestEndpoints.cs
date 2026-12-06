using System.Text.Json.Serialization;
using FS.AspNetCore.ResponseWrapper.Caching;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Transformation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace FS.AspNetCore.ResponseWrapper.Extensions.Tests.Infrastructure;

public sealed record Account(int Id, string Name, [property: Mask(MaskStrategy.Email)] string Email, [property: Mask] string Secret);

public sealed record CachedItem(int Calls, string Name);

[JsonPolymorphic]
[JsonDerivedType(typeof(Circle), "circle")]
public abstract record Shape;

public sealed record Circle(int Calls, double Radius) : Shape;

/// <summary>An application envelope type with a member of its own.</summary>
public sealed class TaggedEnvelope : ApiResponse<Account>
{
    public string? Tag { get; set; }
}

public sealed class CallCounter
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public int Increment() => Interlocked.Increment(ref _count);
}

[ApiController]
[Route("api")]
public sealed class AccountsController(CallCounter calls) : ControllerBase
{
    [HttpGet("account")]
    public Account Account() => new(1, "Ada", "ada@example.com", "hunter2");

    [HttpGet("cached")]
    [OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]
    public CachedItem Cached() => new(calls.Increment(), "cached");

    [HttpGet("cached-account")]
    [HttpHead("cached-account")]
    [OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]
    public Account CachedAccount()
    {
        calls.Increment();
        return new(2, "Grace", "grace@example.com", "cobol");
    }

    [HttpGet("boom")]
    [OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]
    public CachedItem Boom()
    {
        calls.Increment();
        throw new InvalidOperationException("boom");
    }

    [HttpGet("cached-shape")]
    [OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]
    public Shape CachedShape() => new Circle(calls.Increment(), 2);

    [HttpGet("cached-typed/{id:int}")]
    [OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]
    public Results<Ok<Account>, NotFound> CachedTyped(int id)
    {
        calls.Increment();
        return id == 1 ? TypedResults.Ok(new Account(1, "Ada", "ada@example.com", "hunter2")) : TypedResults.NotFound();
    }

    [HttpGet("cached-tagged")]
    [OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]
    public TaggedEnvelope CachedTagged() => new()
    {
        Success = true,
        Data = new Account(calls.Increment(), "Ada", "ada@example.com", "hunter2"),
        Metadata = new ResponseMetadata { RequestId = "app-request" },
        Tag = "own",
    };

    [HttpGet("cached-invalid")]
    [OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]
    public CachedItem CachedInvalid()
    {
        calls.Increment();
        throw new ValidationException(new Dictionary<string, string[]> { ["name"] = ["required"] });
    }

    [HttpGet("cached-partial")]
    [OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]
    public async Task CachedPartial()
    {
        calls.Increment();
        Response.ContentType = "application/json";
        await Response.WriteAsync("{\"partial\":");
        await Response.Body.FlushAsync();
        throw new InvalidOperationException("after start");
    }
}
