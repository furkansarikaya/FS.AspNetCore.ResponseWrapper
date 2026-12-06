using System.Net;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

/// <summary>
/// Envelope contract for 11.0: user data is never stripped or re-shaped, and envelope fields
/// come from IHas* (copied), IResponseContext, or pagination sources.
/// </summary>
public sealed class EnvelopeTests
{
    [Fact]
    public async Task Collection_ItemsWithMessageProperty_KeepEveryMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/comments");

        var data = response.Json.GetProperty("data");
        data[0].GetProperty("message").GetString().ShouldBe("first");
        data[1].GetProperty("message").GetString().ShouldBe("second");
    }

    [Fact]
    public async Task NestedObject_MessageProperty_IsKept()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/post");

        response.Json.GetProperty("data").GetProperty("topComment").GetProperty("message").GetString().ShouldBe("inner");
    }

    [Theory]
    [InlineData("/api/envelope/stream")]
    [InlineData("/api/envelope/ok-stream")]
    public async Task ReturnedStream_WasWrappedAndFailedWith500_IsWrittenAsIs(string url)
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync(url);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Body.ShouldBe("raw bytes");
    }

    [Fact]
    public async Task IntStatusCodeProperty_IsKeptInData()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/http-log");

        response.Json.GetProperty("data").GetProperty("statusCode").GetInt32().ShouldBe(404);
        response.Has("statusCode").ShouldBeFalse();
    }

    [Fact]
    public async Task MetadataPropertyWithoutInterface_IsKeptInData()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/file");

        response.Json.GetProperty("data").GetProperty("metadata").GetProperty("author").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task Data_UsesApplicationCamelCaseNaming()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/login");

        var data = response.Json.GetProperty("data");
        data.TryGetProperty("token", out _).ShouldBeTrue();
        data.TryGetProperty("Token", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task HasStatusCodeAndMessage_AreCopiedToEnvelopeAndKeptInData()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/login");

        var json = response.Json;
        json.GetProperty("statusCode").GetString().ShouldBe("TWO_FACTOR_REQUIRED");
        json.GetProperty("message").GetString().ShouldBe("Enter the code");
        json.GetProperty("data").GetProperty("statusCode").GetString().ShouldBe("TWO_FACTOR_REQUIRED");
    }

    [Fact]
    public async Task HasStatusCodeWithJsonIgnore_AppearsOnlyInEnvelope()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/order");

        var json = response.Json;
        json.GetProperty("statusCode").GetString().ShouldBe("ORDER_CREATED");
        json.GetProperty("message").GetString().ShouldBe("Created");
        var data = json.GetProperty("data");
        data.GetProperty("orderId").GetString().ShouldBe("ORD-1");
        data.TryGetProperty("statusCode", out _).ShouldBeFalse();
        data.TryGetProperty("message", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task HasMetadata_IsMergedIntoAdditionalAndKeptInData()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/payment");

        response.Json.GetProperty("metadata").GetProperty("additional").GetProperty("paymentMethod").GetString().ShouldBe("card");
        response.Json.GetProperty("data").GetProperty("transactionId").GetString().ShouldBe("TX1");
    }

    [Fact]
    public async Task ResponseContext_SetsMessageCodeAndMetadata()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/context");

        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("From context");
        json.GetProperty("statusCode").GetString().ShouldBe("CONTEXT_CODE");
        json.GetProperty("metadata").GetProperty("additional").GetProperty("source").GetString().ShouldBe("service");
    }

    [Fact]
    public async Task ResponseContext_TakesPrecedenceOverDtoInterfaces()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/context-overrides-dto");

        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("Context wins");
        json.GetProperty("statusCode").GetString().ShouldBe("DTO_CODE");
    }

    [Fact]
    public async Task DuckTypedPage_WithExtraProperties_IsNotReshaped()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/paged-with-summary");

        var json = response.Json;
        json.GetProperty("data").GetProperty("summary").GetString().ShouldBe("kept");
        json.GetProperty("data").GetProperty("page").GetInt32().ShouldBe(1);
        json.GetProperty("metadata").TryGetProperty("pagination", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task PagedResultInterface_SupportsTotalItemsBeyondInt32()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/paged-interface");

        var json = response.Json;
        json.GetProperty("metadata").GetProperty("pagination").GetProperty("totalItems").GetInt64().ShouldBe(6_000_000_000);
        json.GetProperty("data").GetProperty("items").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task MappedPagination_ForTypeUserDoesNotOwn_IsApplied()
    {
        await using var app = await TestApp.StartAsync(o => o.MapPagination<ExternalPage, UserDto>(
            page => page.Rows,
            page => new PaginationMetadata { Page = page.Number, PageSize = 10, TotalItems = page.Count, TotalPages = 4 }));

        var response = await app.GetAsync("/api/envelope/external-page");

        var json = response.Json;
        json.GetProperty("metadata").GetProperty("pagination").GetProperty("page").GetInt32().ShouldBe(4);
        json.GetProperty("data").GetProperty("items")[0].GetProperty("name").GetString().ShouldBe("Grace");
    }

    [Fact]
    public async Task DuckTypedPaginationDisabled_LeavesPageObjectUntouched()
    {
        await using var app = await TestApp.StartAsync(o => o.EnableDuckTypedPagination = false);

        var response = await app.GetAsync("/api/users/paged");

        response.Json.GetProperty("data").GetProperty("page").GetInt32().ShouldBe(2);
        response.Json.GetProperty("metadata").TryGetProperty("pagination", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task SkipAttributeOnAction_ReturnsRawObject()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/skip");

        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("id").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task SkipAttributeOnController_ReturnsRawObject()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/skipped-controller");

        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task SpecialResult_ObjectResult_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/special");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task SpecialResult_ErrorStatus_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/special-error");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("reason").GetString().ShouldBe("locked");
    }

    [Fact]
    public async Task ExcludedPath_MatchesWholeSegmentsOnly()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedPaths = ["/api/use"]);

        var response = await app.GetAsync("/api/users/5");

        response.Has("success").ShouldBeTrue();
    }

    [Fact]
    public async Task Metadata_ByDefault_ContainsNoClientPersonalData()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/5", r =>
        {
            r.Headers.UserAgent.ParseAdd("TestAgent/1.0");
            r.Headers.Add("X-Custom-Tenant", "acme");
        });

        response.Body.ShouldNotContain("TestAgent");
        response.Body.ShouldNotContain("acme");
        response.Body.ShouldNotContain("clientIp", Case.Insensitive);
    }

    [Fact]
    public async Task Metadata_ClientInfoOptIn_IncludesUserAgentAndEchoedHeaders()
    {
        await using var app = await TestApp.StartAsync(o =>
        {
            o.IncludeUserAgent = true;
            o.EchoedRequestHeaders = ["X-Tenant"];
        });

        var response = await app.GetAsync("/api/users/5", r =>
        {
            r.Headers.UserAgent.ParseAdd("TestAgent/1.0");
            r.Headers.Add("X-Tenant", "acme");
        });

        var additional = response.Json.GetProperty("metadata").GetProperty("additional");
        additional.GetProperty("userAgent").GetString().ShouldBe("TestAgent/1.0");
        additional.GetProperty("X-Tenant").GetString().ShouldBe("acme");
    }

    [Fact]
    public async Task CorrelationId_IsEchoedAsResponseHeader()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/5", r => r.Headers.Add("X-Correlation-ID", "corr-1"));

        response.Headers.GetValues("X-Correlation-ID").ShouldBe(["corr-1"]);
    }

    [Fact]
    public async Task CorrelationId_InvalidHeaderValue_IsReplacedWithTraceId()
    {
        await using var app = await TestApp.StartAsync();
        var hostile = new string('a', 500);

        var response = await app.GetAsync("/api/users/5", r => r.Headers.Add("X-Correlation-ID", hostile));

        var correlationId = response.Json.GetProperty("metadata").GetProperty("correlationId").GetString();
        correlationId.ShouldNotBeNullOrEmpty();
        correlationId.ShouldNotBe(hostile);
    }

    [Theory]
    [InlineData("X-API-Version", "2.1", "/api/users/5", "2.1")]
    [InlineData(null, null, "/api/users/5?version=v3", "v3")]
    [InlineData(null, null, "/api/users/5", "1.0")]
    public async Task Version_ValidHeaderOrQuery_IsReported(string? header, string? value, string url, string expected)
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync(url, r =>
        {
            if (header is not null)
            {
                r.Headers.Add(header, value);
            }
        });

        response.Json.GetProperty("metadata").GetProperty("version").GetString().ShouldBe(expected);
    }

    [Theory]
    [InlineData("/api/users/5?version=%3Cscript%3E")]
    [InlineData("/api/users/5?version=2%0D%0Ainjected")]
    public async Task Version_InvalidQueryValue_FallsBackToDefaultApiVersion(string url)
    {
        await using var app = await TestApp.StartAsync(o => o.DefaultApiVersion = "1.5");

        var response = await app.GetAsync(url);

        response.Json.GetProperty("metadata").GetProperty("version").GetString().ShouldBe("1.5");
    }

    [Fact]
    public async Task Version_OverlongHeader_FallsBackToDefaultApiVersion()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/users/5", r => r.Headers.Add("X-API-Version", new string('9', 500)));

        response.Json.GetProperty("metadata").GetProperty("version").GetString().ShouldBe("1.0");
    }

    [Fact]
    public async Task Timestamp_ComesFromRegisteredTimeProvider()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero));
        await using var app = await TestApp.StartAsync(configureServices: s => s.AddSingleton<TimeProvider>(clock));

        var response = await app.GetAsync("/api/users/5");

        response.Json.GetProperty("metadata").GetProperty("timestamp").GetDateTime()
            .ShouldBe(new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc));
    }

    [Fact]
    public async Task NullValue_ReturnsNoContentWithoutEnvelope()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/envelope/null");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task AddResponseWrapperCalledTwice_WrapsOnce()
    {
        await using var app = await TestApp.StartAsync(configureServices: s => s.AddResponseWrapper());

        var response = await app.GetAsync("/api/users/5");

        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(5);
        response.Json.GetProperty("data").TryGetProperty("data", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Enricher_RunsWithTypedResponse()
    {
        await using var app = await TestApp.StartAsync(o => o.ResponseEnrichers.Add(new MessageEnricher("enriched")));

        var response = await app.GetAsync("/api/users/5");

        response.Json.GetProperty("message").GetString().ShouldBe("enriched");
    }

    [Fact]
    public async Task FailingNonCriticalEnricher_DoesNotBreakResponse()
    {
        await using var app = await TestApp.StartAsync(o => o.ResponseEnrichers.Add(new ThrowingEnricher(isCritical: false)));

        var response = await app.GetAsync("/api/users/5");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Json.GetProperty("success").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task FailingCriticalEnricher_FailsClosed()
    {
        await using var app = await TestApp.StartAsync(o => o.ResponseEnrichers.Add(new ThrowingEnricher(isCritical: true)));

        var response = await app.GetAsync("/api/users/5");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Body.ShouldNotContain("\"Ada\"", Case.Sensitive);
    }

    [Fact]
    public async Task MetadataProvider_AddsPrefixedKeys()
    {
        await using var app = await TestApp.StartAsync(o => o.MetadataProviders.Add(new StaticMetadataProvider()));

        var response = await app.GetAsync("/api/users/5");

        response.Json.GetProperty("metadata").GetProperty("additional").GetProperty("static_region").GetString().ShouldBe("eu");
    }

    [Fact]
    public async Task ResponseTransformer_ReplacesData()
    {
        await using var app = await TestApp.StartAsync(o => o.ResponseTransformers.Add(new UpperCaseNameTransformer()));

        var response = await app.GetAsync("/api/users/5");

        response.Json.GetProperty("data").GetProperty("name").GetString().ShouldBe("ADA");
    }

    [Fact]
    public async Task ResponseTransformer_AfterPaginationStage_ReceivesPageItemsAndKeepsPagination()
    {
        await using var app = await TestApp.StartAsync(o => o.ResponseTransformers.Add(new UpperCasePageItemsTransformer()));

        var response = await app.GetAsync("/api/envelope/paged-interface");

        response.Json.GetProperty("data").GetProperty("items")[0].GetProperty("name").GetString().ShouldBe("ADA");
        response.Json.GetProperty("metadata").GetProperty("pagination").GetProperty("totalPages").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task Envelope_SerializesWithApplicationJsonOptions()
    {
        await using var app = await TestApp.StartAsync(configureServices: s =>
            s.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower));

        var response = await app.GetAsync("/api/envelope/payment");

        response.Json.GetProperty("data").GetProperty("transaction_id").GetString().ShouldBe("TX1");
    }
}
