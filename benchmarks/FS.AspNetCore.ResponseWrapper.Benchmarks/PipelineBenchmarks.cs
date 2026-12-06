using BenchmarkDotNet.Attributes;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FS.AspNetCore.ResponseWrapper.Benchmarks;

/// <summary>
/// End-to-end request cost through TestServer: raw vs wrapped success (MVC and minimal APIs) and the error paths
/// (exception through the exception handler vs <c>Result</c> failure). Absolute numbers include TestServer
/// overhead; compare ratios between runs.
/// </summary>
[MemoryDiagnoser]
public class PipelineBenchmarks
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [GlobalSetup]
    public void Setup()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(PipelineBenchmarks).Assembly);
        builder.Services.AddResponseWrapper(o => o.ExcludedPaths = ["/raw"]);

        _app = builder.Build();
        _app.UseExceptionHandler();
        _app.MapControllers();
        MapMinimalEndpoints(_app);
        _app.StartAsync().GetAwaiter().GetResult();
        _client = _app.GetTestClient();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _app.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Benchmark(Baseline = true)]
    public Task<string> Raw_Object() => _client.GetStringAsync("/raw/item");

    [Benchmark]
    public Task<string> Wrapped_Object() => _client.GetStringAsync("/bench/item");

    [Benchmark]
    public Task<string> Raw_Collection100() => _client.GetStringAsync("/raw/list");

    [Benchmark]
    public Task<string> Wrapped_Collection100() => _client.GetStringAsync("/bench/list");

    [Benchmark]
    public Task<string> Raw_NestedGraph() => _client.GetStringAsync("/raw/nested");

    [Benchmark]
    public Task<string> Wrapped_NestedGraph() => _client.GetStringAsync("/bench/nested");

    [Benchmark]
    public Task<string> MinimalRaw_Object() => _client.GetStringAsync("/raw/minimal/item");

    [Benchmark]
    public Task<string> MinimalWrapped_Object() => _client.GetStringAsync("/minimal/item");

    [Benchmark]
    public Task<string> MinimalWrapped_TypedOk() => _client.GetStringAsync("/minimal/typed");

    [Benchmark]
    public Task<string> MinimalWrapped_ResultSuccess() => _client.GetStringAsync("/minimal/result");

    [Benchmark]
    public Task<string> Error_NotFoundException() => GetErrorAsync("/bench/missing");

    [Benchmark]
    public Task<string> Error_ResultFailure() => GetErrorAsync("/bench/result-missing");

    [Benchmark]
    public Task<string> MinimalError_NotFoundException() => GetErrorAsync("/minimal/missing");

    [Benchmark]
    public Task<string> MinimalError_ResultFailure() => GetErrorAsync("/minimal/result-missing");

    [Benchmark]
    public Task<string> MinimalError_ProblemResult() => GetErrorAsync("/minimal/problem");

    private async Task<string> GetErrorAsync(string url)
    {
        using var response = await _client.GetAsync(url);
        return await response.Content.ReadAsStringAsync();
    }

    private static void MapMinimalEndpoints(WebApplication app)
    {
        var item = BenchController.SampleItem;
        app.MapGet("/raw/minimal/item", () => item);

        var api = app.MapGroup("/minimal").WithResponseWrapper();
        api.MapGet("/item", () => item);
        api.MapGet("/typed", () => TypedResults.Ok(item));
        api.MapGet("/result", Result<Item> () => item);
        api.MapGet("/missing", Item () => throw new NotFoundException("Item", 404));
        api.MapGet("/result-missing", Result<Item> () => Error.NotFound("Item 404 was not found", "ITEM_NOT_FOUND"));
        api.MapGet("/problem", () => TypedResults.Problem(detail: "Item 404 was not found", statusCode: 404));
    }
}

public sealed record Item(int Id, string Name, decimal Price, DateTime CreatedAt);

public sealed record Order(int Id, Item[] Lines, Customer Customer);

public sealed record Customer(int Id, string Name, Address Address);

public sealed record Address(string City, string Country);

[ApiController]
public sealed class BenchController : ControllerBase
{
    internal static readonly Item SampleItem = new(1, "Keyboard", 49.9m, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    private static readonly List<Item> SampleList = Enumerable.Range(1, 100)
        .Select(i => SampleItem with { Id = i })
        .ToList();

    private static readonly Order SampleOrder = new(
        1,
        [.. SampleList.Take(10)],
        new Customer(1, "Ada", new Address("Istanbul", "TR")));

    [HttpGet("raw/item")]
    [HttpGet("bench/item")]
    public Item GetItem() => SampleItem;

    [HttpGet("raw/list")]
    [HttpGet("bench/list")]
    public List<Item> GetList() => SampleList;

    [HttpGet("raw/nested")]
    [HttpGet("bench/nested")]
    public Order GetNested() => SampleOrder;

    [HttpGet("bench/missing")]
    public Item Missing() => throw new NotFoundException("Item", 404);

    [HttpGet("bench/result-missing")]
    public Result<Item> ResultMissing() => Error.NotFound("Item 404 was not found", "ITEM_NOT_FOUND");
}
