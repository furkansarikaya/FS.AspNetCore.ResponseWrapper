using System.Net;
using FS.AspNetCore.ResponseWrapper.Extensions.Tests.Infrastructure;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace FS.AspNetCore.ResponseWrapper.Extensions.Tests;

/// <summary>Each preset works end to end through a real pipeline.</summary>
public sealed class PresetTests
{
    private static Action<IServiceCollection, FakeTimeProvider> Preset(ResponseWrapperPreset preset) =>
        (services, _) => services.AddResponseWrapperDefaults(preset);

    [Fact]
    public async Task Minimal_Request_ReturnsEnvelopeWithoutMasking()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Minimal));

        var reply = await app.GetAsync("/api/account");

        reply.StatusCode.ShouldBe(HttpStatusCode.OK);
        reply.Json.GetProperty("success").GetBoolean().ShouldBeTrue();
        reply.Data.GetProperty("email").GetString().ShouldBe("ada@example.com");
        reply.Data.GetProperty("secret").GetString().ShouldBe("hunter2");
    }

    [Fact]
    public async Task Minimal_FieldsQuery_ReturnsEveryField()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Minimal));

        var reply = await app.GetAsync("/api/account?fields=id");

        reply.Data.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task Minimal_CachedEndpoint_RunsActionEveryTime()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Minimal));

        await app.GetAsync("/api/cached");
        var second = await app.GetAsync("/api/cached");

        app.Calls.Count.ShouldBe(2);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Minimal_ThrowingEndpoint_ReturnsErrorEnvelope()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Minimal));

        var reply = await app.GetAsync("/api/boom");

        reply.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        reply.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Standard_Request_MasksMarkedProperties()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Standard));

        var reply = await app.GetAsync("/api/account");

        reply.Data.GetProperty("email").GetString().ShouldNotBe("ada@example.com");
        reply.Data.GetProperty("email").GetString().ShouldEndWith("@example.com");
        reply.Data.GetProperty("secret").GetString().ShouldBe("********");
        reply.Data.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task Standard_FieldsQuery_IsIgnored()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Standard));

        var reply = await app.GetAsync("/api/account?fields=id");

        reply.Data.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task Standard_CachedEndpoint_IsNotCached()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Standard));

        await app.GetAsync("/api/cached");
        await app.GetAsync("/api/cached");

        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Full_FieldsQuery_ReturnsOnlySelectedFieldsStillMasked()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Full));

        var reply = await app.GetAsync("/api/account?fields=id,email");

        reply.Data.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["email", "id"]);
        reply.Data.GetProperty("email").GetString().ShouldNotBe("ada@example.com");
    }

    [Fact]
    public async Task Full_CachedEndpointSecondRequest_ServesHitWithCacheMetadata()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Full));
        var miss = await app.GetAsync("/api/cached");

        var hit = await app.GetAsync("/api/cached");

        app.Calls.Count.ShouldBe(1);
        miss.Metadata.TryGetProperty("cache", out _).ShouldBeFalse();
        hit.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
        hit.Data.GetProperty("calls").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task Full_CachedMaskedEndpoint_ServesMaskedDataFromCache()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Full));
        await app.GetAsync("/api/cached-account");

        var hit = await app.GetAsync("/api/cached-account");

        app.Calls.Count.ShouldBe(1);
        hit.Data.GetProperty("secret").GetString().ShouldBe("********");
    }

    [Fact]
    public async Task Full_ThrowingCachedEndpoint_ReturnsErrorEnvelopeAndIsNotCached()
    {
        await using var app = await DefaultsTestApp.StartAsync(Preset(ResponseWrapperPreset.Full));

        var first = await app.GetAsync("/api/boom");
        var second = await app.GetAsync("/api/boom");

        first.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        first.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        second.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Full_ApplicationRegisteredStore_HoldsCachedEntries()
    {
        RecordingOutputCacheStore? store = null;
        await using var app = await DefaultsTestApp.StartAsync((services, time) =>
        {
            store = new RecordingOutputCacheStore(time);
            services.AddSingleton<IOutputCacheStore>(store);
            services.AddResponseWrapperDefaults(ResponseWrapperPreset.Full);
        });

        await app.GetAsync("/api/cached");
        await app.GetAsync("/api/cached");

        store!.Writes.ShouldBe(1);
        app.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Default_NoPresetArgument_BehavesAsStandard()
    {
        await using var app = await DefaultsTestApp.StartAsync((services, _) => services.AddResponseWrapperDefaults());

        var reply = await app.GetAsync("/api/account");

        reply.Data.GetProperty("secret").GetString().ShouldBe("********");
    }
}
