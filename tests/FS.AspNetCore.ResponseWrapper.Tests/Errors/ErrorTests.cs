using FS.AspNetCore.ResponseWrapper.Errors;

namespace FS.AspNetCore.ResponseWrapper.Tests.Errors;

public sealed class ErrorTests
{
    public static TheoryData<Func<Error>, ErrorType> Factories => new()
    {
        { () => Error.NotFound("m"), ErrorType.NotFound },
        { () => Error.Validation("m"), ErrorType.Validation },
        { () => Error.BadRequest("m"), ErrorType.BadRequest },
        { () => Error.Conflict("m"), ErrorType.Conflict },
        { () => Error.Unauthorized("m"), ErrorType.Unauthorized },
        { () => Error.Forbidden("m"), ErrorType.Forbidden },
        { () => Error.TooManyRequests("m"), ErrorType.TooManyRequests },
        { () => Error.Timeout("m"), ErrorType.Timeout },
        { () => Error.Unavailable("m"), ErrorType.Unavailable },
        { () => Error.Failure("m"), ErrorType.Failure },
    };

    [Theory]
    [MemberData(nameof(Factories))]
    public void Factory_SetsTypeAndMessage(Func<Error> create, ErrorType type)
    {
        var error = create();

        error.Type.ShouldBe(type);
        error.Message.ShouldBe("m");
        error.HttpStatus.ShouldBeNull();
    }

    [Fact]
    public void NotFound_WithCode_SetsCode()
    {
        var error = Error.NotFound("missing", "USER_NOT_FOUND");

        error.Code.ShouldBe("USER_NOT_FOUND");
    }

    [Fact]
    public void Validation_WithFields_KeepsFieldsAndLeavesMessageForConfiguration()
    {
        var fields = new Dictionary<string, string[]> { ["email"] = ["invalid"] };

        var error = Error.Validation(fields);

        error.Type.ShouldBe(ErrorType.Validation);
        error.ValidationErrors.ShouldBeSameAs(fields);
        error.Message.ShouldBeNull();
    }

    [Fact]
    public void Validation_NullFields_Throws()
    {
        Should.Throw<ArgumentNullException>(() => Error.Validation((IReadOnlyDictionary<string, string[]>)null!));
    }

    [Fact]
    public void Custom_SetsExplicitHttpStatus()
    {
        var error = Error.Custom(410, "gone", "GONE");

        error.HttpStatus.ShouldBe(410);
        error.Code.ShouldBe("GONE");
        error.Message.ShouldBe("gone");
    }

    [Theory]
    [InlineData(200)]
    [InlineData(399)]
    [InlineData(600)]
    public void Custom_NonErrorStatus_Throws(int status)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Error.Custom(status, "x"));
    }

    [Fact]
    public void Factory_NullMessage_Throws()
    {
        Should.Throw<ArgumentNullException>(() => Error.NotFound(null!));
    }
}
