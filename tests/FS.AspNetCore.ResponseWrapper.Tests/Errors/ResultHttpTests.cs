using System.Reflection;
using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Tests.Errors;

/// <summary><see cref="Result{T}"/> and <see cref="Result"/> as <see cref="IResult"/>, MVC action results and metadata providers.</summary>
public sealed class ResultHttpTests
{
    private static readonly MethodInfo AnyMethod = typeof(ResultHttpTests).GetMethod(nameof(ExecuteAsync_WithoutAddResponseWrapper_ThrowsWithHint))!;

    [Fact]
    public async Task ExecuteAsync_WithoutAddResponseWrapper_ThrowsWithHint()
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        IResult result = Result<int>.Success(1);

        var exception = await Should.ThrowAsync<InvalidOperationException>(() => result.ExecuteAsync(context));

        exception.Message.ShouldContain("AddResponseWrapper");
    }

    [Fact]
    public async Task ExecuteAsync_NonGenericWithoutAddResponseWrapper_Throws()
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        IResult result = Result.Success();

        await Should.ThrowAsync<InvalidOperationException>(() => result.ExecuteAsync(context));
    }

    [Fact]
    public async Task ExecuteAsync_NullContext_Throws()
    {
        IResult result = Result<int>.Success(1);

        await Should.ThrowAsync<ArgumentNullException>(() => result.ExecuteAsync(null!));
    }

    [Fact]
    public void Convert_ResultOfT_ReturnsObjectResultCarryingTheResult()
    {
        var result = Result<int>.Success(1);

        var actionResult = ((IConvertToActionResult)result).Convert();

        var objectResult = actionResult.ShouldBeOfType<ObjectResult>();
        objectResult.Value.ShouldBeSameAs(result);
        objectResult.DeclaredType.ShouldBe(typeof(Result<int>));
    }

    [Fact]
    public void Convert_Result_ReturnsObjectResultCarryingTheResult()
    {
        var result = Result.Success();

        var actionResult = ((IConvertToActionResult)result).Convert();

        actionResult.ShouldBeOfType<ObjectResult>().Value.ShouldBeSameAs(result);
    }

    [Fact]
    public void PopulateMetadata_ResultOfT_AddsMarkerAndProduces200WithValueType()
    {
        var builder = CreateBuilder();

        PopulateMetadata<Result<string>>(builder);

        builder.Metadata.ShouldContain(ResponseWrapperEndpointMetadata.Instance);
        var produces = builder.Metadata.OfType<IProducesResponseTypeMetadata>().Single();
        produces.StatusCode.ShouldBe(200);
        produces.Type.ShouldBe(typeof(string));
        produces.ContentTypes.ShouldBe(["application/json"]);
    }

    [Fact]
    public void PopulateMetadata_Result_AddsMarkerOnly()
    {
        var builder = CreateBuilder();

        PopulateMetadata<Result>(builder);

        builder.Metadata.ShouldBe([ResponseWrapperEndpointMetadata.Instance]);
    }

    private static RouteEndpointBuilder CreateBuilder() =>
        new(_ => Task.CompletedTask, RoutePatternFactory.Parse("/x"), 0);

    private static void PopulateMetadata<T>(EndpointBuilder builder)
        where T : IEndpointMetadataProvider =>
        T.PopulateMetadata(AnyMethod, builder);
}
