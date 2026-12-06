using FS.AspNetCore.ResponseWrapper.OpenApi.Tests.Infrastructure;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Tests;

public sealed class RegistrationTests
{
    [Fact]
    public async Task AddResponseWrapperOpenApi_SeveralDocuments_TransformsEveryDocument()
    {
        await using var app = await OpenApiTestApp.StartAsync(configureServices: services =>
        {
            services.AddOpenApi();
            services.AddOpenApi("v2");
            services.AddResponseWrapperOpenApi();
        });

        var v1 = await app.GetDocumentNodeAsync("v1");
        var v2 = await app.GetDocumentNodeAsync("v2");

        v1.Ref("/api/users/{id}", "get", "200").ShouldBe("ApiResponseOfUserDto");
        v2.Ref("/api/users/{id}", "get", "200").ShouldBe("ApiResponseOfUserDto");
    }

    [Fact]
    public async Task AddResponseWrapper_OnOneDocument_TransformsOnlyThatDocument()
    {
        await using var app = await OpenApiTestApp.StartAsync(configureServices: services =>
        {
            services.AddOpenApi();
            services.AddOpenApi("internal", o => o.AddResponseWrapper());
        });

        var plain = await app.GetDocumentNodeAsync("v1");
        var wrapped = await app.GetDocumentNodeAsync("internal");

        plain.Ref("/api/users/{id}", "get", "200").ShouldBe("UserDto");
        wrapped.Ref("/api/users/{id}", "get", "200").ShouldBe("ApiResponseOfUserDto");
        wrapped.Ref("/api/users/{id}", "get", "500").ShouldBe("ApiErrorResponse");
    }

    [Fact]
    public async Task Registration_Repeated_TransformsEachOperationOnce()
    {
        await using var app = await OpenApiTestApp.StartAsync(configureServices: services =>
        {
            services.AddResponseWrapperOpenApi();
            services.AddOpenApi(o => o.AddResponseWrapper().AddResponseWrapper());
            services.AddResponseWrapperOpenApi();
        });

        var doc = await app.GetDocumentNodeAsync();

        doc.Ref("/api/users/{id}", "get", "200").ShouldBe("ApiResponseOfUserDto");
        doc.Schemas.Select(s => s.Key).ShouldNotContain(id => id.StartsWith("ApiResponseOfApiResponseOf", StringComparison.Ordinal));
    }

    [Fact]
    public void AddResponseWrapperOpenApi_ConfiguredTwice_AppliesBothConfigurations()
    {
        var services = new ServiceCollection();
        services.AddResponseWrapperOpenApi(o => o.DocumentServerError = false);
        services.AddResponseWrapperOpenApi();

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<ResponseWrapperOpenApiOptions>>().Value.DocumentServerError.ShouldBeFalse();
    }

    [Fact]
    public void ResponseWrapperOpenApiOptions_Defaults_DocumentServerError()
    {
        new ResponseWrapperOpenApiOptions().DocumentServerError.ShouldBeTrue();
    }

    [Fact]
    public void AddResponseWrapperOpenApi_NullServices_Throws()
    {
        Should.Throw<ArgumentNullException>(() => ResponseWrapperOpenApiExtensions.AddResponseWrapperOpenApi(null!));
    }

    [Fact]
    public void AddResponseWrapper_NullOptions_Throws()
    {
        Should.Throw<ArgumentNullException>(() => ((OpenApiOptions)null!).AddResponseWrapper());
    }
}
