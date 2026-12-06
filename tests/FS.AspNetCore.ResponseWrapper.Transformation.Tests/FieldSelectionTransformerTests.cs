using System.Text.Json;
using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Extensibility;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Transformation.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Tests;

/// <summary>The registered transformer outside MVC: endpoints that are not controller actions use the minimal-API JSON options.</summary>
public sealed class FieldSelectionTransformerTests
{
    private static IResponseTransformer CreateTransformer(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddResponseWrapperTransformation(o => o.EnableFieldSelection = true);
        configure?.Invoke(services);
        var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<ResponseWrapperOptions>>().Value.ResponseTransformers.ShouldHaveSingleItem();
    }

    private static DefaultHttpContext Request(string query) => new() { Request = { QueryString = new QueryString(query) } };

    [Fact]
    public void Stage_IsAfterPagination()
    {
        var transformer = CreateTransformer();

        var stage = transformer.Stage;

        stage.ShouldBe(ResponseTransformerStage.AfterPagination);
    }

    [Fact]
    public void Transform_NonMvcEndpoint_UsesMinimalApiJsonOptions()
    {
        var transformer = CreateTransformer(s =>
            s.Configure<HttpJsonOptions>(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower));
        var address = new Address { City = "Oslo", Street = "Karl Johans gate", PostalCode = "0154" };

        var result = transformer.Transform(address, Request("?fields=postal_code"));

        result.ShouldBeOfType<JsonObject>().ToJsonString().ShouldBe("""{"postal_code":"**54"}""");
    }

    [Fact]
    public void Transform_NoFieldsParameter_ReturnsSameInstance()
    {
        var transformer = CreateTransformer();
        var customer = Samples.Ada();

        var result = transformer.Transform(customer, Request(""));

        result.ShouldBeSameAs(customer);
    }

    [Fact]
    public void CanTransform_SelectionDisabled_ReturnsFalse()
    {
        var services = new ServiceCollection();
        services.AddResponseWrapperTransformation();
        using var provider = services.BuildServiceProvider();
        var transformer = provider.GetRequiredService<IOptions<ResponseWrapperOptions>>().Value.ResponseTransformers.ShouldHaveSingleItem();

        var canTransform = transformer.CanTransform(typeof(Customer));

        canTransform.ShouldBeFalse();
    }
}
