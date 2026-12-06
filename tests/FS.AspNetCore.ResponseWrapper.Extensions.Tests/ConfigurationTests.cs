using System.Net;
using FS.AspNetCore.ResponseWrapper.Extensions.Tests.Infrastructure;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Extensions.Tests;

public sealed class ConfigurationTests
{
    [Fact]
    public async Task Minimal_MaskingEnabledInConfigure_MasksProperties()
    {
        await using var app = await DefaultsTestApp.StartAsync((s, _) =>
            s.AddResponseWrapperDefaults(ResponseWrapperPreset.Minimal, o => o.EnableMasking = true));

        var reply = await app.GetAsync("/api/account");

        reply.Data.GetProperty("secret").GetString().ShouldBe("********");
    }

    [Fact]
    public async Task Minimal_FieldSelectionEnabledInConfigure_SelectsFields()
    {
        await using var app = await DefaultsTestApp.StartAsync((s, _) =>
            s.AddResponseWrapperDefaults(ResponseWrapperPreset.Minimal, o => o.EnableFieldSelection = true));

        var reply = await app.GetAsync("/api/account?fields=id");

        reply.Data.EnumerateObject().Select(p => p.Name).ShouldBe(["id"]);
    }

    [Fact]
    public async Task Full_CachingDisabledInConfigure_DoesNotCache()
    {
        await using var app = await DefaultsTestApp.StartAsync((s, _) =>
            s.AddResponseWrapperDefaults(ResponseWrapperPreset.Full, o => o.EnableCaching = false));

        await app.GetAsync("/api/cached");
        await app.GetAsync("/api/cached");

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Full_ConfigureCachingExpiration_ExpiresEntryWithoutWaiting()
    {
        await using var app = await DefaultsTestApp.StartAsync((s, time) =>
        {
            s.AddSingleton<IOutputCacheStore>(new RecordingOutputCacheStore(time));
            s.AddResponseWrapperDefaults(
                ResponseWrapperPreset.Full,
                o => o.ConfigureCaching(c => c.DefaultPolicy.Expiration = TimeSpan.FromSeconds(30)));
        });
        await app.GetAsync("/api/cached");
        app.Time.Advance(TimeSpan.FromSeconds(31));

        await app.GetAsync("/api/cached");

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Full_ConfigureTransformationMaxFields_RejectsLongSelection()
    {
        await using var app = await DefaultsTestApp.StartAsync((s, _) =>
            s.AddResponseWrapperDefaults(ResponseWrapperPreset.Full, o => o.ConfigureTransformation(t => t.MaxSelectedFields = 1)));

        var reply = await app.GetAsync("/api/account?fields=id,name");

        reply.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Standard_ConfigureResponseWrapper_AppliesCoreOptions()
    {
        await using var app = await DefaultsTestApp.StartAsync((s, _) =>
            s.AddResponseWrapperDefaults(
                ResponseWrapperPreset.Standard,
                o => o.ConfigureResponseWrapper(w => w.WrapSuccessResponses = false)));

        var reply = await app.GetAsync("/api/account");

        reply.Json.TryGetProperty("success", out _).ShouldBeFalse();
    }

    [Fact]
    public void AddResponseWrapperDefaults_UnknownPreset_Throws()
    {
        var services = new ServiceCollection();

        Should.Throw<ArgumentOutOfRangeException>(() => services.AddResponseWrapperDefaults((ResponseWrapperPreset)99));
    }

    [Fact]
    public void AddResponseWrapperDefaults_NullServices_Throws()
    {
        Should.Throw<ArgumentNullException>(() => DependencyInjection.AddResponseWrapperDefaults(null!));
    }

    [Fact]
    public void ConfigureMethods_NullDelegate_Throw()
    {
        var options = new ResponseWrapperDefaultsOptions();

        Should.Throw<ArgumentNullException>(() => options.ConfigureResponseWrapper(null!));
        Should.Throw<ArgumentNullException>(() => options.ConfigureTransformation(null!));
        Should.Throw<ArgumentNullException>(() => options.ConfigureCaching(null!));
    }

    [Fact]
    public void UseResponseWrapperDefaults_NullApp_Throws()
    {
        Should.Throw<ArgumentNullException>(() => DependencyInjection.UseResponseWrapperDefaults(null!));
    }
}
