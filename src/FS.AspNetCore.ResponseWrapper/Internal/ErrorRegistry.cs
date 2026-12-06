using System.Collections.Concurrent;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Turns exceptions, <see cref="Error"/>s and bare error statuses into one <see cref="ErrorDescriptor"/> shape.
/// Exceptions resolve through <see cref="ResponseWrapperOptions.ExceptionMappings"/> by walking the type
/// hierarchy (most derived registration wins); the resolution is cached per exception type.
/// </summary>
internal sealed class ErrorRegistry(IOptions<ResponseWrapperOptions> options, ErrorMessageConfiguration messages)
{
    private const string ExposeMessageKey = "ExposeMessage";
    private const string ErrorCodeKey = "ErrorCode";

    private readonly ResponseWrapperOptions _options = options.Value;
    private readonly ConcurrentDictionary<Type, ResponseWrapperOptions.ExceptionMapping?> _resolved = new();

    public ErrorDescriptor Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var mapping = Resolve(exception.GetType());
        var status = mapping is null ? StatusCodes.Status500InternalServerError : mapping.StatusOf?.Invoke(exception) ?? mapping.HttpStatus;
        var code = OwnCode(exception) ?? mapping?.Code ?? DefaultCode(status);

        if (exception.Data[ExposeMessageKey] is true)
        {
            return new ErrorDescriptor(
                status >= StatusCodes.Status500InternalServerError ? StatusCodes.Status400BadRequest : status,
                code,
                exception.Message,
                [exception.Message],
                ValidationErrors: null);
        }

        var validationErrors = NonEmpty(mapping?.ValidationErrors?.Invoke(exception));
        string message;
        if (mapping is { ExposeMessage: true })
        {
            message = exception.Message;
        }
        else if (mapping?.Message is { } factory)
        {
            message = factory(exception, messages);
        }
        else
        {
            message = mapping?.ValidationErrors is not null ? messages.GetValidationErrorMessage() : MessageForStatus(status);
        }

        var errors = Flatten(validationErrors)
            ?? (mapping is { ExposeMessage: true } or { DetailInErrors: true } ? [exception.Message] : [message]);

        return new ErrorDescriptor(status, code, message, errors, validationErrors);
    }

    public ErrorDescriptor Describe(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        var typeMapping = _options.ErrorTypeMappings[error.Type];
        var status = error.HttpStatus ?? typeMapping.HttpStatus;
        var code = error.Code ?? (error.HttpStatus is null ? typeMapping.Code : DefaultCode(status));
        var message = error.Message
            ?? (error.Type == ErrorType.Validation ? messages.GetValidationErrorMessage() : MessageForStatus(status));

        var validationErrors = NonEmpty(error.ValidationErrors);
        return new ErrorDescriptor(status, code, message, Flatten(validationErrors) ?? [message], validationErrors);
    }

    /// <summary>Describes an error result produced without an exception or <see cref="Error"/> (MVC 4xx/5xx results).</summary>
    public ErrorDescriptor DescribeStatus(int status, string? message, IReadOnlyDictionary<string, string[]>? validationErrors)
    {
        validationErrors = NonEmpty(validationErrors);
        var code = validationErrors is null ? DefaultCode(status) : _options.ErrorTypeMappings[ErrorType.Validation].Code;
        message ??= validationErrors is not null ? messages.GetValidationErrorMessage() : MessageForStatus(status);
        return new ErrorDescriptor(status, code, message, Flatten(validationErrors) ?? [message], validationErrors);
    }

    internal ResponseWrapperOptions.ExceptionMapping? Resolve(Type exceptionType) =>
        _resolved.GetOrAdd(exceptionType, static (type, mappings) =>
        {
            for (var current = type; current is not null; current = current.BaseType)
            {
                if (mappings.TryGetValue(current, out var mapping))
                {
                    return mapping;
                }
            }

            return null;
        }, _options.ExceptionMappings);

    private static string? OwnCode(Exception exception)
    {
        if (exception is ApplicationExceptionBase { Code: { Length: > 0 } code })
        {
            return code;
        }

        return exception.Data[ErrorCodeKey] is string { Length: > 0 } dataCode ? dataCode : null;
    }

    private static IReadOnlyDictionary<string, string[]>? NonEmpty(IReadOnlyDictionary<string, string[]>? validationErrors) =>
        validationErrors is { Count: > 0 } ? validationErrors : null;

    private static List<string>? Flatten(IReadOnlyDictionary<string, string[]>? validationErrors)
    {
        if (validationErrors is not { Count: > 0 })
        {
            return null;
        }

        var errors = new List<string>();
        foreach (var (_, fieldErrors) in validationErrors)
        {
            errors.AddRange(fieldErrors);
        }

        return errors;
    }

    internal static string DefaultCode(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "BAD_REQUEST",
        StatusCodes.Status401Unauthorized => "UNAUTHORIZED",
        StatusCodes.Status403Forbidden => "FORBIDDEN",
        StatusCodes.Status404NotFound => "NOT_FOUND",
        StatusCodes.Status408RequestTimeout => "TIMEOUT",
        StatusCodes.Status409Conflict => "CONFLICT",
        StatusCodes.Status429TooManyRequests => "TOO_MANY_REQUESTS",
        StatusCodes.Status500InternalServerError => "INTERNAL_ERROR",
        StatusCodes.Status503ServiceUnavailable => "SERVICE_UNAVAILABLE",
        _ => $"HTTP_{status}",
    };

    private string MessageForStatus(int status) => status switch
    {
        StatusCodes.Status401Unauthorized => messages.GetUnauthorizedAccessMessage(),
        StatusCodes.Status403Forbidden => messages.GetForbiddenAccessMessage(),
        StatusCodes.Status404NotFound => messages.GetNotFoundErrorMessage(),
        StatusCodes.Status408RequestTimeout => messages.GetTimeoutErrorMessage(),
        StatusCodes.Status409Conflict => messages.GetConflictErrorMessage(),
        StatusCodes.Status429TooManyRequests => messages.GetTooManyRequestsErrorMessage(),
        StatusCodes.Status503ServiceUnavailable => messages.GetServiceUnavailableErrorMessage(),
        >= StatusCodes.Status500InternalServerError => messages.GetUnexpectedErrorMessage(),
        _ => ReasonPhrases.GetReasonPhrase(status) is { Length: > 0 } phrase ? phrase : messages.GetUnexpectedErrorMessage(),
    };
}

/// <summary>Everything needed to write one error response, in either format.</summary>
/// <param name="HttpStatus">HTTP status of the response.</param>
/// <param name="Code">Envelope <c>statusCode</c> / ProblemDetails <c>code</c>.</param>
/// <param name="Message">Client-facing message.</param>
/// <param name="Errors">Flat list of error messages.</param>
/// <param name="ValidationErrors">Field-level errors, when the error is a validation failure.</param>
internal sealed record ErrorDescriptor(
    int HttpStatus,
    string Code,
    string Message,
    IReadOnlyList<string> Errors,
    IReadOnlyDictionary<string, string[]>? ValidationErrors);
