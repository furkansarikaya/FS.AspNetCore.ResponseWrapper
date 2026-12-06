using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Internal;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace FS.AspNetCore.ResponseWrapper.Tests.Filters;

public sealed class HttpResultTypeMapperTests
{
    [Fact]
    public void Convert_HttpResult_ReturnsResultTheFilterCanRead()
    {
        var mapper = new HttpResultTypeMapper(inner: null);
        var ok = TypedResults.Ok("x");

        var converted = mapper.Convert(ok, ok.GetType());

        converted.ShouldBeOfType<HttpResultActionResult>().Result.ShouldBeSameAs(ok);
    }

    [Fact]
    public void Convert_ResultOfT_UsesItsOwnConversion()
    {
        var mapper = new HttpResultTypeMapper(inner: null);

        var converted = mapper.Convert(Result<int>.Success(1), typeof(Result<int>));

        converted.ShouldBeOfType<ObjectResult>().Value.ShouldBeOfType<Result<int>>();
    }

    [Fact]
    public void Convert_PlainValueWithoutInnerMapper_ReturnsObjectResultWithDeclaredType()
    {
        var mapper = new HttpResultTypeMapper(inner: null);

        var converted = mapper.Convert("x", typeof(object));

        var objectResult = converted.ShouldBeOfType<ObjectResult>();
        objectResult.Value.ShouldBe("x");
        objectResult.DeclaredType.ShouldBe(typeof(object));
    }

    [Fact]
    public void GetResultDataType_ActionResultOfTWithoutInnerMapper_ReturnsT()
    {
        var mapper = new HttpResultTypeMapper(inner: null);

        mapper.GetResultDataType(typeof(ActionResult<string>)).ShouldBe(typeof(string));
        mapper.GetResultDataType(typeof(int)).ShouldBe(typeof(int));
    }

    [Fact]
    public void ConvertAndGetResultDataType_WithInnerMapper_DelegateEverythingButHttpResults()
    {
        var inner = Substitute.For<IActionResultTypeMapper>();
        var innerResult = new OkResult();
        inner.Convert("x", typeof(string)).Returns(innerResult);
        inner.GetResultDataType(typeof(string)).Returns(typeof(int));
        var mapper = new HttpResultTypeMapper(inner);

        mapper.Convert("x", typeof(string)).ShouldBeSameAs(innerResult);
        mapper.GetResultDataType(typeof(string)).ShouldBe(typeof(int));
    }

    [Fact]
    public void AddResponseWrapper_BeforeAddControllers_MapperStillConvertsHttpResults()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddResponseWrapper();
        services.AddControllers();
        using var provider = services.BuildServiceProvider();

        var mapper = provider.GetRequiredService<IActionResultTypeMapper>();

        mapper.Convert(TypedResults.NotFound(), typeof(IResult)).ShouldBeOfType<HttpResultActionResult>();
        mapper.Convert(1, typeof(int)).ShouldBeOfType<ObjectResult>();
    }

    [Fact]
    public void AddResponseWrapper_AfterAddControllers_DecoratesMvcMapper()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddControllers();
        services.AddResponseWrapper();
        using var provider = services.BuildServiceProvider();

        var mapper = provider.GetRequiredService<IActionResultTypeMapper>();

        provider.GetServices<IActionResultTypeMapper>().Count().ShouldBe(1);
        mapper.Convert(TypedResults.NotFound(), typeof(IResult)).ShouldBeOfType<HttpResultActionResult>();
        mapper.GetResultDataType(typeof(ActionResult<string>)).ShouldBe(typeof(string));
    }

    [Fact]
    public void AddResponseWrapper_ApplicationMapperInstanceOrFactory_IsDecorated()
    {
        var instance = Substitute.For<IActionResultTypeMapper>();
        instance.GetResultDataType(typeof(string)).Returns(typeof(long));
        var withInstance = new ServiceCollection().AddLogging().AddSingleton(instance);
        var withFactory = new ServiceCollection().AddLogging().AddSingleton(_ => instance);
        withInstance.AddResponseWrapper();
        withFactory.AddResponseWrapper();
        using var first = withInstance.BuildServiceProvider();
        using var second = withFactory.BuildServiceProvider();

        first.GetRequiredService<IActionResultTypeMapper>().GetResultDataType(typeof(string)).ShouldBe(typeof(long));
        second.GetRequiredService<IActionResultTypeMapper>().GetResultDataType(typeof(string)).ShouldBe(typeof(long));
    }

    [Fact]
    public async Task ExecuteResultAsync_ExecutesTheHttpResult()
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        var result = new HttpResultActionResult(TypedResults.StatusCode(418));

        await result.ExecuteResultAsync(new ActionContext { HttpContext = httpContext });

        httpContext.Response.StatusCode.ShouldBe(418);
    }
}
