using System.Net;
using FS.AspNetCore.ResponseWrapper.Extensions.Tests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Extensions.Tests;

/// <summary>Idempotency, the middleware order helper, and regressions of the 10.x Extensions package.</summary>
public sealed class PipelineTests
{
    [Fact]
    public async Task AddResponseWrapperDefaults_CalledWithDifferentPresets_KeepsEverythingEnabled()
    {
        await using var app = await DefaultsTestApp.StartAsync((s, _) =>
        {
            s.AddResponseWrapperDefaults(ResponseWrapperPreset.Standard);
            s.AddResponseWrapperDefaults(ResponseWrapperPreset.Full);
            s.AddResponseWrapperDefaults(ResponseWrapperPreset.Minimal);
        });

        var selected = await app.GetAsync("/api/account?fields=id,secret");
        await app.GetAsync("/api/cached");
        await app.GetAsync("/api/cached");

        selected.Data.GetProperty("secret").GetString().ShouldBe("********");
        selected.Data.EnumerateObject().Count().ShouldBe(2);
        app.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public void AddResponseWrapperDefaults_CalledTwice_RegistersNothingTwice()
    {
        var once = new ServiceCollection();
        once.AddResponseWrapperDefaults(ResponseWrapperPreset.Full);
        var twice = new ServiceCollection();
        twice.AddResponseWrapperDefaults(ResponseWrapperPreset.Full);
        twice.AddResponseWrapperDefaults(ResponseWrapperPreset.Full);

        twice.Count(d => d.ServiceType == typeof(ResponseWrapperDefaultsState)).ShouldBe(1);
        twice.Select(d => d.ServiceType).Distinct().Count().ShouldBe(once.Select(d => d.ServiceType).Distinct().Count());
        twice.Count(d => d.ServiceType == typeof(Microsoft.AspNetCore.Diagnostics.IExceptionHandler))
            .ShouldBe(once.Count(d => d.ServiceType == typeof(Microsoft.AspNetCore.Diagnostics.IExceptionHandler)));
    }

    [Fact]
    public async Task UseResponseWrapperDefaults_CalledTwice_AddsMiddlewareOnce()
    {
        await using var app = await DefaultsTestApp.StartAsync(
            (s, _) => s.AddResponseWrapperDefaults(ResponseWrapperPreset.Full),
            a =>
            {
                a.UseResponseWrapperDefaults();
                a.UseResponseWrapperDefaults();
            });

        await app.GetAsync("/api/cached");
        var hit = await app.GetAsync("/api/cached");

        app.Calls.Count.ShouldBe(1);
        hit.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task UseResponseWrapperDefaults_ExceptionDownstream_IsWrappedByHandlerAheadOfCaching()
    {
        await using var app = await DefaultsTestApp.StartAsync(
            (s, _) => s.AddResponseWrapperDefaults(ResponseWrapperPreset.Full),
            a =>
            {
                a.UseResponseWrapperDefaults();
                a.Use((HttpContext _, RequestDelegate _) => throw new InvalidOperationException("downstream"));
            });

        var reply = await app.GetAsync("/api/cached");

        reply.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        reply.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task UseResponseWrapperDefaults_MinimalPreset_AddsNoCachingMiddleware()
    {
        await using var app = await DefaultsTestApp.StartAsync((s, _) => s.AddResponseWrapperDefaults(ResponseWrapperPreset.Minimal));

        await app.GetAsync("/api/cached");
        var reply = await app.GetAsync("/api/cached");

        reply.StatusCode.ShouldBe(HttpStatusCode.OK);
        reply.Metadata.TryGetProperty("cache", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task UseResponseWrapperDefaults_WithoutRegistration_ThrowsNamingTheFix()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();

        var error = Should.Throw<InvalidOperationException>(() => app.UseResponseWrapperDefaults());

        error.Message.ShouldContain("AddResponseWrapperDefaults");
    }

    [Fact]
    public async Task AddResponseWrapperDefaults_MinimalPreset_BuildsAndServes()
    {
        // 10.x regression: the Minimal preset crashed.
        await using var app = await DefaultsTestApp.StartAsync((s, _) => s.AddResponseWrapperDefaults(ResponseWrapperPreset.Minimal));

        var reply = await app.GetAsync("/api/account");

        reply.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AddResponseWrapperDefaults_RepeatedCalls_DoNotStackTransformers()
    {
        // 10.x regression: AddResponseWrapper was called repeatedly, stacking registrations.
        await using var app = await DefaultsTestApp.StartAsync((s, _) =>
        {
            for (var i = 0; i < 3; i++)
            {
                s.AddResponseWrapperDefaults(ResponseWrapperPreset.Full);
            }
        });

        var reply = await app.GetAsync("/api/account?fields=id");
        var options = app.Services.GetRequiredService<IOptions<ResponseWrapperOptions>>().Value;

        reply.Data.EnumerateObject().Select(p => p.Name).ShouldBe(["id"]);
        options.ResponseTransformers.Count.ShouldBe(1);
    }

    [Fact]
    public void AddResponseWrapperDefaults_FullPreset_NeverThrowsNotSupported()
    {
        // 10.x compile patch threw NotSupportedException for a Redis connection string; the store is now the application's choice.
        var services = new ServiceCollection();

        Should.NotThrow(() => services.AddResponseWrapperDefaults(ResponseWrapperPreset.Full));
    }

    [Fact]
    public void ResponseWrapperDefaultsOptions_PublicSurface_HasNoServiceNameOrRedisSetting()
    {
        // 10.x regression: serviceName was accepted and ignored. Settings that did nothing no longer exist.
        var names = typeof(ResponseWrapperDefaultsOptions).GetProperties().Select(p => p.Name);

        names.ShouldNotContain(n => n.Contains("ServiceName", StringComparison.Ordinal) || n.Contains("Redis", StringComparison.Ordinal));
    }
}
