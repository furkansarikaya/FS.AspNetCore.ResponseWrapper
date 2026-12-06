using FluentValidation;
using FluentValidation.Results;
using FS.AspNetCore.ResponseWrapper.FluentValidation;
using ResponseWrapperValidationException = FS.AspNetCore.ResponseWrapper.Exceptions.ValidationException;

namespace FS.AspNetCore.ResponseWrapper.FluentValidation.Tests;

public sealed class FluentValidationExtensionsTests
{
    private sealed record SignUp(string Email, string Name);

    private sealed class SignUpValidator : AbstractValidator<SignUp>
    {
        public SignUpValidator()
        {
            RuleFor(x => x.Email).NotEmpty().WithMessage("Email is required").EmailAddress().WithMessage("Email is invalid");
            RuleFor(x => x.Name).MaximumLength(3).WithMessage("Name is too long");
        }
    }

    [Fact]
    public void ToValidationException_Failures_GroupsMessagesByProperty()
    {
        ValidationFailure[] failures =
        [
            new("Email", "required"),
            new("Email", "invalid"),
            new("Name", "too long"),
        ];

        var exception = failures.ToValidationException();

        exception.Errors["Email"].ShouldBe(["required", "invalid"]);
        exception.Errors["Name"].ShouldBe(["too long"]);
        exception.Code.ShouldBe("VALIDATION_ERROR");
    }

    [Fact]
    public void ToValidationException_ValidatorResult_CarriesEveryFailure()
    {
        var result = new SignUpValidator().Validate(new SignUp("", "Grace"));

        var exception = result.ToValidationException();

        exception.Errors.Keys.ShouldBe(["Email", "Name"], ignoreOrder: true);
        exception.Errors["Name"].ShouldBe(["Name is too long"]);
    }

    [Fact]
    public void ThrowIfInvalid_InvalidResult_ThrowsResponseWrapperValidationException()
    {
        var result = new SignUpValidator().Validate(new SignUp("", "Ada"));

        var exception = Should.Throw<ResponseWrapperValidationException>(result.ThrowIfInvalid);

        exception.Errors["Email"].ShouldContain("Email is required");
    }

    [Fact]
    public void ThrowIfInvalid_ValidResult_DoesNotThrow()
    {
        var result = new SignUpValidator().Validate(new SignUp("ada@example.com", "Ada"));

        Should.NotThrow(result.ThrowIfInvalid);
    }

    [Fact]
    public void ToValidationException_FailureWithoutPropertyName_GroupsUnderEmptyKey()
    {
        ValidationFailure[] failures = [new() { ErrorMessage = "Account is locked" }, new("Email", "required")];

        var exception = failures.ToValidationException();

        exception.Errors[""].ShouldBe(["Account is locked"]);
        exception.Errors["Email"].ShouldBe(["required"]);
    }

    [Fact]
    public void ToValidationException_NullFailures_Throws()
    {
        Should.Throw<ArgumentNullException>(() => ((IEnumerable<ValidationFailure>)null!).ToValidationException());
    }
}
