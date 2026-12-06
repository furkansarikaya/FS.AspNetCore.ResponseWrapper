using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

/// <summary>
/// <see cref="ResponseWrapperEndpoints.IsWrapped(IEnumerable{object}, ResponseWrapperOptions)"/> against the metadata
/// the framework really produces, both at runtime (<see cref="EndpointDataSource"/>) and in ApiExplorer, which the
/// OpenAPI add-ons read.
/// </summary>
public sealed class EndpointMetadataTests
{
    [Theory]
    [InlineData("minimal/user", true)]
    [InlineData("minimal/skipped", false)]
    [InlineData("minimal/skip-attribute", false)]
    [InlineData("plain-minimal/user", false)]
    [InlineData("plain-minimal/result", true)]
    [InlineData("plain-minimal/result-skipped", false)]
    [InlineData("api/users/{id:int}", true)]
    [InlineData("plain", false)]
    [InlineData("api/envelope/skip", false)]
    [InlineData("api/skipped-controller", false)]
    public async Task IsWrapped_RuntimeEndpointMetadata_MatchesWrapping(string route, bool expected)
    {
        await using var app = await StartAsync();
        var endpoint = FindEndpoint(app, route);

        var wrapped = ResponseWrapperEndpoints.IsWrapped(endpoint.Metadata, Options(app));

        wrapped.ShouldBe(expected);
    }

    [Theory]
    [InlineData("minimal/user", true)]
    [InlineData("minimal/skipped", false)]
    [InlineData("plain-minimal/user", false)]
    [InlineData("plain-minimal/result", true)]
    [InlineData("api/users/{id}", true)]
    [InlineData("api/skipped-controller", false)]
    public async Task IsWrapped_ApiExplorerMetadata_MatchesWrapping(string relativePath, bool expected)
    {
        await using var app = await StartAsync();
        var description = FindDescription(app, relativePath);

        var wrapped = ResponseWrapperEndpoints.IsWrapped(description.ActionDescriptor.EndpointMetadata, Options(app));

        wrapped.ShouldBe(expected);
    }

    [Fact]
    public async Task IsWrapped_MvcWithoutApiControllerAndWrapOnlyApiControllersDisabled_ReturnsTrue()
    {
        await using var app = await TestApp.StartAsync(o => o.WrapOnlyApiControllers = false);
        var endpoint = FindEndpoint(app, "plain");

        var wrapped = ResponseWrapperEndpoints.IsWrapped(endpoint, Options(app));

        wrapped.ShouldBeTrue();
    }

    [Fact]
    public async Task WithResponseWrapper_GroupEndpoint_CarriesMarker()
    {
        await using var app = await StartAsync();

        var endpoint = FindEndpoint(app, "minimal/user");

        endpoint.Metadata.GetMetadata<ResponseWrapperEndpointMetadata>().ShouldBeSameAs(ResponseWrapperEndpointMetadata.Instance);
    }

    [Theory]
    [InlineData("plain-minimal/result")]
    [InlineData("api/error-paths/result/ok")]
    public async Task ResultOfT_ApiExplorer_Documents200WithValueType(string relativePath)
    {
        await using var app = await StartAsync();

        var description = FindDescription(app, relativePath);

        var ok = description.SupportedResponseTypes.Single(r => r.StatusCode == 200);
        ok.Type.ShouldBe(typeof(UserDto));
    }

    [Fact]
    public async Task WithResponseWrapper_WithoutAddResponseWrapper_FailsWhenEndpointsAreBuilt()
    {
        var builder = WebApplication.CreateBuilder();
        await using var app = builder.Build();
        app.MapGet("/user", () => new UserDto(1, "Ada")).WithResponseWrapper();

        var exception = Should.Throw<InvalidOperationException>(() =>
            ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).ToList());

        exception.Message.ShouldContain("AddResponseWrapper");
    }

    private static ResponseWrapperOptions Options(TestApp app) =>
        app.Services.GetRequiredService<IOptions<ResponseWrapperOptions>>().Value;

    private static RouteEndpoint FindEndpoint(TestApp app, string route) =>
        app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText!.TrimStart('/') == route);

    private static ApiDescription FindDescription(TestApp app, string relativePath) =>
        app.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>().ApiDescriptionGroups.Items
            .SelectMany(g => g.Items)
            .Single(d => d.RelativePath == relativePath && d.HttpMethod == "GET");

    private static Task<TestApp> StartAsync() =>
        TestApp.StartAsync(configureServices: s => s.AddEndpointsApiExplorer(), endpoints: e =>
        {
            var api = e.MapGroup("/minimal").WithResponseWrapper();
            api.MapGet("/user", () => new UserDto(1, "Ada"));
            api.MapGet("/skipped", () => new UserDto(1, "Ada")).SkipResponseWrapper();
            api.MapGet("/skip-attribute", [SkipApiResponseWrapper] () => new UserDto(1, "Ada"));

            var plain = e.MapGroup("/plain-minimal");
            plain.MapGet("/user", () => new UserDto(1, "Ada"));
            plain.MapGet("/result", Result<UserDto> () => new UserDto(1, "Ada"));
            plain.MapGet("/result-skipped", Result<UserDto> () => new UserDto(1, "Ada")).SkipResponseWrapper();
        });
}
