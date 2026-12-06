using System.Net;
using System.Text.Json;
using System.Text;
using FS.AspNetCore.ResponseWrapper.Middlewares;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

/// <summary>How the test host turns exceptions into responses.</summary>
public enum ErrorPipeline
{
    /// <summary><c>app.UseExceptionHandler()</c> with the handler registered by <c>AddResponseWrapper</c>.</summary>
    ExceptionHandler,

    /// <summary>The obsolete <see cref="GlobalExceptionHandlingMiddleware"/>.</summary>
    LegacyMiddleware,

    /// <summary>No exception handling: exceptions reach the test server.</summary>
    None,
}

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
        ErrorPipeline errorPipeline = ErrorPipeline.ExceptionHandler,
        Action<IApplicationBuilder>? configurePipeline = null,
        Action<IEndpointRouteBuilder>? endpoints = null)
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
        configurePipeline?.Invoke(app);

        switch (errorPipeline)
        {
            case ErrorPipeline.ExceptionHandler:
                app.UseExceptionHandler();
                break;
            case ErrorPipeline.LegacyMiddleware:
#pragma warning disable CS0618 // The obsolete middleware is exercised on purpose.
                app.UseMiddleware<GlobalExceptionHandlingMiddleware>();
#pragma warning restore CS0618
                break;
        }

        app.MapControllers();
        endpoints?.Invoke(app);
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

    public async Task<TestResponse> PostJsonAsync(string url, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return await SendAsync(request);
    }

    private async Task<TestResponse> SendAsync(HttpRequestMessage request)
    {
        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return new TestResponse(
            response.StatusCode,
            body,
            response.Headers,
            response.Content.Headers.ContentType?.MediaType,
            response.Content.Headers.ContentType?.ToString());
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
    string? MediaType,
    string? ContentType = null)
{
    public JsonElement Json => JsonElement.Parse(Body);

    public bool Has(string property) => Json.TryGetProperty(property, out _);
}
