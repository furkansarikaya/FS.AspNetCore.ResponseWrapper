using FS.AspNetCore.ResponseWrapper.Filters;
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
        mvc.Filters.Count(f => f is TypeFilterAttribute t && t.ImplementationType == typeof(ApiResponseWrapperFilter))
            .ShouldBe(1);
    }

    [Fact]
    public void AddResponseWrapper_NullServices_Throws()
    {
        Should.Throw<ArgumentNullException>(() => DependencyInjection.AddResponseWrapper(null!));
    }
}
