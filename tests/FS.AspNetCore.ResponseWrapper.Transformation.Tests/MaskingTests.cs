using System.Net;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Transformation.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Tests;

/// <summary>[Mask] applied through the host's JSON contract: every serialization of the type is masked.</summary>
public sealed class MaskingTests
{
    public sealed class Secret
    {
        [Mask(typeof(BracketStrategy))]
        public string Value { get; set; } = "";
    }

    public sealed class BracketStrategy : IMaskingStrategy
    {
        public string Mask(string value) => $"<{value}>";
    }

    public sealed class Emoji
    {
        [Mask(MaskStrategy.Partial, KeepFirst = 1, KeepLast = 1)]
        public string Name { get; set; } = "";

        [Mask(MaskStrategy.Email)]
        public string Email { get; set; } = "";
    }

    public sealed class Counter
    {
        [Mask]
        public int Pin { get; set; }
    }

    public sealed class WrongStrategy
    {
        [Mask(typeof(string))]
        public string Value { get; set; } = "";
    }

    public sealed class Injected(string suffix) : IMaskingStrategy
    {
        public string Mask(string value) => "masked-" + suffix;
    }

    public sealed class UsesInjected
    {
        [Mask(typeof(Injected))]
        public string Value { get; set; } = "";
    }

    [Fact]
    public async Task Mvc_RootObject_MasksAnnotatedProperties()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/customer");

        response.Data.GetProperty("email").GetString().ShouldBe("a***@example.com");
        response.Data.GetProperty("password").GetString().ShouldBe("********");
        response.Data.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task Mvc_NestedObject_MasksNestedProperty()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/customer");

        var address = response.Data.GetProperty("address");
        address.GetProperty("postalCode").GetString().ShouldBe("***Y4");
        address.GetProperty("city").GetString().ShouldBe("London");
    }

    [Fact]
    public async Task Mvc_List_MasksEveryItem()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/customers");

        response.Data[0].GetProperty("email").GetString().ShouldBe("a***@example.com");
        response.Data[1].GetProperty("email").GetString().ShouldBe("g***@example.com");
    }

    [Fact]
    public async Task Mvc_RecordPrimaryConstructorParameter_MasksPropertyInNestedList()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/wallet");

        var cards = response.Data.GetProperty("cards");
        cards[0].GetProperty("number").GetString().ShouldBe("**** **** **** 1234");
        cards[1].GetProperty("number").GetString().ShouldBe("****-****-****-9876");
        cards[0].GetProperty("holder").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task Mvc_NullMaskedValue_StaysNull()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/customer-without-address");

        response.Data.GetProperty("password").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task MinimalApi_MapGetReturningObject_MasksWithHttpJsonOptions()
    {
        await using var app = await TestApp.StartAsync(mapEndpoints: a => a.MapGet("/minimal/customer", () => Samples.Ada()));

        var response = await app.GetAsync("/minimal/customer");

        response.Json.GetProperty("email").GetString().ShouldBe("a***@example.com");
        response.Json.GetProperty("address").GetProperty("postalCode").GetString().ShouldBe("***Y4");
    }

    [Fact]
    public async Task MinimalApi_TypedResultsList_MasksEveryItem()
    {
        await using var app = await TestApp.StartAsync(mapEndpoints: a =>
            a.MapGet("/minimal/customers", () => TypedResults.Ok(new[] { Samples.Ada(), Samples.Grace() })));

        var response = await app.GetAsync("/minimal/customers");

        response.Json[1].GetProperty("password").GetString().ShouldBe("********");
    }

    [Fact]
    public async Task AddResponseWrapperTransformation_CalledTwice_MasksOnce()
    {
        await using var app = await TestApp.StartAsync(
            configureServices: s => s.AddResponseWrapperTransformation(),
            mapEndpoints: a => a.MapGet("/minimal/secret", () => new Secret { Value = "abc" }));

        var response = await app.GetAsync("/minimal/secret");

        response.Json.GetProperty("value").GetString().ShouldBe("<abc>");
    }

    [Fact]
    public void Serialize_CustomStrategyRegisteredInServices_UsesRegisteredInstance()
    {
        var options = MvcOptions(s => s.AddSingleton(new Injected("from-di")));

        var json = JsonSerializer.Serialize(new UsesInjected { Value = "x" }, options);

        json.ShouldBe("""{"value":"masked-from-di"}""");
    }

    [Fact]
    public void Serialize_MaskOnNonStringProperty_ThrowsNamingTypeAndProperty()
    {
        var options = MvcOptions();

        var exception = Should.Throw<InvalidOperationException>(() => JsonSerializer.Serialize(new Counter { Pin = 1 }, options));

        exception.Message.ShouldContain("Counter.Pin");
        exception.Message.ShouldContain("string");
    }

    [Fact]
    public void Serialize_StrategyTypeNotImplementingInterface_ThrowsNamingStrategyType()
    {
        var options = MvcOptions();

        var exception = Should.Throw<InvalidOperationException>(() => JsonSerializer.Serialize(new WrongStrategy(), options));

        exception.Message.ShouldContain(nameof(IMaskingStrategy));
        exception.Message.ShouldContain("System.String");
    }

    [Fact]
    public void Deserialize_MaskedProperty_ReadsOriginalValue()
    {
        var options = MvcOptions();

        var customer = JsonSerializer.Deserialize<Customer>("""{"email":"ada@example.com"}""", options)!;

        customer.Email.ShouldBe("ada@example.com");
    }

    [Fact]
    public void Serialize_HttpJsonOptionsWithoutResolver_MasksWithReflectionResolver()
    {
        var services = new ServiceCollection();
        services.Configure<HttpJsonOptions>(o => o.SerializerOptions.TypeInfoResolver = null);
        services.AddResponseWrapperTransformation();
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<HttpJsonOptions>>().Value.SerializerOptions;

        var json = JsonSerializer.Serialize(new Secret { Value = "abcd" }, options);

        json.ShouldBe("""{"value":"<abcd>"}""");
    }

    [Fact]
    public async Task Mvc_UnwrappedResponse_StillMasked()
    {
        await using var app = await TestApp.StartAsync(configureWrapper: o => o.WrapSuccessResponses = false);

        var response = await app.GetAsync("/api/customer");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Json.GetProperty("email").GetString().ShouldBe("a***@example.com");
    }

    [Fact]
    public void Serialize_MaskBoundaryInsideSurrogatePair_MasksWholeCharacter()
    {
        var options = MvcOptions();

        var json = JsonSerializer.Serialize(new Emoji { Name = "\U0001F600abc\U0001F600", Email = "\U0001F600x@example.com" }, options);

        json.ShouldBe("""{"name":"*******","email":"***@example.com"}""");
    }

    private static JsonSerializerOptions MvcOptions(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddResponseWrapperTransformation();
        configure?.Invoke(services);
        var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<MvcJsonOptions>>().Value.JsonSerializerOptions;
    }
}
