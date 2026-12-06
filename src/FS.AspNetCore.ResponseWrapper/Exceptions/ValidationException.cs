namespace FS.AspNetCore.ResponseWrapper.Exceptions;

/// <summary>
/// Represents errors that occur when data validation fails during request processing.
/// This exception is automatically handled by the ResponseWrapper exception handler and results
/// in a structured HTTP 400 Bad Request response with detailed validation error information and error code identification.
/// </summary>
/// <remarks>
/// Validation exceptions enable comprehensive error reporting for complex validation scenarios,
/// particularly valuable when multiple validation rules fail simultaneously. The exception provides
/// detailed error information organized by property name while maintaining consistent error code
/// identification for client-side validation handling.
/// </remarks>
public class ValidationException : ApplicationExceptionBase
{
    /// <summary>
    /// Gets a read-only dictionary containing validation errors organized by property name.
    /// Each key represents a property that failed validation, and the corresponding value
    /// contains an array of error messages for that property.
    /// </summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    private const string DefaultMessage = "One or more validation errors occurred.";

    /// <summary>
    /// Whether a summary message was passed with the field errors; it then replaces the configured validation
    /// message in the response.
    /// </summary>
    internal bool HasSummaryMessage { get; }

    /// <summary>
    /// Initializes a new instance with validation errors grouped by property name.
    /// </summary>
    /// <param name="errors">Error messages keyed by property name.</param>
    /// <param name="message">
    /// Optional summary message. When set, it is the response's <c>message</c> (ProblemDetails <c>title</c>);
    /// otherwise the response uses the configured validation message (<c>ErrorMessageConfiguration.ValidationErrorMessage</c>).
    /// </param>
    public ValidationException(IReadOnlyDictionary<string, string[]> errors, string? message = null)
        : base(message ?? DefaultMessage, "VALIDATION_ERROR")
    {
        ArgumentNullException.ThrowIfNull(errors);
        Errors = errors;
        HasSummaryMessage = !string.IsNullOrWhiteSpace(message);
    }

    /// <summary>
    /// Initializes a new instance from individual property/message failures, grouping them by property name.
    /// Integrations (for example FS.AspNetCore.ResponseWrapper.FluentValidation) convert their failures to this shape.
    /// </summary>
    /// <param name="failures">Pairs of property name and error message; a <c>null</c> property name groups under <c>""</c> (an object-level error).</param>
    public ValidationException(IEnumerable<KeyValuePair<string, string>> failures)
        : base(DefaultMessage, "VALIDATION_ERROR")
    {
        ArgumentNullException.ThrowIfNull(failures);
        Errors = failures
            .GroupBy(f => f.Key ?? string.Empty, f => f.Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
    }

    /// <summary>
    /// Initializes a new instance of the ValidationException class without field errors. The response <c>message</c>
    /// is the configured validation message; <paramref name="message"/> goes into <c>errors</c>.
    /// </summary>
    /// <param name="message">The validation error detail.</param>
    public ValidationException(string message) : base(message, "VALIDATION_ERROR")
    {
        Errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Initializes a new instance of the ValidationException class with a custom message and error code.
    /// </summary>
    /// <param name="message">The custom validation error message.</param>
    /// <param name="code">The specific validation error code.</param>
    public ValidationException(string message, string code) : base(message, code)
    {
        Errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
    }
}