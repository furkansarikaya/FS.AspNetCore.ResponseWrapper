using System.Net;
using FS.AspNetCore.ResponseWrapper.OpenApi.Scalar;
using FS.AspNetCore.ResponseWrapper.OpenApi.Tests.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Scalar.AspNetCore;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Tests;

/// <summary>The Scalar package maps the reference over the transformed documents without overriding user settings.</summary>
public sealed class ScalarTests
{
    private const string UserTitle = "Orders API";

    // Regression (10.x CS0121): the two ConfigureForResponseWrapper overloads were ambiguous when called with no
    // arguments. Every call shape of the one method must compile and serve the reference.
    [Fact]
    public async Task MapResponseWrapperScalar_NoArguments_ServesReferenceAtScalarPrefix()
    {
        await using var app = await StartAsync(e => e.MapResponseWrapperScalar());

        var (status, html) = await GetAsync(app, "/scalar/v1");

        status.ShouldBe(HttpStatusCode.OK);
        html.ShouldStartWith("<!doctype html>");
    }

    // Regression (10.x): MapScalarWithResponseWrapper ignored its route pattern argument.
    [Fact]
    public async Task MapResponseWrapperScalar_CustomPrefix_ServesReferenceOnlyAtThatPrefix()
    {
        await using var app = await StartAsync(e => e.MapResponseWrapperScalar("/docs"));

        var (docs, _) = await GetAsync(app, "/docs/v1");
        var (scalar, _) = await GetAsync(app, "/scalar/v1");

        docs.ShouldBe(HttpStatusCode.OK);
        scalar.ShouldBe(HttpStatusCode.NotFound);
    }

    // Regression (10.x): the helpers overwrote the title with "API Documentation".
    [Fact]
    public async Task MapResponseWrapperScalar_ConfigureOnly_KeepsUserTitle()
    {
        await using var app = await StartAsync(e => e.MapResponseWrapperScalar(configure: o => o.WithTitle(UserTitle)));

        var (_, html) = await GetAsync(app, "/scalar/v1");

        html.ShouldContain($"<title>{UserTitle}</title>");
        html.ShouldNotContain("API Documentation");
    }

    [Fact]
    public async Task MapResponseWrapperScalar_PrefixAndConfigure_AppliesBoth()
    {
        await using var app = await StartAsync(e => e.MapResponseWrapperScalar("/reference", o => o.WithTitle(UserTitle)));

        var (status, html) = await GetAsync(app, "/reference/v1");

        status.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain($"<title>{UserTitle}</title>");
    }

    [Fact]
    public async Task MapResponseWrapperScalar_NoTitle_LeavesScalarDefaultTitle()
    {
        await using var app = await StartAsync(e => e.MapResponseWrapperScalar());

        var (_, html) = await GetAsync(app, "/scalar/v1");

        html.ShouldNotContain("API Documentation");
    }

    // Regression (10.x): the OpenAPI document title must stay whatever the application set.
    [Fact]
    public async Task MapResponseWrapperScalar_DocumentTitle_IsNotChanged()
    {
        await using var app = await StartAsync(
            e => e.MapResponseWrapperScalar(),
            services => services.AddOpenApi(o => o.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = UserTitle;
                return Task.CompletedTask;
            })));

        var doc = await app.GetDocumentNodeAsync();

        doc.Root["info"]!["title"]!.GetValue<string>().ShouldBe(UserTitle);
        doc.Ref("/api/users/{id}", "get", "200").ShouldBe("ApiResponseOfUserDto");
    }

    [Fact]
    public void WithResponseWrapperDefaults_UserSettings_AreKept()
    {
        var options = new ScalarOptions { Title = UserTitle };

        var result = options.WithResponseWrapperDefaults();

        result.ShouldBeSameAs(options);
        result.Title.ShouldBe(UserTitle);
    }

    [Fact]
    public void WithResponseWrapperDefaults_NullOptions_Throws()
    {
        Should.Throw<ArgumentNullException>(() => ((ScalarOptions)null!).WithResponseWrapperDefaults());
    }

    [Fact]
    public void MapResponseWrapperScalar_NullEndpoints_Throws()
    {
        Should.Throw<ArgumentNullException>(() => ((IEndpointRouteBuilder)null!).MapResponseWrapperScalar());
    }

    [Fact]
    public async Task MapResponseWrapperScalar_BlankPrefix_Throws()
    {
        await Should.ThrowAsync<ArgumentException>(() => StartAsync(e => e.MapResponseWrapperScalar(" ")));
    }

    private static Task<OpenApiTestApp> StartAsync(
        Action<IEndpointRouteBuilder> mapScalar,
        Action<IServiceCollection>? addOpenApi = null) =>
        OpenApiTestApp.StartAsync(
            configureServices: services =>
            {
                if (addOpenApi is null)
                {
                    services.AddOpenApi();
                }
                else
                {
                    addOpenApi(services);
                }

                services.AddResponseWrapperOpenApi();
            },
            mapEndpoints: mapScalar);

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(OpenApiTestApp app, string url)
    {
        using var response = await app.Client.GetAsync(url, TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
