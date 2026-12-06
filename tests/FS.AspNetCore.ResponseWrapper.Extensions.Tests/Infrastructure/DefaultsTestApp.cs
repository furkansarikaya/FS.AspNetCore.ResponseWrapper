using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace FS.AspNetCore.ResponseWrapper.Extensions.Tests.Infrastructure;

/// <summary>In-memory host set up the way the README tells users to: AddResponseWrapperDefaults + UseResponseWrapperDefaults.</summary>
public sealed class DefaultsTestApp : IAsyncDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private readonly WebApplication _app;

    private DefaultsTestApp(WebApplication app, FakeTimeProvider time)
    {
        _app = app;
        Time = time;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public FakeTimeProvider Time { get; }

    public CallCounter Calls => _app.Services.GetRequiredService<CallCounter>();

    public IServiceProvider Services => _app.Services;

    public static async Task<DefaultsTestApp> StartAsync(
        Action<IServiceCollection, FakeTimeProvider>? configureServices = null,
        Action<WebApplication>? usePipeline = null)
    {
        var time = new FakeTimeProvider(Start);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddSingleton<CallCounter>();
        builder.Services.AddControllers().AddApplicationPart(typeof(DefaultsTestApp).Assembly);
        configureServices?.Invoke(builder.Services, time);

        var app = builder.Build();
        if (usePipeline is null)
        {
            app.UseResponseWrapperDefaults();
        }
        else
        {
            usePipeline(app);
        }

        app.MapControllers();
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new DefaultsTestApp(app, time);
    }

    public Task<Reply> GetAsync(string url, Action<HttpRequestMessage>? configure = null) =>
        SendAsync(HttpMethod.Get, url, configure);

    public async Task<Reply> SendAsync(HttpMethod method, string url, Action<HttpRequestMessage>? configure = null)
    {
        using var request = new HttpRequestMessage(method, url);
        configure?.Invoke(request);
        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return new Reply(response.StatusCode, body, response.Headers, response.Content.Headers.ContentType?.ToString());
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }
}

public sealed record Reply(
    HttpStatusCode StatusCode,
    string Body,
    HttpResponseHeaders? Headers = null,
    string? ContentType = null)
{
    public string? Header(string name) =>
        Headers is not null && Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    public JsonElement Json => JsonElement.Parse(Body);

    public JsonElement Data => Json.GetProperty("data");

    public JsonElement Metadata => Json.GetProperty("metadata");
}

/// <summary>An application-registered store, standing in for Redis: proves the store is the application's choice.</summary>
public sealed class RecordingOutputCacheStore(TimeProvider time) : IOutputCacheStore
{
    private readonly Dictionary<string, (byte[] Value, DateTimeOffset ExpiresAt)> _entries = [];

    public int Writes { get; private set; }

    public ValueTask<byte[]?> GetAsync(string key, CancellationToken cancellationToken) =>
        ValueTask.FromResult(_entries.TryGetValue(key, out var e) && e.ExpiresAt > time.GetUtcNow() ? e.Value : null);

    public ValueTask SetAsync(string key, byte[] value, string[]? tags, TimeSpan validFor, CancellationToken cancellationToken)
    {
        Writes++;
        _entries[key] = (value, time.GetUtcNow() + validFor);
        return ValueTask.CompletedTask;
    }

    public ValueTask EvictByTagAsync(string tag, CancellationToken cancellationToken) => ValueTask.CompletedTask;
}
