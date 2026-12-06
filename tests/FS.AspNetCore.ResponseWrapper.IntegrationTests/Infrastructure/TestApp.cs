using System.Net;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Middlewares;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

/// <summary>
/// In-memory ASP.NET Core host wired with ResponseWrapper, used to assert on the exact JSON a client receives.
/// </summary>
public sealed class TestApp : IAsyncDisposable
{
    private readonly WebApplication _app;

    private TestApp(WebApplication app)
    {
        _app = app;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public IServiceProvider Services => _app.Services;

    public static async Task<TestApp> StartAsync(
        Action<ResponseWrapperOptions>? configureOptions = null,
        Action<ErrorMessageConfiguration>? configureErrors = null,
        Action<IServiceCollection>? configureServices = null,
        bool useExceptionMiddleware = true)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services
            .AddControllers()
            .AddApplicationPart(typeof(TestApp).Assembly);

        builder.Services.AddResponseWrapper(
            options => configureOptions?.Invoke(options),
            errors => configureErrors?.Invoke(errors));

        configureServices?.Invoke(builder.Services);

        var app = builder.Build();

        if (useExceptionMiddleware)
        {
            app.UseMiddleware<GlobalExceptionHandlingMiddleware>();
        }

        app.MapControllers();
        await app.StartAsync(TestContext.Current.CancellationToken);

        return new TestApp(app);
    }

    public async Task<TestResponse> GetAsync(string url, Action<HttpRequestMessage>? configure = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        configure?.Invoke(request);
        return await SendAsync(request);
    }

    public async Task<TestResponse> PostAsync(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        return await SendAsync(request);
    }

    private async Task<TestResponse> SendAsync(HttpRequestMessage request)
    {
        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return new TestResponse(response.StatusCode, body, response.Headers, response.Content.Headers.ContentType?.MediaType);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }
}

public sealed record TestResponse(
    HttpStatusCode StatusCode,
    string Body,
    System.Net.Http.Headers.HttpResponseHeaders Headers,
    string? MediaType)
{
    public JsonElement Json => JsonElement.Parse(Body);

    public bool Has(string property) => Json.TryGetProperty(property, out _);
}
