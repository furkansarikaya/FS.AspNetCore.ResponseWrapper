using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;

/// <summary>
/// In-memory host with ResponseWrapper and ResponseWrapper caching, driven by a <see cref="FakeTimeProvider"/>.
/// Every app owns its call counter, clock and log sink; nothing is shared between tests.
/// </summary>
public sealed class CachingTestApp : IAsyncDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private readonly WebApplication _app;

    private CachingTestApp(WebApplication app, FakeTimeProvider time, ListLoggerProvider logs)
    {
        _app = app;
        Time = time;
        Logs = logs;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public FakeTimeProvider Time { get; }

    public ListLoggerProvider Logs { get; }

    public CallCounter Calls => _app.Services.GetRequiredService<CallCounter>();

    public IServiceProvider Services => _app.Services;

    /// <param name="configureCaching">Configures <c>AddResponseWrapperCaching</c>.</param>
    /// <param name="configureServices">Extra service registrations, applied last.</param>
    /// <param name="usePipelineCaching">Adds caching to the pipeline; defaults to <c>app.UseResponseWrapperCaching()</c>.</param>
    /// <param name="addCachingServices">Calls <c>AddResponseWrapperCaching</c>.</param>
    public static async Task<CachingTestApp> StartAsync(
        Action<ResponseWrapperCachingOptions>? configureCaching = null,
        Action<IServiceCollection>? configureServices = null,
        Action<WebApplication>? usePipelineCaching = null,
        bool addCachingServices = true)
    {
        var time = new FakeTimeProvider(Start);
        var logs = new ListLoggerProvider();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Logging.AddFilter("FS.AspNetCore.ResponseWrapper.Caching", LogLevel.Debug);

        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddSingleton<CallCounter>();
        builder.Services
            .AddControllers()
            .AddApplicationPart(typeof(CachingTestApp).Assembly);
        builder.Services.AddResponseWrapper();
        builder.Services
            .AddAuthentication(TestAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, null);

        if (addCachingServices)
        {
            builder.Services.AddResponseWrapperCaching(options =>
            {
                options.AddPolicy(TestPolicies.PerUser, p => p.VaryByUser = true);
                options.AddPolicy(TestPolicies.NoETag, p => p.EnableETag = false);
                configureCaching?.Invoke(options);
            });
        }

        configureServices?.Invoke(builder.Services);

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();

        if (usePipelineCaching is null)
        {
            app.UseResponseWrapperCaching();
        }
        else
        {
            usePipelineCaching(app);
        }

        app.MapControllers();
        MinimalEndpoints.Map(app);

        await app.StartAsync(TestContext.Current.CancellationToken);
        return new CachingTestApp(app, time, logs);
    }

    public async Task<CachedResponse> GetAsync(string url, Action<HttpRequestMessage>? configure = null) =>
        await SendAsync(HttpMethod.Get, url, configure);

    public async Task<CachedResponse> SendAsync(HttpMethod method, string url, Action<HttpRequestMessage>? configure = null)
    {
        using var request = new HttpRequestMessage(method, url);
        configure?.Invoke(request);
        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return new CachedResponse(response.StatusCode, body, response.Headers, response.Content.Headers);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }
}

public static class TestPolicies
{
    public const string PerUser = "per-user";
    public const string NoETag = "no-etag";
    public const string Tagged = "tagged";
    public const string Expiring = "expiring";
}

public sealed record CachedResponse(
    HttpStatusCode StatusCode,
    string Body,
    HttpResponseHeaders Headers,
    HttpContentHeaders ContentHeaders)
{
    public JsonElement Json => JsonElement.Parse(Body);

    public JsonElement Metadata => Json.GetProperty("metadata");

    /// <summary>The exact <c>data</c> text as sent on the wire.</summary>
    public string RawData => Json.GetProperty("data").GetRawText();

    public string? Header(string name) =>
        Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
}

public sealed class CallCounter
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public int Increment() => Interlocked.Increment(ref _count);
}

public static class HttpRequestMessageExtensions
{
    public static void AsUser(this HttpRequestMessage request, string user) =>
        request.Headers.Add(TestAuthHandler.UserHeader, user);

    public static void WithCorrelationId(this HttpRequestMessage request, string correlationId) =>
        request.Headers.Add("X-Correlation-ID", correlationId);
}

/// <summary>
/// Minimal API endpoints. Envelopes are built by hand and returned from wrapped endpoints (the filter writes an
/// <c>ApiResponse&lt;T&gt;</c> unchanged), so a test controls every metadata value.
/// </summary>
public static class MinimalEndpoints
{
    public sealed record Item(int Calls, string Name);

    public static void Map(WebApplication app)
    {
        app.MapGet("/minimal/plain", (CallCounter calls) => new Item(calls.Increment(), "plain"))
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        app.MapMethods("/minimal/head", [HttpMethods.Get, HttpMethods.Head], (CallCounter calls) => new Item(calls.Increment(), "head"))
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        app.MapMethods("/minimal/head-wrapped", [HttpMethods.Get, HttpMethods.Head], (CallCounter calls) => new Item(calls.Increment(), "head"))
            .WithResponseWrapper()
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        // Not an envelope, but has a top-level "metadata" object of its own.
        app.MapGet("/minimal/own-metadata", (CallCounter calls) => new
            {
                Calls = calls.Increment(),
                Metadata = new { RequestId = "user-request", Timestamp = "user-time", ExecutionTimeMs = 42 },
            })
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        // Not wrapped, but shaped like an envelope: a root boolean "success" and a root "metadata" object.
        app.MapGet("/minimal/own-envelope-shape", (CallCounter calls) => new
            {
                Success = true,
                Calls = calls.Increment(),
                Metadata = new { RequestId = "user-request", Timestamp = "user-time" },
            })
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        // Wrapped endpoint, but tests list EnvelopeShapedReport in ExcludedTypes: written as plain JSON.
        app.MapGet("/minimal/excluded-report", (CallCounter calls) => EnvelopeShapedReport.Create(calls.Increment()))
            .WithResponseWrapper()
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        app.MapGet("/minimal/text", (CallCounter calls) => $"text {calls.Increment()}")
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        app.MapGet("/minimal/envelope", (HttpContext context, CallCounter calls, TimeProvider time) =>
                Results.Ok(new ApiResponse<Item>
                {
                    Success = true,
                    Data = new Item(calls.Increment(), "enveloped"),
                    Metadata = new ResponseMetadata
                    {
                        RequestId = context.TraceIdentifier,
                        Timestamp = time.GetUtcNow().UtcDateTime,
                        Path = context.Request.Path,
                        Method = context.Request.Method,
                    },
                }))
            .WithResponseWrapper()
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        // Clears the internal stored-at header, as an application that resets response headers would.
        app.MapGet("/minimal/without-stored-at", (HttpContext context, CallCounter calls, TimeProvider time) =>
            {
                context.Response.Headers.Remove("X-ResponseWrapper-Stored-At");
                return Results.Ok(new ApiResponse<Item>
                {
                    Success = true,
                    Data = new Item(calls.Increment(), "no-stored-at"),
                    Metadata = new ResponseMetadata { RequestId = context.TraceIdentifier, Timestamp = time.GetUtcNow().UtcDateTime },
                });
            })
            .WithResponseWrapper()
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        app.MapGet("/minimal/typed", (CallCounter calls) => new Item(calls.Increment(), "typed"))
            .CacheOutput(policy => policy.AddPolicy<ResponseWrapperCachePolicy>());

        // The documented way to keep a per-request metadata value fresh: vary the policy on what it depends on.
        app.MapGet("/minimal/tenant-varied", (CallCounter calls) => new Item(calls.Increment(), "tenant"))
            .WithResponseWrapper()
            .CacheOutput(policy => policy.AddPolicy<ResponseWrapperCachePolicy>().SetVaryByHeader(TenantMetadataProvider.Header));

        app.MapGet("/minimal/tenant", (CallCounter calls) => new Item(calls.Increment(), "tenant"))
            .WithResponseWrapper()
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        app.MapGet("/minimal/tagged", (CallCounter calls) => new Item(calls.Increment(), "tagged"))
            .CacheOutput(TestPolicies.Tagged);

        app.MapGet("/minimal/short", (CallCounter calls) => new Item(calls.Increment(), "short"))
            .CacheOutput(TestPolicies.Expiring);

        app.MapPost("/minimal/post", (CallCounter calls) => new Item(calls.Increment(), "post"))
            .CacheOutput(ResponseWrapperCaching.PolicyName);

        // Answers its own conditional request: its ETag must reach the client.
        app.MapGet("/minimal/own-304", (HttpContext context, CallCounter calls) =>
            {
                calls.Increment();
                context.Response.Headers.ETag = "\"v1\"";
                return TypedResults.StatusCode(StatusCodes.Status304NotModified);
            })
            .CacheOutput(ResponseWrapperCaching.PolicyName);
    }
}
