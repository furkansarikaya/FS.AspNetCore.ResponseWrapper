using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Internal;
using Microsoft.AspNetCore.Diagnostics;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Tests;

public sealed class DependencyInjectionTests
{
    [Fact]
    public void AddResponseWrapper_RegistersConfiguredOptions()
    {
        var services = new ServiceCollection().AddLogging();

        services.AddResponseWrapper(o => o.EnableCorrelationId = false);

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ResponseWrapperOptions>().EnableCorrelationId.ShouldBeFalse();
    }

    [Fact]
    public void AddResponseWrapper_RegistersErrorMessages()
    {
        var services = new ServiceCollection().AddLogging();

        services.AddResponseWrapper(_ => { }, e => e.NotFoundErrorMessage = "x");

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ErrorMessageConfiguration>().GetNotFoundErrorMessage().ShouldBe("x");
    }

    [Fact]
    public void AddResponseWrapper_AddsMvcFilter()
    {
        var services = new ServiceCollection().AddLogging();

        services.AddResponseWrapper();

        using var provider = services.BuildServiceProvider();
        var mvc = provider.GetRequiredService<IOptions<MvcOptions>>().Value;
        mvc.Filters.Count(f => f is ServiceFilterAttribute t && t.ServiceType == typeof(ApiResponseWrapperFilter))
            .ShouldBe(1);
    }

    [Fact]
    public void AddResponseWrapper_CalledTwice_AddsFilterOnceAndKeepsBothConfigurations()
    {
        var services = new ServiceCollection().AddLogging();

        services.AddResponseWrapper(o => o.EnableCorrelationId = false);
        services.AddResponseWrapper(o => o.IncludeUserAgent = true);

        using var provider = services.BuildServiceProvider();
        var mvc = provider.GetRequiredService<IOptions<MvcOptions>>().Value;
        mvc.Filters.Count(f => f is ServiceFilterAttribute t && t.ServiceType == typeof(ApiResponseWrapperFilter)).ShouldBe(1);
        var options = provider.GetRequiredService<ResponseWrapperOptions>();
        options.EnableCorrelationId.ShouldBeFalse();
        options.IncludeUserAgent.ShouldBeTrue();
    }

    [Fact]
    public void AddResponseWrapper_ConfigureOptionsAfterRegistration_IsHonored()
    {
        var services = new ServiceCollection().AddLogging();

        services.AddResponseWrapper();
        services.Configure<ResponseWrapperOptions>(o => o.DefaultApiVersion = "2.0");

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ResponseWrapperOptions>().DefaultApiVersion.ShouldBe("2.0");
    }

    [Fact]
    public void AddResponseWrapper_CalledTwice_RegistersExceptionHandlerOnce()
    {
        var services = new ServiceCollection().AddLogging();

        services.AddResponseWrapper();
        services.AddResponseWrapper();

        using var provider = services.BuildServiceProvider();
        provider.GetServices<IExceptionHandler>().OfType<ResponseWrapperExceptionHandler>().Count().ShouldBe(1);
    }

    [Theory]
    [InlineData("health")]
    [InlineData("")]
    public void AddResponseWrapper_ExcludedPathWithoutLeadingSlash_FailsValidation(string path)
    {
        var services = new ServiceCollection().AddLogging();

        services.AddResponseWrapper(o => o.ExcludedPaths = [path]);

        using var provider = services.BuildServiceProvider();
        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ResponseWrapperOptions>>().Value);
    }

    [Fact]
    public void AddResponseWrapper_NullServices_Throws()
    {
        Should.Throw<ArgumentNullException>(() => DependencyInjection.AddResponseWrapper(null!));
    }
}
