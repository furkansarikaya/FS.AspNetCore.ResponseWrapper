using System.Text.Json;
using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSwag.AspNetCore;
using NSwag.Generation.AspNetCore;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests.Infrastructure;

/// <summary>In-memory host with ResponseWrapper, NSwag and the test controllers and endpoints. Nothing is shared between apps.</summary>
public sealed class NSwagTestApp : IAsyncDisposable
{
    public const string DocumentPath = "/swagger/v1/swagger.json";

    private readonly WebApplication _app;

    private NSwagTestApp(WebApplication app)
    {
        _app = app;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public IServiceProvider Services => _app.Services;

    /// <summary>The options that the snapshot tests use: an excluded path, an excluded type and a mapped page.</summary>
    public static void ConfigureSnapshotOptions(ResponseWrapperOptions options)
    {
        options.ExcludedPaths = ["/api/internal"];
        options.ExcludedTypes = [typeof(ExcludedPayload)];
        options.MapPagination<CustomPage, UserDto>(
            page => page.Rows,
            page => new PaginationMetadata { Page = 1, PageSize = 10, TotalPages = 1, TotalItems = page.Total });
    }

    public static async Task<NSwagTestApp> StartAsync(
        Action<ResponseWrapperOptions>? configureWrapper = null,
        Action<ResponseWrapperOpenApiOptions>? configureOpenApi = null,
        Action<IServiceCollection>? configureServices = null,
        bool addWrapperToDocument = true,
        bool registerResponseWrapper = true,
        Action<AspNetCoreOpenApiDocumentGeneratorSettings>? configureDocument = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero)));
        builder.Services.AddControllers().AddApplicationPart(typeof(NSwagTestApp).Assembly);
        builder.Services.AddEndpointsApiExplorer();
        if (registerResponseWrapper)
        {
            builder.Services.AddResponseWrapper(configureWrapper);
        }

        builder.Services.AddResponseWrapperNSwag(configureOpenApi);
        builder.Services.AddOpenApiDocument((settings, services) =>
        {
            settings.Title = "Test API";
            // The core ships XML docs that NSwag reads lazily from a shared cache; snapshots must not depend on that.
            settings.SchemaSettings.UseXmlDocumentation = false;
            if (addWrapperToDocument)
            {
                settings.AddResponseWrapper(services);
            }

            configureDocument?.Invoke(settings);
        });
        configureServices?.Invoke(builder.Services);

        var app = builder.Build();
        if (registerResponseWrapper)
        {
            app.UseExceptionHandler();
        }

        app.UseOpenApi();
        app.MapControllers();
        if (registerResponseWrapper)
        {
            TestMinimalEndpoints.Map(app);
        }

        await app.StartAsync(TestContext.Current.CancellationToken);
        return new NSwagTestApp(app);
    }

    /// <summary>The generated document, without the generator version line that changes with every NSwag update.</summary>
    public async Task<JsonObject> GetDocumentAsync()
    {
        var json = await Client.GetStringAsync(DocumentPath);
        var document = JsonNode.Parse(json)!.AsObject();
        document.Remove("x-generator");
        return document;
    }

    public async Task<string> GetDocumentJsonAsync() =>
        (await GetDocumentAsync()).ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();
}
