using FS.AspNetCore.ResponseWrapper.Models;
using FluentValidationException = FluentValidation.ValidationException;

namespace FS.AspNetCore.ResponseWrapper.FluentValidation;

/// <summary>
/// Registers FluentValidation exceptions in the ResponseWrapper exception→status registry.
/// </summary>
public static class ResponseWrapperOptionsExtensions
{
    /// <summary>
    /// Maps <see cref="FluentValidationException"/> (thrown by <c>ValidateAndThrow</c>) to 400 with code
    /// <c>VALIDATION_ERROR</c>, the configured validation message, and its failures grouped by property name in
    /// <c>validationErrors</c>.
    /// </summary>
    /// <example>
    /// <code>services.AddResponseWrapper(options => options.MapFluentValidation());</code>
    /// </example>
    public static ResponseWrapperOptions MapFluentValidation(this ResponseWrapperOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.MapException<FluentValidationException>(
            400,
            "VALIDATION_ERROR",
            validationErrors: static exception => exception.Errors
                .GroupBy(failure => failure.PropertyName ?? string.Empty, failure => failure.ErrorMessage, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal));
    }
}
