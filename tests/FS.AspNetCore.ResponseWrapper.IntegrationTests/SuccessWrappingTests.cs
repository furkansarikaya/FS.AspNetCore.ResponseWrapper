using System.Net;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

public sealed class SuccessWrappingTests
{
    [Fact]
    public async Task Get_ObjectResult_IsWrappedInSuccessEnvelope()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/5");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeTrue();
        json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(5);
        json.GetProperty("data").GetProperty("name").GetString().ShouldBe("Ada");
        response.Has("errors").ShouldBeFalse();
    }

    [Fact]
    public async Task Get_PolymorphicDeclaredType_KeepsTypeDiscriminator()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/shape");

        response.Json.GetProperty("data").GetRawText().ShouldBe("""{"$type":"circle","radius":2}""");
    }

    [Fact]
    public async Task Get_SubclassOfApiResponse_IsNotWrappedAgain()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/derived-envelope");

        response.Json.GetProperty("message").GetString().ShouldBe("own");
        response.Json.GetProperty("data").GetRawText().ShouldBe("""{"id":1,"name":"Ada"}""");
    }

    [Fact]
    public async Task Get_ListOfPolymorphicType_KeepsTypeDiscriminator()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/shapes");

        response.Json.GetProperty("data").GetRawText().ShouldBe("""[{"$type":"circle","radius":1}]""");
    }

    [Fact]
    public async Task Get_ObjectResult_IncludesRequestMetadata()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/5");

        var metadata = response.Json.GetProperty("metadata");
        metadata.GetProperty("requestId").GetString().ShouldNotBeNullOrWhiteSpace();
        metadata.GetProperty("path").GetString().ShouldBe("/api/users/5");
        metadata.GetProperty("method").GetString().ShouldBe("GET");
        metadata.TryGetProperty("timestamp", out _).ShouldBeTrue();
    }

    [Fact]
    public async Task Get_Collection_IsWrappedAsArray()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users");

        var data = response.Json.GetProperty("data");
        data.ValueKind.ShouldBe(JsonValueKind.Array);
        data.GetArrayLength().ShouldBe(2);
        data[1].GetProperty("name").GetString().ShouldBe("Linus");
    }

    [Fact]
    public async Task Get_ActionResultOfT_IsWrapped()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/action-result/3");

        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task Post_CreatedAtAction_KeepsStatusCodeAndLocation()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.PostAsync("/api/users");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location.ShouldNotBeNull();
        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(7);
    }

    [Fact]
    public async Task Get_StringResult_IsWrapped()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/string");

        response.Json.GetProperty("data").GetString().ShouldBe("plain");
    }

    [Fact]
    public async Task Get_AlreadyWrappedResponse_IsNotWrappedTwice()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/wrapped");

        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("custom");
        json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(1);
        json.GetProperty("data").TryGetProperty("data", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Get_FileResult_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/file");

        response.MediaType.ShouldBe("text/plain");
        response.Body.ShouldBe("hello");
    }

    [Fact]
    public async Task Get_RedirectResult_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/redirect");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task Get_NoContentResult_StaysEmpty()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/no-content");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task Get_ControllerWithoutApiControllerAttribute_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/plain");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("id").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task Get_HasStatusCodeAndMessage_PromotesBothToEnvelope()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/login");

        var json = response.Json;
        json.GetProperty("statusCode").GetString().ShouldBe("TWO_FACTOR_REQUIRED");
        json.GetProperty("message").GetString().ShouldBe("Enter the code");
    }

    [Fact]
    public async Task Get_HasMetadata_MergesIntoAdditionalMetadata()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/payment");

        var additional = response.Json.GetProperty("metadata").GetProperty("additional");
        additional.GetProperty("paymentMethod").GetString().ShouldBe("card");
    }

    [Fact]
    public async Task Get_DuckTypedPagedResult_MovesPagingToMetadata()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/paged");

        var json = response.Json;
        var pagination = json.GetProperty("metadata").GetProperty("pagination");
        pagination.GetProperty("page").GetInt32().ShouldBe(2);
        pagination.GetProperty("totalItems").GetInt32().ShouldBe(5);
        pagination.GetProperty("hasNextPage").GetBoolean().ShouldBeTrue();
        json.GetProperty("data").GetProperty("items").GetArrayLength().ShouldBe(1);
    }
}
