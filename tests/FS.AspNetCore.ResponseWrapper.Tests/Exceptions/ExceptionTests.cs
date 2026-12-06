using FS.AspNetCore.ResponseWrapper.Exceptions;

namespace FS.AspNetCore.ResponseWrapper.Tests.Exceptions;

public sealed class ExceptionTests
{
    public static TheoryData<ApplicationExceptionBase, string> DefaultCodes => new()
    {
        { new NotFoundException("x"), "NOT_FOUND" },
        { new ValidationException("x"), "VALIDATION_ERROR" },
        { new ConflictException("x"), "CONFLICT" },
        { new UnauthorizedException("x"), "UNAUTHORIZED" },
        { new ForbiddenAccessException("x"), "FORBIDDEN" },
        { new BadRequestException("x"), "BAD_REQUEST" },
        { new FS.AspNetCore.ResponseWrapper.Exceptions.TimeoutException("x"), "TIMEOUT" },
        { new TooManyRequestsException("x"), "TOO_MANY_REQUESTS" },
        { new ServiceUnavailableException("x"), "SERVICE_UNAVAILABLE" },
        { new CustomHttpStatusException("x", 418), "HTTP_418" },
    };

    [Theory]
    [MemberData(nameof(DefaultCodes))]
    public void Constructor_MessageOnly_AssignsDefaultCode(ApplicationExceptionBase exception, string expectedCode)
    {
        exception.Code.ShouldBe(expectedCode);
        exception.Message.ShouldBe("x");
    }

    [Fact]
    public void NotFoundException_NameAndKey_FormatsMessage()
    {
        var exception = new NotFoundException("User", 42);

        exception.Message.ShouldBe("User (42) was not found.");
        exception.Code.ShouldBe("NOT_FOUND");
    }

    [Fact]
    public void Constructor_WithCode_OverridesDefaultCode()
    {
        var exception = new NotFoundException("Archived", "RESOURCE_ARCHIVED");

        exception.Code.ShouldBe("RESOURCE_ARCHIVED");
    }

    [Fact]
    public void Constructor_WithInnerException_KeepsInnerException()
    {
        var inner = new InvalidOperationException("inner");

        var exception = new ConflictException("outer", "CODE", inner);

        exception.InnerException.ShouldBeSameAs(inner);
    }

    [Fact]
    public void ValidationException_FromFailures_GroupsByProperty()
    {
        var exception = new ValidationException(
        [
            new KeyValuePair<string, string>("Email", "required"),
            new KeyValuePair<string, string>("Email", "invalid"),
            new KeyValuePair<string, string>("Name", "too long"),
        ]);

        exception.Errors["Email"].ShouldBe(["required", "invalid"]);
        exception.Errors["Name"].ShouldBe(["too long"]);
        exception.Code.ShouldBe("VALIDATION_ERROR");
    }

    [Fact]
    public void ValidationException_FailureWithNullPropertyName_GroupsUnderEmptyKey()
    {
        var exception = new ValidationException([new KeyValuePair<string, string>(null!, "Account is locked")]);

        exception.Errors[""].ShouldBe(["Account is locked"]);
    }

    [Fact]
    public void ValidationException_FromDictionary_KeepsErrorsAndCustomMessage()
    {
        var errors = new Dictionary<string, string[]> { ["Email"] = ["required"] };

        var exception = new ValidationException(errors, "Check the form");

        exception.Errors.ShouldBeSameAs(errors);
        exception.Message.ShouldBe("Check the form");
        exception.Code.ShouldBe("VALIDATION_ERROR");
    }

    [Fact]
    public void ValidationException_FromDictionaryWithoutMessage_UsesDefaultMessage()
    {
        var exception = new ValidationException(new Dictionary<string, string[]>());

        exception.Message.ShouldBe("One or more validation errors occurred.");
    }

    [Fact]
    public void CustomHttpStatusException_KeepsStatusCodeAndCode()
    {
        var exception = new CustomHttpStatusException("gone", 410, "RESOURCE_GONE");

        exception.HttpStatusCode.ShouldBe(410);
        exception.Code.ShouldBe("RESOURCE_GONE");
    }

    [Theory]
    [InlineData(200)]
    [InlineData(399)]
    [InlineData(600)]
    public void CustomHttpStatusException_StatusOutsideErrorRange_Throws(int status)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new CustomHttpStatusException("x", status));
        Should.Throw<ArgumentOutOfRangeException>(() => new CustomHttpStatusException("x", status, "CODE"));
        Should.Throw<ArgumentOutOfRangeException>(() => new CustomHttpStatusException("x", status, "CODE", new InvalidOperationException()));
    }

    [Theory]
    [InlineData(400)]
    [InlineData(599)]
    public void CustomHttpStatusException_StatusAtErrorRangeBounds_IsAccepted(int status)
    {
        var exception = new CustomHttpStatusException("x", status);

        exception.HttpStatusCode.ShouldBe(status);
    }

    [Fact]
    public void BusinessException_WithCode_KeepsCode()
    {
        var exception = new BusinessException("funds", "INSUFFICIENT_FUNDS");

        exception.Code.ShouldBe("INSUFFICIENT_FUNDS");
    }

    private static readonly InvalidOperationException Inner = new("inner");

    public static TheoryData<ApplicationExceptionBase, string> CodeConstructors => new()
    {
        { new BadRequestException("x", "C"), "C" },
        { new ConflictException("x", "C"), "C" },
        { new ForbiddenAccessException("x", "C"), "C" },
        { new NotFoundException("x", "C"), "C" },
        { new ServiceUnavailableException("x", "C"), "C" },
        { new FS.AspNetCore.ResponseWrapper.Exceptions.TimeoutException("x", "C"), "C" },
        { new TooManyRequestsException("x", "C"), "C" },
        { new UnauthorizedException("x", "C"), "C" },
        { new ValidationException("x", "C"), "C" },
    };

    public static TheoryData<ApplicationExceptionBase, string?> InnerExceptionConstructors => new()
    {
        { new BadRequestException("x", "C", Inner), "C" },
        { new BusinessException("x", Inner), null },
        { new BusinessException("x", "C", Inner), "C" },
        { new ConflictException("x", "C", Inner), "C" },
        { new CustomHttpStatusException("x", 418, "C", Inner), "C" },
        { new ForbiddenAccessException("x", "C", Inner), "C" },
        { new NotFoundException("x", "C", Inner), "C" },
        { new ServiceUnavailableException("x", "C", Inner), "C" },
        { new FS.AspNetCore.ResponseWrapper.Exceptions.TimeoutException("x", "C", Inner), "C" },
        { new TooManyRequestsException("x", "C", Inner), "C" },
        { new UnauthorizedException("x", "C", Inner), "C" },
    };

    [Theory]
    [MemberData(nameof(CodeConstructors))]
    public void Constructor_MessageAndCode_AssignsBoth(ApplicationExceptionBase exception, string expectedCode)
    {
        exception.Message.ShouldBe("x");
        exception.Code.ShouldBe(expectedCode);
    }

    [Theory]
    [MemberData(nameof(InnerExceptionConstructors))]
    public void Constructor_WithInnerException_KeepsInnerExceptionAndCode(ApplicationExceptionBase exception, string? expectedCode)
    {
        exception.InnerException.ShouldBeSameAs(Inner);
        exception.Message.ShouldBe("x");
        exception.Code.ShouldBe(expectedCode);
    }

    [Fact]
    public void NotFoundException_NameKeyAndInnerException_FormatsMessageAndKeepsInner()
    {
        var exception = new NotFoundException("User", 42, Inner);

        exception.Message.ShouldBe("User (42) was not found.");
        exception.InnerException.ShouldBeSameAs(Inner);
    }

    [Theory]
    [InlineData(399)]
    [InlineData(600)]
    public void CustomHttpStatusException_WithInnerExceptionAndNonErrorStatus_Throws(int status)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new CustomHttpStatusException("x", status, "C", Inner));
    }
}
