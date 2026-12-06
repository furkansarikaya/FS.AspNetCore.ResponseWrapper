using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Models;

namespace FS.AspNetCore.ResponseWrapper.Tests.Models;

public sealed class ApiResponseTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void SuccessResult_SetsSuccessDataMessageAndCode()
    {
        var response = ApiResponse<int>.SuccessResult(5, "ok", "DONE");

        response.Success.ShouldBeTrue();
        response.Data.ShouldBe(5);
        response.Message.ShouldBe("ok");
        response.StatusCode.ShouldBe("DONE");
        response.Errors.ShouldBeNull();
    }

    [Fact]
    public void ErrorResult_SingleError_SetsFailureAndErrors()
    {
        var response = ApiResponse<int>.ErrorResult("bad");

        response.Success.ShouldBeFalse();
        response.Errors.ShouldBe(["bad"]);
    }

    [Fact]
    public void ErrorResult_ManyErrors_KeepsOrder()
    {
        var response = ApiResponse<int>.ErrorResult(["a", "b"]);

        response.Errors.ShouldBe(["a", "b"]);
    }

    [Fact]
    public void Serialize_NullOptionalFields_AreOmitted()
    {
        var json = JsonSerializer.Serialize(ApiResponse<int>.SuccessResult(1), Web);

        json.ShouldBe("""{"success":true,"data":1}""");
    }

    [Fact]
    public void Serialize_ValidationErrors_WrittenAsCamelCaseObject()
    {
        var response = ApiResponse<object>.ErrorResult("required");
        response.ValidationErrors = new Dictionary<string, string[]> { ["email"] = ["required"] };

        var json = JsonSerializer.Serialize(response, Web);

        json.ShouldBe("""{"success":false,"data":null,"errors":["required"],"validationErrors":{"email":["required"]}}""");
    }
}
