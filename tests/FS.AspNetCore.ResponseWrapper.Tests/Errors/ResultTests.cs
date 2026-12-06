using FS.AspNetCore.ResponseWrapper.Errors;

namespace FS.AspNetCore.ResponseWrapper.Tests.Errors;

public sealed class ResultTests
{
    [Fact]
    public void ImplicitConversion_FromValue_CreatesSuccess()
    {
        Result<int> result = 5;

        result.IsSuccess.ShouldBeTrue();
        result.IsFailure.ShouldBeFalse();
        result.Value.ShouldBe(5);
    }

    [Fact]
    public void ImplicitConversion_FromError_CreatesFailure()
    {
        var error = Error.NotFound("missing");

        Result<int> result = error;

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBeSameAs(error);
    }

    [Fact]
    public void ImplicitConversion_NonGenericFromError_CreatesFailure()
    {
        Result result = Error.Conflict("taken");

        result.IsFailure.ShouldBeTrue();
        result.Error.Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public void Value_OnFailure_Throws()
    {
        Result<int> result = Error.Failure("boom");

        Should.Throw<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void Error_OnSuccess_Throws()
    {
        var result = Result<int>.Success(1);

        Should.Throw<InvalidOperationException>(() => result.Error);
    }

    [Fact]
    public void Error_OnNonGenericSuccess_Throws()
    {
        var result = Result.Success();

        Should.Throw<InvalidOperationException>(() => result.Error);
    }

    [Fact]
    public void Failure_NullError_Throws()
    {
        Should.Throw<ArgumentNullException>(() => Result<int>.Failure(null!));
    }

    [Fact]
    public void Success_NullReferenceValue_IsAllowed()
    {
        var result = Result<string?>.Success(null);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeNull();
    }

    [Fact]
    public void WithMessage_ReturnsNewInstanceAndLeavesOriginalUnchanged()
    {
        var original = Result<int>.Success(1);

        var updated = original.WithMessage("done");

        updated.ShouldNotBeSameAs(original);
        updated.Message.ShouldBe("done");
        original.Message.ShouldBeNull();
    }

    [Fact]
    public void WithStatusCode_SetsEnvelopeCode()
    {
        var result = Result<int>.Success(1).WithStatusCode("OK_CODE");

        result.StatusCode.ShouldBe("OK_CODE");
    }

    [Fact]
    public void WithMetadata_AccumulatesKeysWithoutChangingOriginal()
    {
        var first = Result<int>.Success(1).WithMetadata("a", 1);

        var second = first.WithMetadata("b", "two");

        second.Metadata.Keys.ShouldBe(["a", "b"], ignoreOrder: true);
        first.Metadata.Keys.ShouldBe(["a"]);
    }

    [Fact]
    public void WithMetadata_SameKey_LastValueWins()
    {
        var result = Result<int>.Success(1).WithMetadata("a", 1).WithMetadata("a", 2);

        result.Metadata["a"].ShouldBe(2);
    }

    [Fact]
    public void Metadata_NothingSet_IsEmpty()
    {
        var result = Result<int>.Success(1);

        result.Metadata.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(299)]
    public void WithHttpStatus_SuccessStatus_IsSet(int status)
    {
        var result = Result<int>.Success(1).WithHttpStatus(status);

        result.HttpStatus.ShouldBe(status);
    }

    [Theory]
    [InlineData(199)]
    [InlineData(300)]
    [InlineData(404)]
    public void WithHttpStatus_NonSuccessStatus_Throws(int status)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Result<int>.Success(1).WithHttpStatus(status));
    }

    [Fact]
    public void WithHttpStatus_OnFailure_Throws()
    {
        Result<int> result = Error.NotFound("missing");

        Should.Throw<InvalidOperationException>(() => result.WithHttpStatus(200));
    }

    [Fact]
    public void WithHttpStatus_NonGenericSuccess_IsSet()
    {
        var result = Result.Success().WithHttpStatus(202);

        result.HttpStatus.ShouldBe(202);
    }

    [Fact]
    public void Match_Success_InvokesSuccessBranch()
    {
        Result<int> result = 2;

        var text = result.Match(v => $"value {v}", e => e.Message!);

        text.ShouldBe("value 2");
    }

    [Fact]
    public void Match_Failure_InvokesFailureBranch()
    {
        Result<int> result = Error.NotFound("missing");

        var text = result.Match(v => $"value {v}", e => e.Message!);

        text.ShouldBe("missing");
    }

    [Fact]
    public void Map_Success_TransformsValueAndKeepsEnvelopeFields()
    {
        var result = Result<int>.Success(2).WithMessage("m").WithMetadata("k", "v");

        var mapped = result.Map(v => v * 10);

        mapped.Value.ShouldBe(20);
        mapped.Message.ShouldBe("m");
        mapped.Metadata["k"].ShouldBe("v");
    }

    [Fact]
    public void Map_Failure_PropagatesErrorWithoutCallingMapper()
    {
        var error = Error.Forbidden("no");
        Result<int> result = error;
        var called = false;

        var mapped = result.Map(v => { called = true; return v.ToString(System.Globalization.CultureInfo.InvariantCulture); });

        called.ShouldBeFalse();
        mapped.Error.ShouldBeSameAs(error);
    }

    [Fact]
    public void Bind_Success_ReturnsBinderResult()
    {
        Result<int> result = 3;

        var bound = result.Bind(v => v > 2 ? (Result<string>)Error.Validation("too big") : "ok");

        bound.Error.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public void Bind_Failure_PropagatesError()
    {
        var error = Error.Unauthorized("who?");
        Result<int> result = error;

        var bound = result.Bind<string>(_ => "never");

        bound.Error.ShouldBeSameAs(error);
    }

    [Fact]
    public void Bind_SuccessAfterWithFields_KeepsOuterEnvelopeFields()
    {
        var result = Result<int>.Success(7).WithMessage("Customer found").WithStatusCode("FOUND").WithMetadata("step", "customer");

        var bound = result.Bind(v => Result<string>.Success($"reservation {v}"));

        bound.Value.ShouldBe("reservation 7");
        bound.Message.ShouldBe("Customer found");
        bound.StatusCode.ShouldBe("FOUND");
        bound.Metadata["step"].ShouldBe("customer");
    }

    [Fact]
    public void Bind_SuccessAfterWithHttpStatus_KeepsOuterHttpStatus()
    {
        var result = Result<int>.Success(7).WithHttpStatus(201);

        var bound = result.Bind(v => Result<string>.Success("x"));

        bound.HttpStatus.ShouldBe(201);
    }

    [Fact]
    public void Bind_InnerSetsSameFields_InnerValuesWinPerField()
    {
        var result = Result<int>.Success(7).WithMessage("outer").WithStatusCode("OUTER").WithMetadata("a", 1).WithMetadata("b", 1);

        var bound = result.Bind(_ => Result<string>.Success("x").WithMessage("inner").WithMetadata("b", 2).WithHttpStatus(202));

        bound.Message.ShouldBe("inner");
        bound.StatusCode.ShouldBe("OUTER");
        bound.Metadata["a"].ShouldBe(1);
        bound.Metadata["b"].ShouldBe(2);
        bound.HttpStatus.ShouldBe(202);
    }

    [Fact]
    public void Bind_InnerFailure_KeepsOuterMetadataButNotSuccessFields()
    {
        var result = Result<int>.Success(7).WithMessage("Customer found").WithStatusCode("FOUND").WithMetadata("step", "customer").WithHttpStatus(201);

        var bound = result.Bind(_ => (Result<string>)Error.NotFound("No seats"));

        bound.Error.Message.ShouldBe("No seats");
        bound.Message.ShouldBeNull();
        bound.StatusCode.ShouldBeNull();
        bound.HttpStatus.ShouldBeNull();
        bound.Metadata["step"].ShouldBe("customer");
    }

    [Fact]
    public void NonGenericBind_SuccessAfterWithMessage_KeepsOuterEnvelopeFields()
    {
        var result = Result.Success().WithMessage("Validated").WithMetadata("step", "validate");

        var bound = result.Bind(() => Result.Success().WithMetadata("saved", true));

        bound.Message.ShouldBe("Validated");
        bound.Metadata["step"].ShouldBe("validate");
        bound.Metadata["saved"].ShouldBe(true);
    }

    [Fact]
    public void NonGenericBindOfT_SuccessAfterWithMessage_KeepsOuterEnvelopeFields()
    {
        var result = Result.Success().WithMessage("Validated");

        var bound = result.Bind(() => Result<int>.Success(4));

        bound.Value.ShouldBe(4);
        bound.Message.ShouldBe("Validated");
    }

    [Fact]
    public void NonGenericMap_Success_CreatesValueResult()
    {
        var mapped = Result.Success().WithMessage("m").Map(() => 4);

        mapped.Value.ShouldBe(4);
        mapped.Message.ShouldBe("m");
    }

    [Fact]
    public void NonGenericBind_Failure_PropagatesError()
    {
        Result result = Error.BadRequest("bad");

        var bound = result.Bind(() => Result.Success());

        bound.Error.Type.ShouldBe(ErrorType.BadRequest);
    }

    [Fact]
    public void NonGenericMatch_Success_InvokesSuccessBranch()
    {
        var text = Result.Success().Match(() => "ok", e => e.Message!);

        text.ShouldBe("ok");
    }

    [Fact]
    public void NonGenericWithStatusCode_Success_IsExposed()
    {
        var result = Result.Success().WithStatusCode("DELETED").WithHttpStatus(202);

        result.StatusCode.ShouldBe("DELETED");
        result.HttpStatus.ShouldBe(202);
    }

    [Fact]
    public void NonGenericImplicitConversion_FromError_KeepsTheError()
    {
        var error = Error.NotFound("missing");

        Result result = error;

        result.Error.ShouldBeSameAs(error);
    }

    [Fact]
    public void NonGenericMatch_Failure_InvokesFailureBranch()
    {
        Result result = Error.Conflict("taken");

        var text = result.Match(() => "ok", e => e.Message!);

        text.ShouldBe("taken");
    }

    [Fact]
    public void NonGenericMap_Failure_PropagatesErrorAndMetadata()
    {
        var result = Result.Failure(Error.NotFound("missing")).WithMetadata("step", 1);

        var mapped = result.Map(() => 5);

        mapped.IsFailure.ShouldBeTrue();
        mapped.Error.Message.ShouldBe("missing");
        mapped.Metadata["step"].ShouldBe(1);
    }

    [Fact]
    public void NonGenericBindOfT_Failure_PropagatesErrorWithoutCallingNext()
    {
        var called = false;
        var result = Result.Failure(Error.NotFound("missing"));

        var bound = result.Bind(() =>
        {
            called = true;
            return Result<int>.Success(1);
        });

        called.ShouldBeFalse();
        bound.Error.Message.ShouldBe("missing");
    }
}
