using FS.AspNetCore.ResponseWrapper.Models;

namespace FS.AspNetCore.ResponseWrapper.Tests.Models;

public sealed class ErrorMessageConfigurationTests
{
    [Fact]
    public void Getters_NothingConfigured_ReturnEnglishDefaults()
    {
        var config = new ErrorMessageConfiguration();

        config.GetValidationErrorMessage().ShouldBe("Validation errors occurred");
        config.GetNotFoundErrorMessage().ShouldBe("Resource not found");
        config.GetForbiddenAccessMessage().ShouldBe("Access forbidden");
        config.GetUnauthorizedAccessMessage().ShouldBe("Authentication required");
        config.GetBusinessRuleViolationMessage().ShouldBe("Business rule violation");
        config.GetApplicationErrorMessage().ShouldBe("Application error occurred");
        config.GetUnexpectedErrorMessage().ShouldBe("An unexpected error occurred");
    }

    [Fact]
    public void Getters_Configured_ReturnConfiguredMessage()
    {
        var config = new ErrorMessageConfiguration { NotFoundErrorMessage = "Bulunamadı" };

        config.GetNotFoundErrorMessage().ShouldBe("Bulunamadı");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Getters_BlankConfigured_FallBackToDefault(string blank)
    {
        var config = new ErrorMessageConfiguration { NotFoundErrorMessage = blank };

        config.GetNotFoundErrorMessage().ShouldBe("Resource not found");
    }
}
