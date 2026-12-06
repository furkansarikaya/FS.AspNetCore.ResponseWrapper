using System.Net;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests;

/// <summary>
/// Error path for 11.0: one exception→status registry, IExceptionHandler, Result&lt;T&gt;, ≥400 MVC results
/// as error envelopes, and the optional ProblemDetails format.
/// </summary>
public sealed class ErrorPathTests
{
    private const string Base = "/api/error-paths";

    // ----- [ApiController] model validation and ≥400 MVC results -----

    [Fact]
    public async Task ModelValidation_InvalidBody_ReturnsErrorEnvelopeWithFieldErrors()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.PostJsonAsync($"{Base}/sign-up", """{"email":null,"age":0}""");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("statusCode").GetString().ShouldBe("VALIDATION_ERROR");
        var fields = json.GetProperty("validationErrors");
        fields.GetProperty("Email").GetArrayLength().ShouldBe(1);
        fields.GetProperty("Age").GetArrayLength().ShouldBe(1);
        json.GetProperty("errors").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task ModelValidation_InvalidBody_HasNoProblemDetailsFields()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.PostJsonAsync($"{Base}/sign-up", """{"email":null,"age":0}""");

        response.Has("title").ShouldBeFalse();
        response.Has("type").ShouldBeFalse();
    }

    [Fact]
    public async Task NotFoundWithMessage_ReturnsErrorEnvelopeWithThatMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/not-found-message");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("message").GetString().ShouldBe("User 5 missing");
        json.GetProperty("errors")[0].GetString().ShouldBe("User 5 missing");
        json.GetProperty("statusCode").GetString().ShouldBe("NOT_FOUND");
    }

    [Fact]
    public async Task NotFoundWithoutBody_ReturnsErrorEnvelopeWithConfiguredMessage()
    {
        await using var app = await TestApp.StartAsync(configureErrors: e => e.NotFoundErrorMessage = "Kayıt yok");

        var response = await app.GetAsync($"{Base}/not-found-empty");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/json");
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("message").GetString().ShouldBe("Kayıt yok");
        json.GetProperty("statusCode").GetString().ShouldBe("NOT_FOUND");
    }

    [Fact]
    public async Task BadRequestWithObject_KeepsObjectAsData()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/bad-request-object");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("data").GetProperty("reason").GetString().ShouldBe("quota");
        json.GetProperty("statusCode").GetString().ShouldBe("BAD_REQUEST");
    }

    [Fact]
    public async Task ErrorResult_WrapErrorResponsesDisabled_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync(o => o.WrapErrorResponses = false);

        var response = await app.GetAsync($"{Base}/not-found-message");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Body.ShouldNotContain("success");
        response.Body.ShouldContain("User 5 missing");
    }

    [Fact]
    public async Task ErrorResult_ExcludedPath_IsNotWrapped()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedPaths = [Base]);

        var response = await app.GetAsync($"{Base}/not-found-message");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Body.ShouldNotContain("success");
    }

    // ----- Exceptions through the registry -----

    [Fact]
    public async Task ValidationExceptionWithMessageOnly_KeepsMessageInErrors()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/validation-message");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("Validation errors occurred");
        json.GetProperty("errors")[0].GetString().ShouldBe("Email is required");
        response.Has("validationErrors").ShouldBeFalse();
    }

    [Fact]
    public async Task ValidationExceptionWithFields_ReturnsFieldErrorsAndFlatErrors()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/validation-fields");

        var json = response.Json;
        json.GetProperty("validationErrors").GetProperty("email")[0].GetString().ShouldBe("required");
        json.GetProperty("validationErrors").GetProperty("age")[0].GetString().ShouldBe("too low");
        json.GetProperty("errors").EnumerateArray().Select(e => e.GetString()).ShouldBe(["required", "too low"], ignoreOrder: true);
    }

    [Fact]
    public async Task ValidationExceptionWithFieldsAndMessage_UsesMessageAsEnvelopeMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/validation-fields-message");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("Registration failed");
        json.GetProperty("errors")[0].GetString().ShouldBe("already taken");
        json.GetProperty("validationErrors").GetProperty("email")[0].GetString().ShouldBe("already taken");
        json.GetProperty("statusCode").GetString().ShouldBe("VALIDATION_ERROR");
    }

    [Fact]
    public async Task ValidationExceptionWithFieldsWithoutMessage_UsesConfiguredValidationMessage()
    {
        await using var app = await TestApp.StartAsync(configureErrors: e => e.ValidationErrorMessage = "Geçersiz istek");

        var response = await app.GetAsync($"{Base}/validation-fields");

        response.Json.GetProperty("message").GetString().ShouldBe("Geçersiz istek");
    }

    [Fact]
    public async Task SystemUnauthorizedAccessException_Returns401WithoutLeakingPath()
    {
        await using var app = await TestApp.StartAsync(configureErrors: e => e.UnauthorizedAccessMessage = "Giriş gerekli");

        var response = await app.GetAsync($"{Base}/system-unauthorized");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Body.ShouldNotContain("secrets");
        response.Body.ShouldNotContain("key.pem");
        response.Json.GetProperty("message").GetString().ShouldBe("Giriş gerekli");
        response.Json.GetProperty("statusCode").GetString().ShouldBe("UNAUTHORIZED");
    }

    [Fact]
    public async Task ApplicationException_Returns500WithoutLeakingMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/application-exception");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Body.ShouldNotContain("10.0.0.5");
        response.Json.GetProperty("message").GetString().ShouldBe("Application error occurred");
        response.Json.GetProperty("statusCode").GetString().ShouldBe("APPLICATION_ERROR");
    }

    [Fact]
    public async Task ApplicationExceptionBaseSubclassWithoutMapping_Returns500WithCodeAndNoMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/payment-failed");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Body.ShouldNotContain("gateway internals");
        response.Json.GetProperty("statusCode").GetString().ShouldBe("PAYMENT_FAILED");
        response.Json.GetProperty("message").GetString().ShouldBe("An unexpected error occurred");
    }

    [Fact]
    public async Task UnmappedUserException_Returns500WithoutLeakingMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/payment-declined");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Body.ShouldNotContain("Card declined");
        response.Json.GetProperty("statusCode").GetString().ShouldBe("INTERNAL_ERROR");
    }

    [Fact]
    public async Task MapException_UserTypeWithExposedMessage_UsesMappedStatusCodeAndMessage()
    {
        await using var app = await TestApp.StartAsync(o =>
            o.MapException<PaymentDeclinedException>(402, "PAYMENT_DECLINED", exposeMessage: true));

        var response = await app.GetAsync($"{Base}/payment-declined");

        response.StatusCode.ShouldBe(HttpStatusCode.PaymentRequired);
        response.Json.GetProperty("statusCode").GetString().ShouldBe("PAYMENT_DECLINED");
        response.Json.GetProperty("message").GetString().ShouldBe("Card declined");
        response.Json.GetProperty("errors")[0].GetString().ShouldBe("Card declined");
    }

    [Fact]
    public async Task MapException_MessageFactory_UsesFactoryMessage()
    {
        await using var app = await TestApp.StartAsync(o =>
            o.MapException<PaymentDeclinedException>(402, message: ex => $"Payment declined ({ex.GetType().Name})"));

        var response = await app.GetAsync($"{Base}/payment-declined");

        response.Json.GetProperty("message").GetString().ShouldBe("Payment declined (PaymentDeclinedException)");
        response.Body.ShouldNotContain("Card declined");
    }

    [Fact]
    public async Task MapException_WithoutMessageOrExpose_UsesGenericMessage()
    {
        await using var app = await TestApp.StartAsync(o => o.MapException<PaymentDeclinedException>(402));

        var response = await app.GetAsync($"{Base}/payment-declined");

        response.StatusCode.ShouldBe(HttpStatusCode.PaymentRequired);
        response.Body.ShouldNotContain("Card declined");
        response.Json.GetProperty("message").GetString().ShouldBe("Payment Required");
        response.Json.GetProperty("statusCode").GetString().ShouldBe("HTTP_402");
    }

    [Fact]
    public async Task MapException_BaseTypeMapped_AppliesToDerivedException()
    {
        await using var app = await TestApp.StartAsync(o => o.MapException<DomainException>(422, "DOMAIN_ERROR"));

        var response = await app.GetAsync($"{Base}/order-locked");

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        response.Json.GetProperty("statusCode").GetString().ShouldBe("DOMAIN_ERROR");
    }

    [Fact]
    public async Task MapException_BaseAndDerivedMapped_MostDerivedWinsRegardlessOfOrder()
    {
        await using var app = await TestApp.StartAsync(o => o
            .MapException<OrderLockedException>(409, "ORDER_LOCKED")
            .MapException<DomainException>(422, "DOMAIN_ERROR"));

        var response = await app.GetAsync($"{Base}/order-locked");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Json.GetProperty("statusCode").GetString().ShouldBe("ORDER_LOCKED");
    }

    [Fact]
    public async Task MapException_ApplicationExceptionBaseCode_WinsOverMappingCode()
    {
        await using var app = await TestApp.StartAsync(o => o.MapException<PaymentFailedException>(502, "GATEWAY"));

        var response = await app.GetAsync($"{Base}/payment-failed");

        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        response.Json.GetProperty("statusCode").GetString().ShouldBe("PAYMENT_FAILED");
    }

    [Fact]
    public async Task ExposeMessageInExceptionData_Returns400WithMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/expose-message");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("message").GetString().ShouldBe("Order already shipped");
    }

    [Fact]
    public async Task TimeoutException_UsesConfiguredTimeoutMessage()
    {
        await using var app = await TestApp.StartAsync(configureErrors: e => e.TimeoutErrorMessage = "Zaman aşımı");

        var response = await app.GetAsync($"{Base}/timeout");

        response.StatusCode.ShouldBe(HttpStatusCode.RequestTimeout);
        response.Json.GetProperty("message").GetString().ShouldBe("Zaman aşımı");
        response.Json.GetProperty("errors")[0].GetString().ShouldBe("upstream");
    }

    [Fact]
    public async Task ExceptionHandler_ErrorResponse_KeepsCorrelationIdHeader()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/timeout", r => r.Headers.Add("X-Correlation-ID", "corr-err"));

        response.Headers.GetValues("X-Correlation-ID").ShouldBe(["corr-err"]);
        response.Json.GetProperty("metadata").GetProperty("correlationId").GetString().ShouldBe("corr-err");
    }

    [Fact]
    public async Task ExceptionAfterResponseStarted_AbortsResponseWithOriginalException()
    {
        await using var app = await TestApp.StartAsync();

        var exception = await Should.ThrowAsync<HttpRequestException>(() => app.GetAsync($"{Base}/started"));

        var original = exception.GetBaseException().ShouldBeOfType<InvalidOperationException>();
        original.Message.ShouldBe("after start");
    }

    // ----- Result<T> / Result -----

    [Fact]
    public async Task ResultSuccess_ReturnsEnvelopeWithValueAsData()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/result/ok");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeTrue();
        json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(1);
        json.GetProperty("data").GetProperty("name").GetString().ShouldBe("Ada");
        json.GetProperty("data").TryGetProperty("isSuccess", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task ResultWithEnvelopeFields_SetsMessageStatusCodeAndMetadata()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/result/ok-with-envelope");

        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("Loaded");
        json.GetProperty("statusCode").GetString().ShouldBe("USER_LOADED");
        json.GetProperty("metadata").GetProperty("additional").GetProperty("cache").GetString().ShouldBe("miss");
    }

    [Fact]
    public async Task ResultWithHttpStatus201_ReturnsCreated()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/result/created");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(9);
    }

    [Fact]
    public async Task ResultSuccess_ExcludedValueType_WritesPlainValue()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedTypes = [typeof(UserDto)]);

        var response = await app.GetAsync($"{Base}/result/ok");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("name").GetString().ShouldBe("Ada");
    }

    [Fact]
    public async Task ResultWithHttpStatus201_ExcludedValueType_KeepsStatusWithoutEnvelope()
    {
        await using var app = await TestApp.StartAsync(o => o.ExcludedTypes = [typeof(UserDto)]);

        var response = await app.GetAsync($"{Base}/result/created-excluded");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("id").GetInt32().ShouldBe(9);
    }

    [Fact]
    public async Task ResultBind_OuterWithMessageAndMetadata_ReachEnvelope()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/result/bind");

        var json = response.Json;
        json.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(7);
        json.GetProperty("message").GetString().ShouldBe("Customer found");
        json.GetProperty("metadata").GetProperty("additional").GetProperty("step").GetString().ShouldBe("customer");
    }

    [Fact]
    public async Task ResultNotFound_ReturnsErrorEnvelopeWithErrorMessageAndCode()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/result/not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("message").GetString().ShouldBe("User 7 was not found");
        json.GetProperty("statusCode").GetString().ShouldBe("USER_NOT_FOUND");
        json.GetProperty("errors")[0].GetString().ShouldBe("User 7 was not found");
    }

    [Fact]
    public async Task ResultValidation_ReturnsFieldErrorsWithConfiguredMessage()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/result/validation");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var json = response.Json;
        json.GetProperty("message").GetString().ShouldBe("Validation errors occurred");
        json.GetProperty("statusCode").GetString().ShouldBe("VALIDATION_ERROR");
        json.GetProperty("validationErrors").GetProperty("email")[0].GetString().ShouldBe("invalid");
    }

    [Fact]
    public async Task ResultOfEnvelopeType_NullValue_Returns204InsteadOf500()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/result/null-envelope");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task ResultWithoutValue_ReturnsEnvelopeWithNullData()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/result/no-value");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = response.Json;
        json.GetProperty("success").GetBoolean().ShouldBeTrue();
        json.GetProperty("data").ValueKind.ShouldBe(JsonValueKind.Null);
        json.GetProperty("message").GetString().ShouldBe("Deleted");
    }

    [Fact]
    public async Task ResultMessage_TakesPrecedenceOverResponseContext()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/result/overrides-context");

        response.Json.GetProperty("message").GetString().ShouldBe("from result");
        response.Json.GetProperty("statusCode").GetString().ShouldBe("CONTEXT");
    }

    [Fact]
    public async Task ResultFailure_MapErrorType_UsesConfiguredHttpStatus()
    {
        await using var app = await TestApp.StartAsync(o => o.MapErrorType(Errors.ErrorType.Validation, 422));

        var response = await app.GetAsync($"{Base}/result/validation");

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task ResultSuccess_WrapSuccessResponsesDisabled_ReturnsRawValue()
    {
        await using var app = await TestApp.StartAsync(o => o.WrapSuccessResponses = false);

        var response = await app.GetAsync($"{Base}/result/created");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("id").GetInt32().ShouldBe(9);
    }

    // ----- ProblemDetails format -----

    [Fact]
    public async Task ProblemDetailsFormat_Exception_WritesRfc9457WithExtensions()
    {
        await using var app = await StartProblemDetailsAppAsync();

        var response = await app.GetAsync($"{Base}/timeout", r => r.Headers.Add("X-Correlation-ID", "corr-pd"));

        response.StatusCode.ShouldBe(HttpStatusCode.RequestTimeout);
        response.MediaType.ShouldBe("application/problem+json");
        var json = response.Json;
        json.GetProperty("status").GetInt32().ShouldBe(408);
        json.GetProperty("title").GetString().ShouldBe("The request timed out. Please try again later.");
        json.GetProperty("code").GetString().ShouldBe("TIMEOUT");
        json.GetProperty("requestId").GetString().ShouldNotBeNullOrWhiteSpace();
        json.GetProperty("correlationId").GetString().ShouldBe("corr-pd");
        json.GetProperty("errors")[0].GetString().ShouldBe("upstream");
        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task ProblemDetailsFormat_ApplicationProblem_KeepsTypeInstanceAndExtensions()
    {
        await using var app = await StartProblemDetailsAppAsync();

        var response = await app.GetAsync($"{Base}/typed-problem");

        response.StatusCode.ShouldBe(HttpStatusCode.PaymentRequired);
        response.MediaType.ShouldBe("application/problem+json");
        var json = response.Json;
        json.GetProperty("type").GetString().ShouldBe("https://example.com/probs/out-of-credit");
        json.GetProperty("instance").GetString().ShouldBe("/accounts/12345/orders/7");
        json.GetProperty("balance").GetInt32().ShouldBe(30);
        json.GetProperty("title").GetString().ShouldBe("Your balance is 30, the order costs 50.");
        json.GetProperty("code").GetString().ShouldBe("HTTP_402");
    }

    [Fact]
    public async Task ProblemDetailsFormat_ValidationException_WritesFieldErrors()
    {
        await using var app = await StartProblemDetailsAppAsync();

        var response = await app.GetAsync($"{Base}/validation-fields");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("errors").GetProperty("email")[0].GetString().ShouldBe("required");
        response.Json.GetProperty("code").GetString().ShouldBe("VALIDATION_ERROR");
    }

    [Fact]
    public async Task ProblemDetailsFormat_ValidationExceptionWithMessage_UsesMessageAsTitle()
    {
        await using var app = await StartProblemDetailsAppAsync();

        var response = await app.GetAsync($"{Base}/validation-fields-message");

        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("title").GetString().ShouldBe("Registration failed");
        response.Json.GetProperty("errors").GetProperty("email")[0].GetString().ShouldBe("already taken");
    }

    [Fact]
    public async Task ResultFailure_UnwrappedController_WritesProblemDetailsBody()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/plain-error-paths/result-not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("title").GetString().ShouldBe("User 7 was not found");
        response.Json.GetProperty("type").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task ProblemDetailsFormat_ResultFailure_WritesProblemDetails()
    {
        await using var app = await StartProblemDetailsAppAsync();

        var response = await app.GetAsync($"{Base}/result/not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("title").GetString().ShouldBe("User 7 was not found");
        response.Json.GetProperty("code").GetString().ShouldBe("USER_NOT_FOUND");
    }

    [Fact]
    public async Task ProblemDetailsFormat_ResultFailureWithMetadata_AddsTopLevelMembersWithoutOverriding()
    {
        await using var app = await StartProblemDetailsAppAsync();

        var response = await app.GetAsync($"{Base}/result/not-found-with-metadata");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Json.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("code").GetString().ShouldBe("USER_NOT_FOUND");
        response.Json.GetProperty("title").GetString().ShouldBe("User 9 does not exist");
    }

    [Fact]
    public async Task ObjectResultWithProblemDetailsAndNoStatus_BecomesErrorEnvelopeWithProblemStatus()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/problem-object-without-status");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("message").GetString().ShouldBe("Locked");
    }

    [Fact]
    public async Task ErrorResultWithEnvelopeBody_IsWrittenUnchanged()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/not-found-envelope");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("errors")[0].GetString().ShouldBe("own envelope");
        response.Json.TryGetProperty("metadata", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task ProblemDetailsFormat_ModelValidation_WritesFieldErrors()
    {
        await using var app = await StartProblemDetailsAppAsync();

        var response = await app.PostJsonAsync($"{Base}/sign-up", """{"email":null,"age":0}""");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("errors").TryGetProperty("Email", out _).ShouldBeTrue();
        response.Json.GetProperty("code").GetString().ShouldBe("VALIDATION_ERROR");
    }

    [Fact]
    public async Task ProblemDetailsFormat_CustomizedProblemDetailsService_AppliesCustomization()
    {
        await using var app = await TestApp.StartAsync(
            o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails,
            configureServices: s => s.AddProblemDetails(pd => pd.CustomizeProblemDetails = c => c.ProblemDetails.Extensions["node"] = "eu-1"));

        var response = await app.GetAsync($"{Base}/timeout");

        response.Json.GetProperty("node").GetString().ShouldBe("eu-1");
        response.Json.GetProperty("code").GetString().ShouldBe("TIMEOUT");
    }

    [Fact]
    public async Task ProblemDetailsFormat_ClientAcceptsOnlyHtml_StillWritesProblemDetails()
    {
        await using var app = await TestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        var response = await app.GetAsync($"{Base}/timeout", r => r.Headers.Add("Accept", "text/html"));

        response.StatusCode.ShouldBe(HttpStatusCode.RequestTimeout);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("code").GetString().ShouldBe("TIMEOUT");
    }

    // ----- Obsolete middleware -----

    [Fact]
    public async Task LegacyMiddleware_Exception_StillWritesErrorEnvelope()
    {
        await using var app = await TestApp.StartAsync(errorPipeline: ErrorPipeline.LegacyMiddleware);

        var response = await app.GetAsync($"{Base}/validation-fields");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("validationErrors").GetProperty("email")[0].GetString().ShouldBe("required");
    }

    [Fact]
    public async Task LegacyMiddleware_UnwrappedControllerException_WritesProblemDetailsWithRegistryStatus()
    {
        await using var app = await TestApp.StartAsync(errorPipeline: ErrorPipeline.LegacyMiddleware);

        var response = await app.GetAsync("/plain-error-paths/not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/problem+json");
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("status").GetInt32().ShouldBe(404);
        response.Json.GetProperty("code").GetString().ShouldBe("NOT_FOUND");
    }

    [Fact]
    public async Task LegacyMiddleware_MinimalEndpointWithoutFilter_WritesProblemDetailsWithRegistryStatus()
    {
        await using var app = await TestApp.StartAsync(
            errorPipeline: ErrorPipeline.LegacyMiddleware,
            endpoints: e => e.MapGet("/legacy-unwrapped-throw", UserDto () => throw new Exceptions.NotFoundException("Order", 7)));

        var response = await app.GetAsync("/legacy-unwrapped-throw");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("code").GetString().ShouldBe("NOT_FOUND");
    }

    [Fact]
    public async Task ExceptionHandler_RazorPageWithWrapAllControllers_WritesProblemDetailsWithRegistryStatus()
    {
        // A Razor page endpoint carries a PageActionDescriptor; compiling a .cshtml page is not needed to see the rule.
        await using var app = await TestApp.StartAsync(
            configureOptions: o => o.WrapOnlyApiControllers = false,
            endpoints: e => e.MapGet("/page-throw", UserDto () => throw new Exceptions.NotFoundException("Page", 1))
                .WithMetadata(new Microsoft.AspNetCore.Mvc.RazorPages.PageActionDescriptor()));

        var response = await app.GetAsync("/page-throw");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.MediaType.ShouldBe("application/problem+json");
        response.Has("success").ShouldBeFalse();
        response.Json.GetProperty("code").GetString().ShouldBe("NOT_FOUND");
    }

    [Fact]
    public async Task BlockingTaskResult_AggregateOfNotFound_Returns404Envelope()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/blocking-not-found");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("statusCode").GetString().ShouldBe("NOT_FOUND");
    }

    [Theory]
    [InlineData(ErrorPipeline.ExceptionHandler)]
    [InlineData(ErrorPipeline.LegacyMiddleware)]
    public async Task ControllerException_MvcJsonOptions_ErrorEnvelopeUsesSameNamingAsSuccess(ErrorPipeline pipeline)
    {
        await using var app = await TestApp.StartAsync(
            configureServices: s => s.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(o => o.JsonSerializerOptions.PropertyNamingPolicy = null),
            errorPipeline: pipeline);

        var response = await app.GetAsync($"{Base}/validation-fields");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("Success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("ValidationErrors").GetProperty("email")[0].GetString().ShouldBe("required");
        response.Has("success").ShouldBeFalse();
    }

    [Fact]
    public async Task LegacyMiddleware_HeadersSetBeforeException_AreNotSentWithErrorResponse()
    {
        await using var app = await TestApp.StartAsync(
            errorPipeline: ErrorPipeline.LegacyMiddleware,
            endpoints: e => e.MapGet("/legacy-cached-throw", UserDto (HttpContext context) =>
            {
                context.Response.Headers.CacheControl = "public, max-age=3600";
                context.Response.Headers.ETag = "\"v1\"";
                throw new InvalidOperationException("boom");
            }).WithResponseWrapper());

        var response = await app.GetAsync("/legacy-cached-throw");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Headers.CacheControl?.Public.ShouldNotBe(true);
        response.Headers.ETag.ShouldBeNull();
    }

    // ----- client errors the server raises as BadHttpRequestException -----

    [Fact]
    public async Task BadHttpRequestException_BodyTooLarge_Returns413EnvelopeInsteadOf500()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync($"{Base}/body-too-large");

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("statusCode").GetString().ShouldBe("HTTP_413");
        response.Json.GetProperty("message").GetString().ShouldBe(Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(413));
        response.Body.ShouldNotContain("max request body size");
    }

    [Fact]
    public async Task BadHttpRequestException_UnwrappedEndpoint_ReturnsProblemDetailsWithItsStatus()
    {
        await using var app = await TestApp.StartAsync(endpoints: e => e.MapGet(
            "/plain-bad-request",
            string () => throw new BadHttpRequestException("Required parameter \"int id\" was not provided.")));

        var response = await app.GetAsync("/plain-bad-request");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.MediaType.ShouldBe("application/problem+json");
        response.Json.GetProperty("code").GetString().ShouldBe("BAD_REQUEST");
        response.Body.ShouldNotContain("int id");
    }

    [Fact]
    public async Task MinimalApi_MalformedJsonBodyWithThrowOnBadRequest_ReturnsBadRequestEnvelope()
    {
        await using var app = await TestApp.StartAsync(
            configureServices: s => s.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o => o.ThrowOnBadRequest = true),
            endpoints: e => e.MapPost("/minimal-sign-up", (SignUpRequest request) => request).WithResponseWrapper());

        var response = await app.PostJsonAsync("/minimal-sign-up", "{bad");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Json.GetProperty("success").GetBoolean().ShouldBeFalse();
        response.Json.GetProperty("statusCode").GetString().ShouldBe("BAD_REQUEST");
    }

    [Theory]
    [InlineData("/result/not-found")]
    [InlineData("/not-found-empty")]
    [InlineData("/timeout")]
    public async Task ProblemDetailsFormat_MvcResultFailureHadCharsetUnlikeExceptionPath_SendsSameContentType(string path)
    {
        await using var app = await StartProblemDetailsAppAsync();

        var response = await app.GetAsync(Base + path);

        response.ContentType.ShouldBe("application/problem+json");
    }

    [Theory]
    [InlineData("/result/not-found", 404)]
    [InlineData("/timeout", 408)]
    public async Task ProblemDetailsFormat_AcceptXml_WritesTheSameJsonProblemAsForJsonClients(string path, int status)
    {
        await using var app = await StartProblemDetailsAppAsync();

        var response = await app.GetAsync(Base + path, r => r.Headers.Add("Accept", "application/xml"));

        ((int)response.StatusCode).ShouldBe(status);
        response.ContentType.ShouldBe("application/problem+json");
        var json = response.Json;
        json.GetProperty("type").GetString().ShouldStartWith("https://tools.ietf.org/html/rfc9110#section-15.5.");
        json.GetProperty("status").GetInt32().ShouldBe(status);
        json.GetProperty("traceId").GetString().ShouldNotBeNullOrEmpty();
        json.GetProperty("code").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task ProblemDetailsFormat_AcceptXml_AppliesCustomizeProblemDetails()
    {
        await using var app = await TestApp.StartAsync(
            o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails,
            configureServices: s => s.AddProblemDetails(p => p.CustomizeProblemDetails = c => c.ProblemDetails.Extensions["app"] = "custom"));

        var response = await app.GetAsync($"{Base}/timeout", r => r.Headers.Add("Accept", "application/xml"));

        response.Json.GetProperty("app").GetString().ShouldBe("custom");
    }

    private static Task<TestApp> StartProblemDetailsAppAsync() =>
        TestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);
}
