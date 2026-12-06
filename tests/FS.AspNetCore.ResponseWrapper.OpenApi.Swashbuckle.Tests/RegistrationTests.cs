using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;
using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests;

/// <summary>Regression tests for the 10.x registration and filter bugs, plus registration semantics.</summary>
public sealed class RegistrationTests
{
    [Fact]
    public async Task Filter_OptionsNotRegisteredByTheApplication_GeneratesTheDocumentInsteadOfCrashing()
    {
        // 10.x: the schema filter asked DI for options nobody had registered and threw while generating.
        await using var app = await SwaggerTestApp.StartAsync();

        var response = await app.Client.GetAsync("/swagger/v1/swagger.json", TestContext.Current.CancellationToken);

        response.IsSuccessStatusCode.ShouldBeTrue();
        app.Services.GetRequiredService<IOptions<ResponseWrapperOpenApiOptions>>().Value.DocumentServerError.ShouldBeTrue();
    }

    [Fact]
    public void AddResponseWrapperSwashbuckle_CalledWithoutArgumentsAndWithAnAction_CompilesWithoutAmbiguity()
    {
        // 10.x: CS0121 between the Action<> and the (bool, bool) overload made the parameterless call ambiguous.
        var services = new ServiceCollection();

        services.AddResponseWrapperSwashbuckle();
        services.AddResponseWrapperSwashbuckle(o => o.DocumentServerError = false);

        services.BuildServiceProvider().GetRequiredService<IOptions<ResponseWrapperOpenApiOptions>>()
            .Value.DocumentServerError.ShouldBeFalse();
    }

    [Fact]
    public void AddResponseWrapperSwashbuckle_CalledTwice_AddsTheFilterOnce()
    {
        var services = new ServiceCollection();
        services.AddSwaggerGen();
        services.AddResponseWrapperSwashbuckle();
        services.AddResponseWrapperSwashbuckle();

        var swagger = services.BuildServiceProvider().GetRequiredService<IOptions<SwaggerGenOptions>>().Value;

        swagger.OperationFilterDescriptors.Count(d => d.Type == typeof(ResponseWrapperOperationFilter)).ShouldBe(1);
    }

    [Fact]
    public void AddResponseWrapperSwashbuckle_NullServices_Throws()
    {
        Should.Throw<ArgumentNullException>(() => DependencyInjection.AddResponseWrapperSwashbuckle(null!));
    }

    [Fact]
    public async Task Document_GeneratedTwice_IsIdentical()
    {
        // 10.x examples embedded DateTime.UtcNow, so every request produced a different document.
        await using var app = await SwaggerTestApp.StartAsync();

        var first = await app.GetDocumentTextAsync();
        var second = await app.GetDocumentTextAsync();

        second.ShouldBe(first);
        first.ShouldNotContain("\"example\"");
        first.ShouldNotContain("\"examples\"");
    }
}
