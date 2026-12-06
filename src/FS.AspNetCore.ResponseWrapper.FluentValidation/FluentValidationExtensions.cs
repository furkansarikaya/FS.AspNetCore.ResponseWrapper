using FluentValidation.Results;
using ResponseWrapperValidationException = FS.AspNetCore.ResponseWrapper.Exceptions.ValidationException;

namespace FS.AspNetCore.ResponseWrapper.FluentValidation;

/// <summary>
/// Converts FluentValidation results into <see cref="ResponseWrapperValidationException"/>.
/// </summary>
public static class FluentValidationExtensions
{
    /// <summary>
    /// Creates a ResponseWrapper validation exception whose errors are grouped by property name.
    /// </summary>
    public static ResponseWrapperValidationException ToValidationException(this IEnumerable<ValidationFailure> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        return new ResponseWrapperValidationException(
            failures.Select(f => new KeyValuePair<string, string>(f.PropertyName, f.ErrorMessage)));
    }

    /// <summary>
    /// Creates a ResponseWrapper validation exception from a FluentValidation result.
    /// </summary>
    public static ResponseWrapperValidationException ToValidationException(this ValidationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Errors.ToValidationException();
    }

    /// <summary>
    /// Throws a ResponseWrapper validation exception when <paramref name="result"/> is invalid.
    /// </summary>
    public static void ThrowIfInvalid(this ValidationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.IsValid)
        {
            throw result.ToValidationException();
        }
    }
}
