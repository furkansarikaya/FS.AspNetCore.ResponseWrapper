using System.Net;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;

namespace FS.AspNetCore.ResponseWrapper.FluentValidation.Tests;

public sealed class MapFluentValidationTests
{
    private sealed record SignUp(string Email, string Name);

    private sealed class SignUpValidator : AbstractValidator<SignUp>
    {
        public SignUpValidator()
        {
            RuleFor(x => x.Email).NotEmpty().WithMessage("Email is required");
            RuleFor(x => x.Name).MaximumLength(3).WithMessage("Name is too long");
        }
    }

    private static async Task<(HttpStatusCode Status, JsonElement Json, string Body)> SendAsync(
        Action<ResponseWrapperOptions> configure,
        Action? validate = null)
    {
        validate ??= () => new SignUpValidator().ValidateAndThrow(new SignUp("", "Grace"));
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddResponseWrapper(configure);

        await using var app = builder.Build();
        app.UseExceptionHandler();
        app.MapGet("/sign-up", () =>
        {
            validate();
            return "ok";
        }).WithResponseWrapper();
        await app.StartAsync(TestContext.Current.CancellationToken);

        using var client = app.GetTestClient();
        using var response = await client.GetAsync(new Uri("/sign-up", UriKind.Relative), TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return (response.StatusCode, JsonElement.Parse(body), body);
    }

    [Fact]
    public async Task MapFluentValidation_ValidationExceptionThrown_Returns400WithFieldErrors()
    {
        var (status, json, _) = await SendAsync(o => o.MapFluentValidation());

        status.ShouldBe(HttpStatusCode.BadRequest);
        json.GetProperty("success").GetBoolean().ShouldBeFalse();
        json.GetProperty("statusCode").GetString().ShouldBe("VALIDATION_ERROR");
        json.GetProperty("message").GetString().ShouldBe("Validation errors occurred");
        json.GetProperty("validationErrors").GetProperty("Email")[0].GetString().ShouldBe("Email is required");
        json.GetProperty("validationErrors").GetProperty("Name")[0].GetString().ShouldBe("Name is too long");
        json.GetProperty("errors").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task MapFluentValidation_FailureWithoutPropertyName_Returns400UnderEmptyKey()
    {
        var (status, json, _) = await SendAsync(
            o => o.MapFluentValidation(),
            () => throw new ValidationException([new ValidationFailure { ErrorMessage = "Account is locked" }]));

        status.ShouldBe(HttpStatusCode.BadRequest);
        json.GetProperty("validationErrors").GetProperty("")[0].GetString().ShouldBe("Account is locked");
        json.GetProperty("errors")[0].GetString().ShouldBe("Account is locked");
    }

    [Fact]
    public async Task ValidationException_WithoutMapping_Returns500WithoutLeakingFailures()
    {
        var (status, _, body) = await SendAsync(_ => { });

        status.ShouldBe(HttpStatusCode.InternalServerError);
        body.ShouldNotContain("Email is required");
    }

    [Fact]
    public void MapFluentValidation_NullOptions_Throws()
    {
        Should.Throw<ArgumentNullException>(() => ((ResponseWrapperOptions)null!).MapFluentValidation());
    }
}
