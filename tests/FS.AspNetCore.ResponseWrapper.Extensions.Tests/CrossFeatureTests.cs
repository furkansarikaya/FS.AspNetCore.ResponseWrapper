using System.Net;
using FS.AspNetCore.ResponseWrapper.Extensions.Tests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Extensions.Tests;

/// <summary>
/// The Full preset (core + masking + field selection + caching) with several features on the same request, as a client
/// sees them: each feature was reviewed on its own, these pin down how they combine.
/// </summary>
public sealed class CrossFeatureTests
{
    [Fact]
    public async Task MaskedCachedFieldSelection_Hit_ServesMaskedSelectionWithCurrentRequestMetadata()
    {
        await using var app = await StartFullAsync();
        await app.GetAsync("/api/cached-account?fields=email,secret", r => Correlation(r, "first"));

        var hit = await app.GetAsync("/api/cached-account?fields=email,secret", r => Correlation(r, "second"));
        var otherSelection = await app.GetAsync("/api/cached-account?fields=name");

        app.Calls.Count.ShouldBe(2);
        hit.Data.GetRawText().ShouldBe("""{"email":"g***@example.com","secret":"********"}""");
        hit.Metadata.GetProperty("correlationId").GetString().ShouldBe("second");
        hit.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
        otherSelection.Data.GetRawText().ShouldBe("""{"name":"Grace"}""");
    }

    [Fact]
    public async Task XmlAcceptOnMaskedCachedFieldSelection_ServesMaskedJsonAndCachesIt()
    {
        await using var app = await StartFullAsync(s => s.AddControllers().AddXmlDataContractSerializerFormatters());
        await app.GetAsync("/api/cached-account?fields=email", Xml);

        var hit = await app.GetAsync("/api/cached-account?fields=email", Xml);

        app.Calls.Count.ShouldBe(1);
        hit.ContentType.ShouldBe("application/json; charset=utf-8");
        hit.Data.GetRawText().ShouldBe("""{"email":"g***@example.com"}""");
        hit.Body.ShouldNotContain("grace@example.com");
    }

    [Fact]
    public async Task CachedPolymorphicData_HitWithOtherVersionHeader_KeepsDiscriminatorAndReportsCurrentVersion()
    {
        await using var app = await StartFullAsync();
        await app.GetAsync("/api/cached-shape", r => r.Headers.Add("X-API-Version", "1.0"));

        var hit = await app.GetAsync("/api/cached-shape?fields=radius", r => r.Headers.Add("X-API-Version", "2.0"));
        var hitAgain = await app.GetAsync("/api/cached-shape?fields=radius", r => r.Headers.Add("X-API-Version", "3.0"));

        hit.Data.GetRawText().ShouldBe("""{"$type":"circle","radius":2}""");
        hitAgain.Data.GetRawText().ShouldBe("""{"$type":"circle","radius":2}""");
        hitAgain.Metadata.GetProperty("version").GetString().ShouldBe("3.0");
        hitAgain.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task MvcTypedResultsOnCachedEndpoint_OkIsCachedAndMaskedAndNotFoundIsNot()
    {
        await using var app = await StartFullAsync();
        await app.GetAsync("/api/cached-typed/1");
        var hit = await app.GetAsync("/api/cached-typed/1");

        await app.GetAsync("/api/cached-typed/2");
        var notFound = await app.GetAsync("/api/cached-typed/2");

        app.Calls.Count.ShouldBe(3);
        hit.Data.GetProperty("secret").GetString().ShouldBe("********");
        hit.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
        notFound.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        notFound.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task DerivedEnvelopeOnCachedEndpoint_HitKeepsOwnMembersAndMaskingAndRefreshesMetadata()
    {
        await using var app = await StartFullAsync();
        await app.GetAsync("/api/cached-tagged");

        var hit = await app.GetAsync("/api/cached-tagged", r => Correlation(r, "hit"));

        app.Calls.Count.ShouldBe(1);
        hit.Json.GetProperty("tag").GetString().ShouldBe("own");
        hit.Data.GetProperty("email").GetString().ShouldBe("a***@example.com");
        hit.Metadata.GetProperty("requestId").GetString().ShouldNotBe("app-request");
        hit.Metadata.GetProperty("cache").GetProperty("hit").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task ProblemDetailsValidationErrorOnCachedEndpoint_IsNeverStored()
    {
        await using var app = await StartFullAsync(configureWrapper: o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);
        await app.GetAsync("/api/cached-invalid");

        var second = await app.GetAsync("/api/cached-invalid", r => Correlation(r, "second"));

        app.Calls.Count.ShouldBe(2);
        second.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        second.ContentType.ShouldBe("application/problem+json");
        second.Json.GetProperty("errors").GetProperty("name")[0].GetString().ShouldBe("required");
        second.Json.GetProperty("correlationId").GetString().ShouldBe("second");
        second.Headers!.ETag.ShouldBeNull();
    }

    [Fact]
    public async Task HeadAndConditionalRequestsOnCachedMaskedEndpoint_CarryTheCurrentCorrelationId()
    {
        await using var app = await StartFullAsync();
        var stored = await app.GetAsync("/api/cached-account");

        var notModified = await app.GetAsync("/api/cached-account", r =>
        {
            r.Headers.IfNoneMatch.Add(stored.Headers!.ETag!);
            Correlation(r, "conditional");
        });
        var head = await app.SendAsync(HttpMethod.Head, "/api/cached-account", r => Correlation(r, "head"));
        var headHit = await app.SendAsync(HttpMethod.Head, "/api/cached-account", r => Correlation(r, "head-hit"));

        notModified.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        notModified.Body.ShouldBeEmpty();
        notModified.Header("X-Correlation-ID").ShouldBe("conditional");
        head.Header("X-Correlation-ID").ShouldBe("head");
        headHit.Header("X-Correlation-ID").ShouldBe("head-hit");
        app.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ExceptionAfterPartialWriteOnCachedEndpoint_IsNotStored()
    {
        await using var app = await StartFullAsync();
        await GetIgnoringAbortAsync(app, "/api/cached-partial");

        await GetIgnoringAbortAsync(app, "/api/cached-partial");

        app.Calls.Count.ShouldBe(2);
    }

    private static Task<DefaultsTestApp> StartFullAsync(
        Action<IServiceCollection>? configureServices = null,
        Action<ResponseWrapperOptions>? configureWrapper = null) =>
        DefaultsTestApp.StartAsync((s, _) =>
        {
            s.AddResponseWrapperDefaults(ResponseWrapperPreset.Full, o =>
            {
                if (configureWrapper is not null)
                {
                    o.ConfigureResponseWrapper(configureWrapper);
                }
            });
            configureServices?.Invoke(s);
        });

    private static async Task GetIgnoringAbortAsync(DefaultsTestApp app, string url)
    {
        try
        {
            await app.GetAsync(url);
        }
        catch (HttpRequestException)
        {
            // The response had started: the server aborts it.
        }
    }

    private static void Correlation(HttpRequestMessage request, string id) => request.Headers.Add("X-Correlation-ID", id);

    private static void Xml(HttpRequestMessage request) => request.Headers.Accept.ParseAdd("application/xml");
}
