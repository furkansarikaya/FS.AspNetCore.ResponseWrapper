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

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AddResponseWrapper_BlankExcludedPathEntry_FailsValidationWithClearMessage(string? path)
    {
        var failure = ValidationFailure(o => o.ExcludedPaths = [path!]);

        failure.ShouldContain("ExcludedPaths must not contain null, empty or whitespace entries.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AddResponseWrapper_BlankEchoedRequestHeaderEntry_FailsValidationWithClearMessage(string? header)
    {
        var failure = ValidationFailure(o => o.EchoedRequestHeaders = ["X-Tenant", header!]);

        failure.ShouldContain("EchoedRequestHeaders must not contain null, empty or whitespace entries.");
    }

    [Fact]
    public void AddResponseWrapper_NullExcludedPathsArray_FailsValidationWithClearMessage()
    {
        var failure = ValidationFailure(o => o.ExcludedPaths = null!);

        failure.ShouldContain("ExcludedPaths must not be null.");
    }

    [Fact]
    public void AddResponseWrapper_NullEchoedRequestHeadersArray_FailsValidationWithClearMessage()
    {
        var failure = ValidationFailure(o => o.EchoedRequestHeaders = null!);

        failure.ShouldContain("EchoedRequestHeaders must not be null.");
    }

    [Fact]
    public void AddResponseWrapper_NullExcludedTypesArray_FailsValidationWithClearMessage()
    {
        var failure = ValidationFailure(o => o.ExcludedTypes = null!);

        failure.ShouldContain("ExcludedTypes must not be null.");
    }

    // Bug: a null hook (for example options.ResponseEnrichers.Add(sp.GetService<T>()) for an unregistered service) or a
    // null hook list passed startup validation and threw NullReferenceException on every wrapped request instead.
    [Theory]
    [InlineData("ResponseEnrichers")]
    [InlineData("MetadataProviders")]
    [InlineData("ResponseTransformers")]
    public void AddResponseWrapper_NullHookEntry_FailsValidationWithClearMessage(string list)
    {
        var failure = ValidationFailure(o =>
        {
            switch (list)
            {
                case "ResponseEnrichers": o.ResponseEnrichers.Add(null!); break;
                case "MetadataProviders": o.MetadataProviders.Add(null!); break;
                default: o.ResponseTransformers.Add(null!); break;
            }
        });

        failure.ShouldContain($"{list} must not contain null.");
    }

    [Theory]
    [InlineData("ResponseEnrichers")]
    [InlineData("MetadataProviders")]
    [InlineData("ResponseTransformers")]
    public void AddResponseWrapper_NullHookList_FailsValidationWithClearMessage(string list)
    {
        var failure = ValidationFailure(o =>
        {
            switch (list)
            {
                case "ResponseEnrichers": o.ResponseEnrichers = null!; break;
                case "MetadataProviders": o.MetadataProviders = null!; break;
                default: o.ResponseTransformers = null!; break;
            }
        });

        failure.ShouldContain($"{list} must not be null.");
    }

    [Fact]
    public async Task AddResponseWrapper_BlankEchoedRequestHeaderEntry_FailsHostStart()
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(settings: null);
        builder.Services.AddLogging();
        builder.Services.AddResponseWrapper(o => o.EchoedRequestHeaders = [" "]);
        using var host = builder.Build();

        await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));
    }

    private static string ValidationFailure(Action<ResponseWrapperOptions> configure)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddResponseWrapper(configure);
        using var provider = services.BuildServiceProvider();

        var exception = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ResponseWrapperOptions>>().Value);
        return exception.Message;
    }

    [Fact]
    public void AddResponseWrapper_NullServices_Throws()
    {
        Should.Throw<ArgumentNullException>(() => DependencyInjection.AddResponseWrapper(null!));
    }
}
