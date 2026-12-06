using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

/// <summary>
/// Span tags on the server activity and <c>error.type</c> on <c>http.server.request.duration</c>
/// (through <c>IHttpMetricsTagsFeature</c>), for minimal and MVC endpoints alike.
/// </summary>
public sealed class TelemetryTests
{

    [Fact]
    public async Task SuccessEnvelope_SetsSuccessSpanTagAndNoMetricTag()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe);

        await app.GetAsync("/minimal/user");

        probe.SpanTag("responsewrapper.success").ShouldBe(true);
        probe.SpanTag("error.type").ShouldBeNull();
        probe.MetricTags.ShouldBeEmpty();
    }

    [Fact]
    public async Task MvcSuccessEnvelope_SetsSuccessSpanTag()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe);

        await app.GetAsync("/api/users/1");

        probe.SpanTag("responsewrapper.success").ShouldBe(true);
    }

    [Fact]
    public async Task UnwrappedResponse_SetsNoTags()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe);

        await app.GetAsync("/minimal/skipped");

        probe.SpanTag("responsewrapper.success").ShouldBeNull();
        probe.MetricTags.ShouldBeEmpty();
    }

    [Fact]
    public async Task ResultFailure_SetsErrorSpanTags()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe);

        await app.GetAsync("/result/not-found");

        probe.SpanTag("responsewrapper.success").ShouldBe(false);
        probe.SpanTag("error.type").ShouldBe("NotFound");
        probe.SpanTag("responsewrapper.error.code").ShouldBe("USER_NOT_FOUND");
    }

    [Fact]
    public async Task ResultFailure_AddsOnlyErrorTypeMetricTag()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe);

        await app.GetAsync("/result/not-found");

        probe.MetricTags.ShouldBe([new KeyValuePair<string, object?>("error.type", "NotFound")]);
    }

    [Fact]
    public async Task ErrorResultWithoutError_UsesStatusCodeAsErrorType()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe);

        await app.GetAsync("/minimal/not-found");

        probe.SpanTag("error.type").ShouldBe("404");
        probe.MetricTagValues("error.type").ShouldBe(["404"]);
    }

    [Fact]
    public async Task MappedException_SpanHasThrownTypeAndMetricHasRegisteredType()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe, o => o.MapException<DomainException>(422, "DOMAIN_ERROR"));

        await app.GetAsync("/api/error-paths/order-locked");

        probe.SpanTag("error.type").ShouldBe(typeof(OrderLockedException).FullName);
        probe.SpanTag("responsewrapper.error.code").ShouldBe("DOMAIN_ERROR");
        probe.MetricTagValues("error.type").ShouldBe([typeof(DomainException).FullName]);
    }

    [Fact]
    public async Task UnmappedException_MetricErrorTypeIsOther()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe);

        await app.GetAsync("/api/error-paths/payment-declined");

        probe.SpanTag("error.type").ShouldBe(typeof(PaymentDeclinedException).FullName);
        probe.MetricTagValues("error.type").ShouldBe(["_OTHER"]);
    }

    [Fact]
    public async Task ProblemDetailsFormat_ResultFailure_SetsErrorTags()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe, o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        await app.GetAsync("/result/not-found");

        probe.SpanTag("error.type").ShouldBe("NotFound");
        probe.MetricTagValues("error.type").ShouldBe(["NotFound"]);
    }

    [Fact]
    public async Task EnableTelemetryTagsDisabled_SetsNoTags()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe, o => o.EnableTelemetryTags = false);

        await app.GetAsync("/result/not-found");

        probe.SpanTag("responsewrapper.success").ShouldBeNull();
        probe.SpanTag("error.type").ShouldBeNull();
        probe.MetricTags.ShouldBeEmpty();
    }

    [Fact]
    public async Task CorrelationIdWithoutHeader_FallsBackToW3CTraceId()
    {
        var probe = new TelemetryProbe();
        await using var app = await StartAsync(probe);

        var response = await app.GetAsync("/minimal/user");

        var traceId = probe.Activity!.TraceId.ToHexString();
        response.Json.GetProperty("metadata").GetProperty("correlationId").GetString().ShouldBe(traceId);
    }

    private static Task<TestApp> StartAsync(TelemetryProbe probe, Action<ResponseWrapperOptions>? configure = null) =>
        TestApp.StartAsync(configure, configurePipeline: probe.Install, endpoints: MapEndpoints);

    private static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/minimal").WithResponseWrapper();
        api.MapGet("/user", () => new UserDto(1, "Ada"));
        api.MapGet("/skipped", () => new UserDto(1, "Ada")).SkipResponseWrapper();
        api.MapGet("/not-found", () => TypedResults.NotFound());
        endpoints.MapGet("/result/not-found", Result<UserDto> () => Error.NotFound("User 7 was not found", "USER_NOT_FOUND"));
    }
}
