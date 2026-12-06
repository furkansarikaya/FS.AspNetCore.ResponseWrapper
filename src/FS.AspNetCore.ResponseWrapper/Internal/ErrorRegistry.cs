using System.Collections.Concurrent;
using System.Globalization;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Turns exceptions, <see cref="Error"/>s and bare error statuses into one <see cref="ErrorDescriptor"/> shape.
/// Exceptions resolve through <see cref="ResponseWrapperOptions.ExceptionMappings"/> by walking the type
/// hierarchy (most derived registration wins); the resolution is cached per exception type.
/// Every descriptor also carries the <c>error.type</c> telemetry values: the span value may be any exception type,
/// the metric value is bounded by the registry (registered type, <see cref="ErrorType"/> name, status code or
/// <c>_OTHER</c>).
/// </summary>
internal sealed class ErrorRegistry(IOptions<ResponseWrapperOptions> options, ErrorMessageConfiguration messages)
{
    private const string ExposeMessageKey = "ExposeMessage";
    private const string ErrorCodeKey = "ErrorCode";

    /// <summary>Metric <c>error.type</c> of exceptions without a registration (OpenTelemetry convention).</summary>
    internal const string OtherErrorType = "_OTHER";

    private readonly ResponseWrapperOptions _options = options.Value;
    private readonly ConcurrentDictionary<Type, ExceptionRegistration> _resolved = new();

    public ErrorDescriptor Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        // Blocking on a task (.Result, .Wait()) wraps the real failure: a single inner exception, at any nesting
        // depth, is described as itself. Several inner exceptions have no single status and stay a 500.
        if (exception is AggregateException aggregate
            && aggregate.Flatten().InnerExceptions is [var single])
        {
            exception = single;
        }

        var (registeredType, mapping) = ResolveRegistration(exception.GetType());
        var status = mapping is null ? StatusCodes.Status500InternalServerError : mapping.StatusOf?.Invoke(exception) ?? mapping.HttpStatus;
        var code = OwnCode(exception) ?? mapping?.Code ?? DefaultCode(status);
        var errorType = exception.GetType().FullName ?? exception.GetType().Name;
        var metricErrorType = registeredType?.FullName ?? OtherErrorType;

        if (exception.Data[ExposeMessageKey] is true)
        {
            return new ErrorDescriptor(
                status >= StatusCodes.Status500InternalServerError ? StatusCodes.Status400BadRequest : status,
                code,
                exception.Message,
                [exception.Message],
                ValidationErrors: null)
            {
                ErrorType = errorType,
                MetricErrorType = metricErrorType,
            };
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

        return new ErrorDescriptor(status, code, message, errors, validationErrors)
        {
            ErrorType = errorType,
            MetricErrorType = metricErrorType,
        };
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
        var errorType = error.Type.ToString();
        return new ErrorDescriptor(status, code, message, Flatten(validationErrors) ?? [message], validationErrors)
        {
            ErrorType = errorType,
            MetricErrorType = errorType,
        };
    }

    /// <summary>Describes an error result produced without an exception or <see cref="Error"/> (MVC 4xx/5xx results).</summary>
    public ErrorDescriptor DescribeStatus(int status, string? message, IReadOnlyDictionary<string, string[]>? validationErrors)
    {
        validationErrors = NonEmpty(validationErrors);
        var code = validationErrors is null ? DefaultCode(status) : _options.ErrorTypeMappings[ErrorType.Validation].Code;
        message ??= validationErrors is not null ? messages.GetValidationErrorMessage() : MessageForStatus(status);
        var errorType = status.ToString(CultureInfo.InvariantCulture);
        return new ErrorDescriptor(status, code, message, Flatten(validationErrors) ?? [message], validationErrors)
        {
            ErrorType = errorType,
            MetricErrorType = errorType,
        };
    }

    /// <summary>
    /// Describes the body of an error result (MVC <c>ObjectResult</c> or a minimal API typed result) with status
    /// <paramref name="status"/>: a validation problem gives field errors; a problem gives its detail (or title) as
    /// the message; a string is the message; any other object is not an error description and is returned in
    /// <paramref name="data"/> to be kept as the envelope's <c>data</c>.
    /// </summary>
    public ErrorDescriptor DescribeResult(int status, object? body, out object? data)
    {
        data = null;
        switch (body)
        {
            case HttpValidationProblemDetails problem:
                // The framework title is generic; the configured validation message is used unless Detail is set.
                return DescribeStatus(status, problem.Detail, AsReadOnly(problem.Errors)) with { Problem = problem };
            case ProblemDetails problem:
                return DescribeStatus(status, problem.Detail ?? problem.Title, null) with { Problem = problem };
            case string message:
                return DescribeStatus(status, message, null);
            case null:
                return DescribeStatus(status, null, null);
            default:
                data = body;
                return DescribeStatus(status, null, null);
        }
    }

    internal ResponseWrapperOptions.ExceptionMapping? Resolve(Type exceptionType) => ResolveRegistration(exceptionType).Mapping;

    /// <summary>The registration that applies to <paramref name="exceptionType"/> and the type it was registered for.</summary>
    private ExceptionRegistration ResolveRegistration(Type exceptionType) =>
        _resolved.GetOrAdd(exceptionType, static (type, mappings) =>
        {
            for (var current = type; current is not null; current = current.BaseType)
            {
                if (mappings.TryGetValue(current, out var mapping))
                {
                    return new ExceptionRegistration(current, mapping);
                }
            }

            return new ExceptionRegistration(null, null);
        }, _options.ExceptionMappings);

    private static IReadOnlyDictionary<string, string[]>? AsReadOnly(IDictionary<string, string[]> errors) =>
        errors.Count == 0 ? null : errors as IReadOnlyDictionary<string, string[]> ?? new Dictionary<string, string[]>(errors);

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
    IReadOnlyDictionary<string, string[]>? ValidationErrors)
{
    /// <summary>Span <c>error.type</c>: the exception type, <see cref="Errors.ErrorType"/> name or status code.</summary>
    public string ErrorType { get; init; } = ErrorRegistry.OtherErrorType;

    /// <summary>
    /// Metric <c>error.type</c>, bounded: the registered exception type, <see cref="Errors.ErrorType"/> name, status
    /// code or <c>_OTHER</c>.
    /// </summary>
    public string MetricErrorType { get; init; } = ErrorRegistry.OtherErrorType;

    /// <summary>
    /// The application's ProblemDetails this error was described from; in ProblemDetails format its <c>type</c>,
    /// <c>instance</c> and extension members are kept.
    /// </summary>
    public ProblemDetails? Problem { get; init; }
}

/// <summary>An exception registration and the type it was registered for; both <c>null</c> when none applies.</summary>
internal readonly record struct ExceptionRegistration(Type? Type, ResponseWrapperOptions.ExceptionMapping? Mapping);
