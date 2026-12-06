using System.Text;
using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Tests.Infrastructure;

/// <summary>
/// In-memory host with ResponseWrapper, Microsoft.AspNetCore.OpenApi and the test controllers and minimal endpoints.
/// The same server answers API calls and serves <c>/openapi/{documentName}.json</c>, so documentation and runtime
/// output can be compared.
/// </summary>
public sealed class OpenApiTestApp : IAsyncDisposable
{
    private readonly WebApplication _app;

    private OpenApiTestApp(WebApplication app)
    {
        _app = app;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public IServiceProvider Services => _app.Services;

    /// <summary>Options every app starts from: the test types are paged and excluded the same way everywhere.</summary>
    public static void DefaultWrapperOptions(ResponseWrapperOptions options)
    {
        options.ExcludedPaths = ["/api/legacy"];
        options.ExcludedTypes = [typeof(ExportFile)];
        options.MapPagination<ExternalPage, UserDto>(
            page => page.Rows,
            page => new PaginationMetadata { Page = 1, PageSize = page.Rows.Count, TotalPages = 1, TotalItems = page.Total });
    }

    /// <param name="configureWrapper">Applied after <see cref="DefaultWrapperOptions"/>.</param>
    /// <param name="configureServices">
    /// Registers the OpenAPI services; defaults to <c>AddOpenApi()</c> plus <c>AddResponseWrapperOpenApi()</c>.
    /// </param>
    /// <param name="mapEndpoints">Maps extra endpoints after the OpenAPI document and the test endpoints.</param>
    public static async Task<OpenApiTestApp> StartAsync(
        Action<ResponseWrapperOptions>? configureWrapper = null,
        Action<IServiceCollection>? configureServices = null,
        Action<IEndpointRouteBuilder>? mapEndpoints = null,
        bool mapTestEndpoints = true)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services.AddControllers().AddApplicationPart(typeof(OpenApiTestApp).Assembly);
        builder.Services.AddResponseWrapper(options =>
        {
            DefaultWrapperOptions(options);
            configureWrapper?.Invoke(options);
        });

        if (configureServices is null)
        {
            builder.Services.AddOpenApi();
            builder.Services.AddResponseWrapperOpenApi();
        }
        else
        {
            configureServices(builder.Services);
        }

        var app = builder.Build();
        app.UseExceptionHandler();
        app.MapOpenApi();
        if (mapTestEndpoints)
        {
            app.MapControllers();
            MapMinimalEndpoints(app);
        }

        mapEndpoints?.Invoke(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new OpenApiTestApp(app);
    }

    private static void MapMinimalEndpoints(IEndpointRouteBuilder endpoints)
    {
        FS.AspNetCore.ResponseWrapper.OpenApi.Testing.AgreementEndpoints.Map(endpoints);
        endpoints.MapGet("/minimal/plain", () => Users.Ada);

        var wrapped = endpoints.MapGroup("/minimal/wrapped").WithResponseWrapper();
        wrapped.MapGet("/user", () => Users.Ada).ProducesProblem(StatusCodes.Status404NotFound);
        wrapped.MapGet("/names", () => new[] { "Ada", "Alan" });
        wrapped.MapGet("/paged", () => Users.Paged());
        wrapped.MapPost("/validate", (CreateUserRequest request) => TypedResults.Ok(new UserDto(3, request.Name, null)))
            .ProducesValidationProblem();
        wrapped.MapGet("/skipped", () => Users.Ada).SkipResponseWrapper();
        wrapped.MapGet("/fail", UserDto () => throw new InvalidOperationException("boom"));

        endpoints.MapGet("/minimal/result", () => Result<UserDto>.Success(Users.Ada));
        endpoints.MapGet("/minimal/result-missing", () => Result<UserDto>.Failure(Error.NotFound("User 9 was not found.")));
        endpoints.MapDelete("/minimal/result-void", () => Result.Success());
    }

    public async Task<string> GetDocumentAsync(string documentName = "v1")
    {
        using var response = await Client.GetAsync($"/openapi/{documentName}.json", TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    public async Task<OpenApiDoc> GetDocumentNodeAsync(string documentName = "v1") =>
        new(JsonNode.Parse(await GetDocumentAsync(documentName))!);

    public async Task<(int Status, JsonObject Body)> SendAsync(HttpMethod method, string url, string? json = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return ((int)response.StatusCode, JsonNode.Parse(body)!.AsObject());
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }
}
