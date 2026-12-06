using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests.Infrastructure;

/// <summary>
/// In-memory host with ResponseWrapper, Swashbuckle and the add-on. Every app owns its services; nothing is shared
/// between tests. <c>/api/legacy</c> is an excluded path and <see cref="InternalDto"/> an excluded type.
/// </summary>
public sealed class SwaggerTestApp : IAsyncDisposable
{
    private readonly WebApplication _app;

    private SwaggerTestApp(WebApplication app)
    {
        _app = app;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public IServiceProvider Services => _app.Services;

    public static async Task<SwaggerTestApp> StartAsync(
        Action<ResponseWrapperOptions>? configureWrapper = null,
        Action<ResponseWrapperOpenApiOptions>? configureOpenApi = null,
        Action<IServiceCollection>? configureServices = null,
        bool addAddOn = true,
        bool addControllers = true)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        if (addControllers)
        {
            builder.Services.AddControllers().AddApplicationPart(typeof(SwaggerTestApp).Assembly);
        }

        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();
        builder.Services.AddResponseWrapper(options =>
        {
            options.ExcludedPaths = ["/api/legacy"];
            options.ExcludedTypes = [typeof(InternalDto)];
            options.MapPagination<CustomPage, UserDto>(
                page => page.Rows,
                page => new PaginationMetadata { Page = 1, PageSize = 10, TotalPages = 1, TotalItems = page.Total });
            configureWrapper?.Invoke(options);
        });

        if (addAddOn)
        {
            builder.Services.AddResponseWrapperSwashbuckle(configureOpenApi);
        }

        configureServices?.Invoke(builder.Services);

        var app = builder.Build();
        app.UseSwagger(); // before the exception handler: a failing document must throw, not become a 500 envelope
        app.UseExceptionHandler();
        if (addControllers)
        {
            app.MapControllers();
        }

        MinimalEndpoints.Map(app);

        await app.StartAsync(TestContext.Current.CancellationToken);
        return new SwaggerTestApp(app);
    }

    public async Task<string> GetDocumentTextAsync() =>
        await Client.GetStringAsync("/swagger/v1/swagger.json", TestContext.Current.CancellationToken);

    public async Task<JsonNode> GetDocumentAsync() => JsonNode.Parse(await GetDocumentTextAsync())!;

    public async Task<JsonNode> GetJsonAsync(string url)
    {
        using var response = await Client.GetAsync(url, TestContext.Current.CancellationToken);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
    }

    public async Task<(System.Net.HttpStatusCode Status, JsonNode Body)> SendAsync(HttpMethod method, string url, string? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        }

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);
        return (response.StatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }
}

public static class DocumentExtensions
{
    /// <summary>The response schema of an operation, e.g. <c>Schema(doc, "/api/users/{id}", "get", "200")</c>.</summary>
    public static JsonNode? Schema(this JsonNode doc, string path, string method, string status, string contentType = "application/json") =>
        doc["paths"]?[path]?[method]?["responses"]?[status]?["content"]?[contentType]?["schema"];

    public static string? RefId(this JsonNode? schema) => schema?["$ref"]?.GetValue<string>()?.Split('/')[^1];

    public static JsonNode Component(this JsonNode doc, string id) => doc["components"]!["schemas"]![id]!;
}
