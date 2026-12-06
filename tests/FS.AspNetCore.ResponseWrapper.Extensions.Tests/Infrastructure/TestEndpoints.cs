using FS.AspNetCore.ResponseWrapper.Caching;
using FS.AspNetCore.ResponseWrapper.Transformation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace FS.AspNetCore.ResponseWrapper.Extensions.Tests.Infrastructure;

public sealed record Account(int Id, string Name, [property: Mask(MaskStrategy.Email)] string Email, [property: Mask] string Secret);

public sealed record CachedItem(int Calls, string Name);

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
}
