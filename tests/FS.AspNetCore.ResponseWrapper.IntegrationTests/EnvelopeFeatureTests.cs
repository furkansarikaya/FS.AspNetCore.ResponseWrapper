using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

/// <summary>
/// <see cref="IResponseEnvelopeFeature"/> says whether the body is an envelope ResponseWrapper writes, before the body is
/// written, so add-ons (Output Caching) can tell an envelope from a plain body shaped like one.
/// </summary>
public sealed class EnvelopeFeatureTests
{
    [Theory]
    [InlineData("/api/users/1", true)]
    [InlineData("/api/users/wrapped", true)]
    [InlineData("/api/errors/not-found", true)]
    [InlineData("/api/users/file", false)]
    [InlineData("/api/users/no-content", false)]
    [InlineData("/plain", false)]
    public async Task Mvc_Response_ReportsWhetherBodyIsEnvelope(string url, bool expected)
    {
        var probe = new EnvelopeProbe();
        await using var app = await TestApp.StartAsync(configurePipeline: probe.Install);

        await app.GetAsync(url);

        probe.IsEnvelope.ShouldBe(expected);
    }

    [Fact]
    public async Task Mvc_ExcludedType_IsNotEnvelope()
    {
        var probe = new EnvelopeProbe();
        await using var app = await TestApp.StartAsync(o => o.ExcludedTypes = [typeof(UserDto)], configurePipeline: probe.Install);

        await app.GetAsync("/api/users/1");

        probe.IsEnvelope.ShouldBeFalse();
    }

    [Fact]
    public async Task Mvc_ExcludedPath_IsNotEnvelope()
    {
        var probe = new EnvelopeProbe();
        await using var app = await TestApp.StartAsync(o => o.ExcludedPaths = ["/api/users"], configurePipeline: probe.Install);

        await app.GetAsync("/api/users/wrapped");

        probe.IsEnvelope.ShouldBeFalse();
    }

    [Fact]
    public async Task Mvc_Envelope_IsReportedBeforeBodyIsWritten()
    {
        var probe = new EnvelopeProbe();
        await using var app = await TestApp.StartAsync(configurePipeline: probe.Install);

        await app.GetAsync("/api/users/1");

        probe.SetBeforeBody.ShouldBeTrue();
    }

    [Fact]
    public async Task Mvc_NoFeatureInstalled_CoreAddsItsOwn()
    {
        bool? isEnvelope = null;
        await using var app = await TestApp.StartAsync(configurePipeline: pipeline => pipeline.Use(async (context, next) =>
        {
            await next(context);
            isEnvelope = context.Features.Get<IResponseEnvelopeFeature>()?.IsEnvelope;
        }));

        await app.GetAsync("/api/users/1");

        isEnvelope.ShouldBe(true);
    }

    [Theory]
    [InlineData("/minimal/value", true)]
    [InlineData("/minimal/typed", true)]
    [InlineData("/minimal/own-envelope", true)]
    [InlineData("/minimal/result", true)]
    [InlineData("/minimal/result-of-envelope", true)]
    [InlineData("/minimal/excluded", false)]
    [InlineData("/minimal/excluded-result", false)]
    [InlineData("/minimal/text", false)]
    [InlineData("/unwrapped/value", false)]
    [InlineData("/unwrapped/result", true)]
    public async Task Minimal_Response_ReportsWhetherBodyIsEnvelope(string url, bool expected)
    {
        var probe = new EnvelopeProbe();
        await using var app = await TestApp.StartAsync(
            o => o.ExcludedTypes = [typeof(Excluded)],
            configurePipeline: probe.Install,
            endpoints: MapMinimal);

        await app.GetAsync(url);

        probe.IsEnvelope.ShouldBe(expected);
    }

    [Theory]
    [InlineData("/minimal/result-failure")]
    [InlineData("/unwrapped/result-failure")]
    public async Task Minimal_FailedResult_NoFeatureInstalled_CoreAddsItsOwn(string url)
    {
        bool? isEnvelope = null;
        await using var app = await TestApp.StartAsync(
            configurePipeline: pipeline => pipeline.Use(async (context, next) =>
            {
                await next(context);
                isEnvelope = context.Features.Get<IResponseEnvelopeFeature>()?.IsEnvelope;
            }),
            endpoints: MapMinimal);

        var response = await app.GetAsync(url);

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.NotFound);
        isEnvelope.ShouldBe(true);
    }

    [Fact]
    public async Task Minimal_FailedResult_ProblemDetails_IsNotEnvelope()
    {
        var probe = new EnvelopeProbe();
        await using var app = await TestApp.StartAsync(
            o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails,
            configurePipeline: probe.Install,
            endpoints: MapMinimal);

        await app.GetAsync("/minimal/result-failure");

        probe.IsEnvelope.ShouldBeFalse();
    }

    [Fact]
    public async Task Minimal_ExcludedPath_IsNotEnvelope()
    {
        var probe = new EnvelopeProbe();
        await using var app = await TestApp.StartAsync(
            o => o.ExcludedPaths = ["/minimal"],
            configurePipeline: probe.Install,
            endpoints: MapMinimal);

        await app.GetAsync("/minimal/own-envelope");

        probe.IsEnvelope.ShouldBeFalse();
    }

    private sealed record Excluded(bool Success, string Name);

    private static void MapMinimal(IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/minimal").WithResponseWrapper();
        api.MapGet("/value", () => new UserDto(1, "Ada"));
        api.MapGet("/typed", () => TypedResults.Ok(new UserDto(1, "Ada")));
        api.MapGet("/own-envelope", () => TypedResults.Ok(ApiResponse<UserDto>.SuccessResult(new UserDto(1, "Ada"))));
        api.MapGet("/result", () => Result<UserDto>.Success(new UserDto(1, "Ada")));
        api.MapGet("/result-of-envelope", () => Result<ApiResponse<UserDto>>.Success(ApiResponse<UserDto>.SuccessResult(new UserDto(1, "Ada"))));
        api.MapGet("/excluded", () => new Excluded(true, "plain"));
        api.MapGet("/excluded-result", () => Result<Excluded>.Success(new Excluded(true, "plain")));
        api.MapGet("/text", () => TypedResults.Text("plain"));
        api.MapGet("/result-failure", () => Result<UserDto>.Failure(Error.NotFound("No such user")));
        endpoints.MapGet("/unwrapped/value", () => new UserDto(1, "Ada"));
        endpoints.MapGet("/unwrapped/result", () => Result<UserDto>.Success(new UserDto(1, "Ada")));
        endpoints.MapGet("/unwrapped/result-failure", () => Result<UserDto>.Failure(Error.NotFound("No such user")));
    }

    /// <summary>An add-on's feature: records the answer and whether it came before the body was written.</summary>
    private sealed class EnvelopeProbe
    {
        public bool IsEnvelope { get; private set; }

        public bool SetBeforeBody { get; private set; }

        public void Install(IApplicationBuilder app) => app.Use((context, next) =>
        {
            context.Features.Set<IResponseEnvelopeFeature>(new Feature(this, context));
            return next(context);
        });

        private sealed class Feature(EnvelopeProbe probe, HttpContext context) : IResponseEnvelopeFeature
        {
            public bool IsEnvelope
            {
                get => probe.IsEnvelope;
                set
                {
                    probe.IsEnvelope = value;
                    probe.SetBeforeBody = !context.Response.HasStarted;
                }
            }
        }
    }
}
