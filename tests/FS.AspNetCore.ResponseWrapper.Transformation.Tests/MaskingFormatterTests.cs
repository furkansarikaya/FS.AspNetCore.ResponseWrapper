using System.Net;
using FS.AspNetCore.ResponseWrapper.Transformation.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Tests;

/// <summary>
/// [Mask] lives in the System.Text.Json contract. A client must not get the unmasked values by asking, through
/// <c>Accept</c>, for another output formatter the application registered (XML).
/// </summary>
public sealed class MaskingFormatterTests
{
    [Theory]
    [InlineData("application/xml")]
    [InlineData("text/xml")]
    public async Task Mvc_AcceptXmlForMaskedType_WritesMaskedJsonInsteadOfUnmaskedXml(string accept)
    {
        await using var app = await StartWithXmlAsync();

        var response = await app.GetAsync("/api/customer", accept);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Body.ShouldNotContain("hunter2");
        response.Body.ShouldNotContain("ada@example.com");
        response.MediaType.ShouldBe("application/json");
        response.Data.GetProperty("password").GetString().ShouldBe("********");
    }

    [Fact]
    public async Task Mvc_AcceptXmlForRecordParameterMaskInNestedList_WritesMaskedJson()
    {
        await using var app = await StartWithXmlAsync();

        var response = await app.GetAsync("/api/wallet", "application/xml");

        response.Body.ShouldNotContain("4111 1111 1111 1234");
        response.Data.GetProperty("cards")[0].GetProperty("number").GetString().ShouldBe("**** **** **** 1234");
    }

    [Fact]
    public async Task Mvc_AcceptXmlForMaskedDictionaryValues_WritesMaskedJson()
    {
        await using var app = await StartWithXmlAsync();

        var response = await app.GetAsync("/api/customers-by-name", "application/xml");

        response.Body.ShouldNotContain("hunter2");
        response.Data.GetProperty("ada").GetProperty("password").GetString().ShouldBe("********");
    }

    [Fact]
    public async Task Mvc_AcceptXmlForMaskedTypeOnSkippedEndpoint_WritesMaskedJson()
    {
        await using var app = await StartWithXmlAsync(configureWrapper: o => o.ExcludedPaths = ["/api"]);

        var response = await app.GetAsync("/api/customer", "application/xml");

        response.Body.ShouldNotContain("hunter2");
        response.MediaType.ShouldBe("application/json");
    }

    [Fact]
    public async Task Mvc_AcceptXmlForTypeWithoutMask_StillWritesXml()
    {
        await using var app = await StartWithXmlAsync();

        var response = await app.GetAsync("/api/part", "application/xml");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.MediaType.ShouldBe("application/xml");
        response.Body.ShouldContain("bolt");
    }

    [Fact]
    public async Task Mvc_AcceptXmlForMaskedTypeWithReturnHttpNotAcceptable_Returns406()
    {
        await using var app = await StartWithXmlAsync(configureMvc: mvc => mvc.ReturnHttpNotAcceptable = true);

        var response = await app.GetAsync("/api/customer", "application/xml");

        response.StatusCode.ShouldBe(HttpStatusCode.NotAcceptable);
        response.Body.ShouldNotContain("hunter2");
    }

    private static Task<TestApp> StartWithXmlAsync(
        Action<FS.AspNetCore.ResponseWrapper.Models.ResponseWrapperOptions>? configureWrapper = null,
        Action<MvcOptions>? configureMvc = null) =>
        TestApp.StartAsync(
            configureWrapper: configureWrapper,
            configureServices: services =>
            {
                services.AddControllers().AddXmlSerializerFormatters().AddXmlDataContractSerializerFormatters();
                if (configureMvc is not null)
                {
                    services.Configure(configureMvc);
                }
            });
}
