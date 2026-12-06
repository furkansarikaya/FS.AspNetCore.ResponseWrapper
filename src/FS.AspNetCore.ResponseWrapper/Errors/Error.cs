using System.Diagnostics.CodeAnalysis;

namespace FS.AspNetCore.ResponseWrapper.Errors;

/// <summary>
/// An expected failure returned through <see cref="Result{T}"/> or <see cref="Result"/> instead of thrown.
/// In the response, <see cref="Message"/> becomes <c>message</c>, <see cref="Code"/> becomes <c>statusCode</c>
/// and <see cref="ValidationErrors"/> becomes <c>validationErrors</c>; the HTTP status comes from
/// <see cref="HttpStatus"/> when set, otherwise from the <see cref="Type"/> table.
/// </summary>
/// <remarks>
/// Unlike exception messages, <see cref="Message"/> is always shown to the client: it is written for them.
/// </remarks>
[SuppressMessage("Naming", "CA1716:Identifiers should not match keywords",
    Justification = "Error is the established name in the Result pattern; VB callers can use [Error].")]
public sealed record Error
{
    private Error(ErrorType type, string? message, string? code)
    {
        Type = type;
        Message = message;
        Code = code;
    }

    /// <summary>Category of the error; selects the HTTP status unless <see cref="HttpStatus"/> is set.</summary>
    public ErrorType Type { get; }

    /// <summary>
    /// Client-facing message. <c>null</c> only for validation errors created from field errors; the configured
    /// validation message is used then.
    /// </summary>
    public string? Message { get; }

    /// <summary>
    /// Machine-readable code for <c>statusCode</c>. <c>null</c> uses the code of the <see cref="Type"/> (see
    /// <c>ResponseWrapperOptions.MapErrorType</c>), or for <see cref="Custom"/> errors the default code of the status.
    /// </summary>
    public string? Code { get; }

    /// <summary>Field-level errors (field name → messages), written as <c>validationErrors</c>.</summary>
    public IReadOnlyDictionary<string, string[]>? ValidationErrors { get; private init; }

    /// <summary>Explicit HTTP status (400–599) that overrides the <see cref="Type"/> table.</summary>
    public int? HttpStatus { get; private init; }

    /// <summary>The requested resource does not exist (404).</summary>
    public static Error NotFound(string message, string? code = null) => Create(ErrorType.NotFound, message, code);

    /// <summary>Field-level validation failure (400). The message defaults to the configured validation message.</summary>
    public static Error Validation(IReadOnlyDictionary<string, string[]> validationErrors, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(validationErrors);
        return new Error(ErrorType.Validation, message, code: null) { ValidationErrors = validationErrors };
    }

    /// <summary>Validation failure without field details (400).</summary>
    public static Error Validation(string message, string? code = null) => Create(ErrorType.Validation, message, code);

    /// <summary>Malformed or unacceptable request (400).</summary>
    public static Error BadRequest(string message, string? code = null) => Create(ErrorType.BadRequest, message, code);

    /// <summary>The request conflicts with the current state of the resource (409).</summary>
    public static Error Conflict(string message, string? code = null) => Create(ErrorType.Conflict, message, code);

    /// <summary>Authentication is required (401).</summary>
    public static Error Unauthorized(string message, string? code = null) => Create(ErrorType.Unauthorized, message, code);

    /// <summary>The caller may not perform the operation (403).</summary>
    public static Error Forbidden(string message, string? code = null) => Create(ErrorType.Forbidden, message, code);

    /// <summary>Rate limit exceeded (429).</summary>
    public static Error TooManyRequests(string message, string? code = null) => Create(ErrorType.TooManyRequests, message, code);

    /// <summary>The operation timed out (408).</summary>
    public static Error Timeout(string message, string? code = null) => Create(ErrorType.Timeout, message, code);

    /// <summary>A dependency is unavailable (503).</summary>
    public static Error Unavailable(string message, string? code = null) => Create(ErrorType.Unavailable, message, code);

    /// <summary>Unexpected failure (500).</summary>
    public static Error Failure(string message, string? code = null) => Create(ErrorType.Failure, message, code);

    /// <summary>An error with an explicit HTTP status.</summary>
    /// <param name="httpStatus">HTTP status between 400 and 599.</param>
    /// <param name="message">Client-facing message.</param>
    /// <param name="code">
    /// Machine-readable code; defaults to the status's code (<c>BAD_REQUEST</c>, <c>NOT_FOUND</c>, <c>CONFLICT</c>, ...)
    /// or <c>HTTP_{status}</c> for a status without one.
    /// </param>
    public static Error Custom(int httpStatus, string message, string? code = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(httpStatus, 400);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(httpStatus, 599);
        return Create(ErrorType.Failure, message, code) with { HttpStatus = httpStatus };
    }

    private static Error Create(ErrorType type, string message, string? code)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new Error(type, message, code);
    }
}
