using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using ResponseWrapperTimeoutException = FS.AspNetCore.ResponseWrapper.Exceptions.TimeoutException;

namespace FS.AspNetCore.ResponseWrapper.Tests.Errors;

public sealed class ErrorRegistryTests
{
    private class BaseDomainException(string message) : Exception(message);

    private sealed class DerivedDomainException(string message) : BaseDomainException(message);

    private sealed class SecretException(string message) : Exception(message);

    private static ErrorRegistry Create(Action<ResponseWrapperOptions>? configure = null, ErrorMessageConfiguration? messages = null)
    {
        var options = new ResponseWrapperOptions();
        configure?.Invoke(options);
        return new ErrorRegistry(Options.Create(options), messages ?? new ErrorMessageConfiguration());
    }

    public static TheoryData<Exception, int, string> BuiltIns => new()
    {
        { new ValidationException("x"), 400, "VALIDATION_ERROR" },
        { new NotFoundException("x"), 404, "NOT_FOUND" },
        { new ConflictException("x"), 409, "CONFLICT" },
        { new UnauthorizedException("x"), 401, "UNAUTHORIZED" },
        { new ForbiddenAccessException("x"), 403, "FORBIDDEN" },
        { new BadRequestException("x"), 400, "BAD_REQUEST" },
        { new BusinessException("x"), 400, "BUSINESS_RULE_VIOLATION" },
        { new ResponseWrapperTimeoutException("x"), 408, "TIMEOUT" },
        { new TooManyRequestsException("x"), 429, "TOO_MANY_REQUESTS" },
        { new ServiceUnavailableException("x"), 503, "SERVICE_UNAVAILABLE" },
        { new CustomHttpStatusException("x", 418), 418, "HTTP_418" },
        { new UnauthorizedAccessException("x"), 401, "UNAUTHORIZED" },
        { new ArgumentException("x"), 500, "INVALID_ARGUMENT" },
        { new InvalidOperationException("x"), 500, "INVALID_OPERATION" },
        { new NotSupportedException("x"), 500, "NOT_SUPPORTED" },
        { new System.TimeoutException("x"), 500, "TIMEOUT" },
        { new ApplicationException("x"), 500, "APPLICATION_ERROR" },
        { new SecretException("x"), 500, "INTERNAL_ERROR" },
    };

    [Theory]
    [MemberData(nameof(BuiltIns))]
    public void Describe_BuiltInException_MapsStatusAndCode(Exception exception, int status, string code)
    {
        var registry = Create();

        var error = registry.Describe(exception);

        error.HttpStatus.ShouldBe(status);
        error.Code.ShouldBe(code);
    }

    [Fact]
    public void Describe_AggregateWithSingleNestedInner_MapsLikeInnerException()
    {
        var registry = Create();
        var exception = new AggregateException(new AggregateException(new NotFoundException("User", 5)));

        var error = registry.Describe(exception);

        error.HttpStatus.ShouldBe(404);
        error.Code.ShouldBe("NOT_FOUND");
        error.Errors.ShouldBe([new NotFoundException("User", 5).Message]);
        error.ErrorType.ShouldBe(typeof(NotFoundException).FullName);
    }

    [Fact]
    public void Describe_AggregateWithSeveralInners_Returns500()
    {
        var registry = Create();
        var exception = new AggregateException(new NotFoundException("a"), new ConflictException("b"));

        var error = registry.Describe(exception);

        error.HttpStatus.ShouldBe(500);
        error.Code.ShouldBe("INTERNAL_ERROR");
    }

    [Fact]
    public void Describe_ArgumentNullException_UsesArgumentExceptionMapping()
    {
        var registry = Create();

        var error = registry.Describe(new ArgumentNullException("p"));

        error.Code.ShouldBe("INVALID_ARGUMENT");
    }

    [Theory]
    [InlineData(413, 413, "HTTP_413")]
    [InlineData(408, 408, "TIMEOUT")]
    [InlineData(400, 400, "BAD_REQUEST")]
    [InlineData(500, 400, "BAD_REQUEST")]
    public void Describe_BadHttpRequestException_UsesItsClientErrorStatus(int thrownStatus, int status, string code)
    {
        var registry = Create();

        var error = registry.Describe(new BadHttpRequestException("Request body too large: 100 bytes", thrownStatus));

        error.HttpStatus.ShouldBe(status);
        error.Code.ShouldBe(code);
        error.Errors.ShouldNotContain("Request body too large: 100 bytes");
    }

    [Fact]
    public void Describe_UnmappedException_DoesNotExposeMessage()
    {
        var registry = Create();

        var error = registry.Describe(new SecretException("password=hunter2"));

        error.Message.ShouldBe("An unexpected error occurred");
        error.Errors.ShouldNotContain("password=hunter2");
    }

    [Fact]
    public void Describe_SystemUnauthorizedAccess_DoesNotExposeMessage()
    {
        var registry = Create();

        var error = registry.Describe(new UnauthorizedAccessException("/etc/shadow"));

        error.Message.ShouldBe("Authentication required");
        string.Join(' ', error.Errors).ShouldNotContain("/etc/shadow");
    }

    [Fact]
    public void Describe_DerivedAndBaseMapped_MostDerivedWins()
    {
        var registry = Create(o => o
            .MapException<BaseDomainException>(422, "BASE")
            .MapException<DerivedDomainException>(409, "DERIVED"));

        var error = registry.Describe(new DerivedDomainException("x"));

        error.HttpStatus.ShouldBe(409);
        error.Code.ShouldBe("DERIVED");
    }

    [Fact]
    public void Describe_OnlyBaseMapped_UsesBaseMapping()
    {
        var registry = Create(o => o.MapException<BaseDomainException>(422, "BASE"));

        var error = registry.Describe(new DerivedDomainException("x"));

        error.HttpStatus.ShouldBe(422);
    }

    [Fact]
    public void Describe_SameTypeMappedTwice_LastRegistrationWins()
    {
        var registry = Create(o => o
            .MapException<BaseDomainException>(422, "FIRST")
            .MapException<BaseDomainException>(409, "SECOND"));

        var error = registry.Describe(new BaseDomainException("x"));

        error.Code.ShouldBe("SECOND");
    }

    [Fact]
    public void Describe_BuiltInOverridden_UsesUserMapping()
    {
        var registry = Create(o => o.MapException<NotFoundException>(410, "GONE"));

        var error = registry.Describe(new NotFoundException("x", "X"));

        error.HttpStatus.ShouldBe(410);
    }

    [Fact]
    public void Describe_ApplicationExceptionBaseCode_WinsOverMappingCode()
    {
        var registry = Create(o => o.MapException<BusinessException>(422, "MAPPED"));

        var error = registry.Describe(new BusinessException("x", "OWN_CODE"));

        error.Code.ShouldBe("OWN_CODE");
    }

    [Fact]
    public void Describe_ErrorCodeInExceptionData_IsUsed()
    {
        var registry = Create();
        var exception = new InvalidOperationException("x");
        exception.Data["ErrorCode"] = "FROM_DATA";

        var error = registry.Describe(exception);

        error.Code.ShouldBe("FROM_DATA");
    }

    [Fact]
    public void Describe_ExposeMessageOn500Mapping_Returns400WithMessage()
    {
        var registry = Create();
        var exception = new SecretException("visible");
        exception.Data["ExposeMessage"] = true;

        var error = registry.Describe(exception);

        error.HttpStatus.ShouldBe(400);
        error.Message.ShouldBe("visible");
    }

    [Fact]
    public void Describe_ExposeMessageNotTrue_IsIgnored()
    {
        var registry = Create();
        var exception = new SecretException("hidden");
        exception.Data["ExposeMessage"] = "true";

        var error = registry.Describe(exception);

        error.HttpStatus.ShouldBe(500);
        error.Message.ShouldNotBe("hidden");
    }

    [Fact]
    public void Describe_CustomHttpStatusException_UsesItsOwnStatusAndMessage()
    {
        var registry = Create();

        var error = registry.Describe(new CustomHttpStatusException("Gone for good", 410, "RESOURCE_GONE"));

        error.HttpStatus.ShouldBe(410);
        error.Message.ShouldBe("Gone for good");
        error.Code.ShouldBe("RESOURCE_GONE");
    }

    [Fact]
    public void Describe_ValidationExceptionWithFields_ReturnsFieldsAndFlatList()
    {
        var registry = Create();
        var fields = new Dictionary<string, string[]> { ["a"] = ["1", "2"], ["b"] = ["3"] };

        var error = registry.Describe(new ValidationException(fields));

        error.ValidationErrors.ShouldBeSameAs(fields);
        error.Errors.ShouldBe(["1", "2", "3"]);
    }

    [Fact]
    public void Describe_MapExceptionWithValidationErrors_UsesValidationMessage()
    {
        var registry = Create(o => o.MapException<BaseDomainException>(
            400,
            validationErrors: ex => new Dictionary<string, string[]> { ["field"] = [ex.Message] }));

        var error = registry.Describe(new BaseDomainException("bad"));

        error.Message.ShouldBe("Validation errors occurred");
        error.ValidationErrors!["field"].ShouldBe(["bad"]);
        error.Errors.ShouldBe(["bad"]);
    }

    [Fact]
    public void Describe_MapExceptionWithEmptyValidationErrors_OmitsFieldErrorsAndKeepsValidationMessage()
    {
        var registry = Create(o => o.MapException<BaseDomainException>(
            400,
            validationErrors: _ => new Dictionary<string, string[]>()));

        var error = registry.Describe(new BaseDomainException("bad"));

        error.ValidationErrors.ShouldBeNull();
        error.Message.ShouldBe("Validation errors occurred");
        error.Errors.ShouldBe(["Validation errors occurred"]);
    }

    [Fact]
    public void Describe_ConfiguredMessages_AreUsedForStatus()
    {
        var registry = Create(messages: new ErrorMessageConfiguration { ConflictErrorMessage = "Çakışma" });

        var error = registry.Describe(new ConflictException("Email already taken"));

        error.Message.ShouldBe("Çakışma");
        error.Errors.ShouldBe(["Email already taken"]);
    }

    [Fact]
    public void Resolve_DerivedTypeResolvedTwice_ReturnsBaseMappingInstanceBothTimes()
    {
        var registry = Create(o => o.MapException<BaseDomainException>(422));
        var expected = registry.Resolve(typeof(BaseDomainException));

        var first = registry.Resolve(typeof(DerivedDomainException));
        var second = registry.Resolve(typeof(DerivedDomainException));

        first.ShouldBeSameAs(expected);
        second.ShouldBeSameAs(expected);
    }

    [Fact]
    public void Describe_ErrorNotFound_UsesTypeTableAndOwnMessage()
    {
        var registry = Create();

        var error = registry.Describe(Error.NotFound("User 7 missing"));

        error.HttpStatus.ShouldBe(404);
        error.Code.ShouldBe("NOT_FOUND");
        error.Message.ShouldBe("User 7 missing");
        error.Errors.ShouldBe(["User 7 missing"]);
    }

    [Fact]
    public void Describe_ErrorFailure_Returns500WithFailureCode()
    {
        var registry = Create();

        var error = registry.Describe(Error.Failure("could not charge"));

        error.HttpStatus.ShouldBe(500);
        error.Code.ShouldBe("INTERNAL_ERROR");
    }

    [Fact]
    public void Describe_ErrorWithExplicitHttpStatus_UsesIt()
    {
        var registry = Create();

        var error = registry.Describe(Error.Custom(410, "gone"));

        error.HttpStatus.ShouldBe(410);
        error.Code.ShouldBe("HTTP_410");
    }

    [Fact]
    public void Describe_ErrorTypeRemapped_UsesConfiguredStatusAndCode()
    {
        var registry = Create(o => o.MapErrorType(ErrorType.Validation, 422, "UNPROCESSABLE"));

        var error = registry.Describe(Error.Validation("bad"));

        error.HttpStatus.ShouldBe(422);
        error.Code.ShouldBe("UNPROCESSABLE");
    }

    [Fact]
    public void Describe_ValidationErrorWithoutMessage_UsesConfiguredValidationMessage()
    {
        var registry = Create(messages: new ErrorMessageConfiguration { ValidationErrorMessage = "Geçersiz" });

        var error = registry.Describe(Error.Validation(new Dictionary<string, string[]> { ["x"] = ["y"] }));

        error.Message.ShouldBe("Geçersiz");
        error.Errors.ShouldBe(["y"]);
    }

    [Theory]
    [InlineData(404, "NOT_FOUND", "Resource not found")]
    [InlineData(401, "UNAUTHORIZED", "Authentication required")]
    [InlineData(403, "FORBIDDEN", "Access forbidden")]
    [InlineData(409, "CONFLICT", "The request conflicts with the current state of the resource")]
    [InlineData(429, "TOO_MANY_REQUESTS", "Too many requests. Please slow down and try again later.")]
    [InlineData(503, "SERVICE_UNAVAILABLE", "Service temporarily unavailable. Please try again later.")]
    [InlineData(500, "INTERNAL_ERROR", "An unexpected error occurred")]
    [InlineData(400, "BAD_REQUEST", "Bad Request")]
    [InlineData(418, "HTTP_418", "I'm a teapot")]
    public void DescribeStatus_NoMessage_UsesConfiguredMessageAndDefaultCode(int status, string code, string message)
    {
        var registry = Create();

        var error = registry.DescribeStatus(status, message: null, validationErrors: null);

        error.Code.ShouldBe(code);
        error.Message.ShouldBe(message);
    }

    [Theory]
    [InlineData(199)]
    [InlineData(399)]
    [InlineData(600)]
    public void MapException_InvalidStatus_Throws(int status)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new ResponseWrapperOptions().MapException<SecretException>(status));
    }

    // ----- Telemetry error types -----

    [Fact]
    public void Describe_MappedDerivedException_ErrorTypeIsThrownTypeAndMetricTypeIsRegisteredType()
    {
        var registry = Create(o => o.MapException<BaseDomainException>(422));

        var error = registry.Describe(new DerivedDomainException("x"));

        error.ErrorType.ShouldBe(typeof(DerivedDomainException).FullName);
        error.MetricErrorType.ShouldBe(typeof(BaseDomainException).FullName);
    }

    [Fact]
    public void Describe_UnmappedException_MetricTypeIsOther()
    {
        var registry = Create();

        var error = registry.Describe(new SecretException("x"));

        error.ErrorType.ShouldBe(typeof(SecretException).FullName);
        error.MetricErrorType.ShouldBe("_OTHER");
    }

    [Fact]
    public void Describe_ExposedMessageException_KeepsTelemetryTypes()
    {
        var registry = Create();
        var exception = new InvalidOperationException("shown");
        exception.Data["ExposeMessage"] = true;

        var error = registry.Describe(exception);

        error.ErrorType.ShouldBe(typeof(InvalidOperationException).FullName);
        error.MetricErrorType.ShouldBe(typeof(InvalidOperationException).FullName);
    }

    [Fact]
    public void Describe_Error_TelemetryTypesAreErrorTypeName()
    {
        var registry = Create();

        var error = registry.Describe(Error.Conflict("taken"));

        error.ErrorType.ShouldBe("Conflict");
        error.MetricErrorType.ShouldBe("Conflict");
    }

    [Fact]
    public void DescribeStatus_TelemetryTypesAreStatusCode()
    {
        var registry = Create();

        var error = registry.DescribeStatus(404, message: null, validationErrors: null);

        error.ErrorType.ShouldBe("404");
        error.MetricErrorType.ShouldBe("404");
    }

    // ----- Error result bodies -----

    [Fact]
    public void DescribeResult_ValidationProblem_UsesFieldErrorsAndConfiguredMessage()
    {
        var registry = Create();
        var problem = new HttpValidationProblemDetails(new Dictionary<string, string[]> { ["email"] = ["required"] });

        var error = registry.DescribeResult(400, problem, out var data);

        error.Code.ShouldBe("VALIDATION_ERROR");
        error.Message.ShouldBe("Validation errors occurred");
        error.ValidationErrors!["email"].ShouldBe(["required"]);
        data.ShouldBeNull();
    }

    [Fact]
    public void DescribeResult_ValidationProblemWithoutErrors_HasNoFieldErrors()
    {
        var registry = Create();

        var error = registry.DescribeResult(400, new ValidationProblemDetails(), out _);

        error.ValidationErrors.ShouldBeNull();
        error.Code.ShouldBe("BAD_REQUEST");
    }

    [Fact]
    public void DescribeResult_ProblemWithDetail_UsesDetail()
    {
        var registry = Create();

        var error = registry.DescribeResult(409, new ProblemDetails { Title = "Conflict", Detail = "Order locked" }, out _);

        error.Message.ShouldBe("Order locked");
    }

    [Fact]
    public void DescribeResult_ProblemWithTitleOnly_UsesTitle()
    {
        var registry = Create();

        var error = registry.DescribeResult(423, new ProblemDetails { Title = "Locked" }, out _);

        error.Message.ShouldBe("Locked");
    }

    [Fact]
    public void DescribeResult_StringBody_UsesItAsMessage()
    {
        var registry = Create();

        var error = registry.DescribeResult(400, "Quota exceeded", out var data);

        error.Message.ShouldBe("Quota exceeded");
        data.ShouldBeNull();
    }

    [Fact]
    public void DescribeResult_ObjectBody_KeepsItAsData()
    {
        var registry = Create();
        var body = new { reason = "quota" };

        var error = registry.DescribeResult(400, body, out var data);

        data.ShouldBeSameAs(body);
        error.Code.ShouldBe("BAD_REQUEST");
    }

    [Fact]
    public void DescribeResult_NoBody_UsesConfiguredMessage()
    {
        var registry = Create();

        var error = registry.DescribeResult(404, null, out var data);

        error.Message.ShouldBe("Resource not found");
        data.ShouldBeNull();
    }
}
