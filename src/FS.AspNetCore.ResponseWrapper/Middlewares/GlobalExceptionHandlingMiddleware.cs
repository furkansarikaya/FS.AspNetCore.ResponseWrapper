using System.Net;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Middlewares;

/// <summary>
/// Middleware for global exception handling that provides consistent error responses across the application.
/// This middleware catches unhandled exceptions and converts them into structured API responses with appropriate
/// HTTP status codes and comprehensive error metadata. It serves as the last line of defense for error handling
/// and ensures that no exception leaves the application in an unstructured format.
/// </summary>
/// <remarks>
/// The middleware operates as the outermost layer of the request pipeline for exception handling:
/// 1. Pre-execution: Sets up error tracking and timing for diagnostic purposes
/// 2. Exception handling: Catches and categorizes exceptions based on type
/// 3. Response generation: Creates consistent error responses with metadata
/// 
/// This middleware works in conjunction with ApiResponseWrapperFilter to provide comprehensive
/// request/response lifecycle management. While the filter handles successful responses,
/// the middleware ensures errors are handled with the same level of consistency and metadata richness.
/// 
/// The middleware supports complete customization of error messages through the ErrorMessageConfiguration,
/// allowing developers to provide domain-specific, localized, or brand-appropriate error messaging
/// while maintaining the technical robustness of the error handling system.
/// </remarks>
public class GlobalExceptionHandlingMiddleware : IMiddleware
{
    private readonly ILogger<GlobalExceptionHandlingMiddleware> _logger;
    private readonly ResponseWrapperOptions _options;
    private readonly ErrorMessageConfiguration _errorMessages;
    private readonly ResponseMetadataBuilder _metadataBuilder;

    internal GlobalExceptionHandlingMiddleware(
        ILogger<GlobalExceptionHandlingMiddleware> logger,
        IOptions<ResponseWrapperOptions> options,
        ErrorMessageConfiguration errorMessages,
        ResponseMetadataBuilder metadataBuilder)
    {
        _logger = logger;
        _options = options.Value;
        _errorMessages = errorMessages;
        _metadataBuilder = metadataBuilder;
    }

    /// <summary>
    /// Processes HTTP requests and handles any unhandled exceptions that occur during request processing.
    /// This method implements the core exception handling logic and ensures all errors are properly logged
    /// and converted to structured responses using configured error messages.
    /// </summary>
    /// <param name="context">The HTTP context for the current request</param>
    /// <param name="next">The next middleware delegate in the pipeline</param>
    /// <returns>A task representing the asynchronous middleware operation</returns>
    /// <remarks>
    /// The middleware implements a comprehensive exception handling strategy that:
    /// 1. Categorizes exceptions by type for appropriate HTTP status code mapping
    /// 2. Uses configured error messages for consistent user communication
    /// 3. Logs exceptions at appropriate levels based on their expected nature
    /// 4. Generates rich metadata for debugging and monitoring purposes
    /// 5. Ensures no exception leaves the application in an unhandled state
    /// 
    /// The exception categorization follows industry best practices:
    /// - Validation errors (400 Bad Request) for input validation failures
    /// - Not found errors (404 Not Found) for missing resources
    /// - Authorization errors (401/403) for authentication and permission issues
    /// - Business logic errors (400 Bad Request) for domain rule violations
    /// - Application errors (500) for unexpected application failures
    /// - System errors (500) for completely unexpected failures
    /// </remarks>
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        // Check if this request should be excluded from error wrapping
        if (!_options.WrapErrorResponses || RequestFilter.IsExcluded(context, _options))
        {
            await next(context);
            return;
        }

        // Initialize request tracking for error scenarios
        _metadataBuilder.Track(context);

        try
        {
            // Execute the next middleware in the pipeline
            await next(context);
        }
        catch (ValidationException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                _errorMessages.GetValidationErrorMessage(),
                exception.Errors.Values.SelectMany(x => x).ToList(),
                HttpStatusCode.BadRequest,
                shouldLogAsError: false);
        }
        catch (NotFoundException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                _errorMessages.GetNotFoundErrorMessage(),
                [exception.Message],
                HttpStatusCode.NotFound,
                shouldLogAsError: false);
        }
        catch (ConflictException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                exception.Message, // ConflictException messages are usually specific enough
                [exception.Message],
                HttpStatusCode.Conflict,
                shouldLogAsError: false);
        }
        catch (UnauthorizedException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                _errorMessages.GetUnauthorizedAccessMessage(),
                [exception.Message],
                HttpStatusCode.Unauthorized,
                shouldLogAsError: false);
        }
        catch (ForbiddenAccessException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                _errorMessages.GetForbiddenAccessMessage(),
                [exception.Message],
                HttpStatusCode.Forbidden,
                shouldLogAsError: false);
        }
        catch (BadRequestException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                exception.Message,
                [exception.Message],
                HttpStatusCode.BadRequest,
                shouldLogAsError: false);
        }
        catch (Exceptions.TimeoutException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                "The request timed out. Please try again later.",
                [exception.Message],
                HttpStatusCode.RequestTimeout,
                shouldLogAsError: true); // Timeouts might indicate system issues
        }
        catch (TooManyRequestsException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                "Too many requests. Please slow down and try again later.",
                [exception.Message],
                (HttpStatusCode)429, // HTTP 429 Too Many Requests
                shouldLogAsError: false); // Rate limiting is expected behavior
        }
        catch (ServiceUnavailableException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                "Service temporarily unavailable. Please try again later.",
                [exception.Message],
                HttpStatusCode.ServiceUnavailable,
                shouldLogAsError: true); // Service unavailability should be logged
        }
        catch (CustomHttpStatusException exception)
        {
            // Handle custom HTTP status codes
            await HandleCustomHttpStatusExceptionAsync(
                context,
                exception);
        }
        catch (BusinessException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                _errorMessages.GetBusinessRuleViolationMessage(),
                [exception.Message],
                HttpStatusCode.BadRequest,
                shouldLogAsError: false); // Business rule violations are expected
        }
        catch (UnauthorizedAccessException exception)
        {
            // Handle system UnauthorizedAccessException (different from our UnauthorizedException)
            await HandleExceptionAsync(
                context,
                exception,
                _errorMessages.GetUnauthorizedAccessMessage(),
                [exception.Message],
                HttpStatusCode.Unauthorized,
                shouldLogAsError: false);
        }
        catch (ApplicationException exception)
        {
            await HandleExceptionAsync(
                context,
                exception,
                _errorMessages.GetApplicationErrorMessage(),
                [exception.Message],
                HttpStatusCode.InternalServerError,
                shouldLogAsError: true); // Application errors should be logged
        }
        catch (Exception exception)
        {
            var isExposeMessage =
                exception.Data.Contains("ExposeMessage") &&
                exception.Data["ExposeMessage"] is true;

            var message = isExposeMessage
                ? exception.Message
                : _errorMessages.GetUnexpectedErrorMessage();

            var errors = isExposeMessage
                ? new List<string> { exception.Message }
                : new List<string> { GetSafeErrorMessage(exception) };

            var statusCode = isExposeMessage
                ? HttpStatusCode.BadRequest
                : HttpStatusCode.InternalServerError;

            await HandleExceptionAsync(
                context,
                exception,
                message,
                errors,
                statusCode,
                shouldLogAsError: !isExposeMessage);
        }
    }

    /// <summary>
    /// Handles CustomHttpStatusException with support for custom HTTP status codes while maintaining
    /// the structured error response format and error code extraction functionality.
    /// </summary>
    /// <param name="context">The HTTP context for the current request</param>
    /// <param name="exception">The CustomHttpStatusException containing custom status code information</param>
    /// <returns>A task representing the asynchronous custom exception handling operation</returns>
    /// <remarks>
    /// This specialized handling method enables applications to use any HTTP status code while
    /// maintaining consistency with the ResponseWrapper error handling system. The method preserves
    /// all standard ResponseWrapper functionality including error codes, metadata generation,
    /// and structured error responses while allowing complete control over HTTP semantics.
    /// 
    /// **Custom Status Code Support**: The method extracts the custom HTTP status code from the
    /// exception and applies it to the response, enabling precise control over HTTP semantics
    /// for specialized error scenarios or integration requirements.
    /// 
    /// **Consistent Error Structure**: Despite the flexible status code, the method maintains
    /// the same structured error response format as other exception handlers, ensuring consistent
    /// client-side error handling regardless of the specific HTTP status code used.
    /// 
    /// **Error Code Preservation**: The method preserves and promotes error codes from the
    /// exception to the ApiResponse level, maintaining rich error identification capabilities
    /// even with custom HTTP status codes.
    /// </remarks>
    private async Task HandleCustomHttpStatusExceptionAsync(
        HttpContext context,
        CustomHttpStatusException exception)
    {
        if (context.Response.HasStarted)
        {
            _logger.LogWarning("Response for request {RequestId} has already started; the error envelope cannot be written.",
                context.TraceIdentifier);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
        }

        // Determine logging level based on HTTP status code
        var shouldLogAsError = exception.HttpStatusCode >= 500;
        
        // Use custom HTTP status code from exception
        var statusCode = (HttpStatusCode)exception.HttpStatusCode;

        // Log the exception appropriately based on status code
        if (shouldLogAsError)
        {
            _logger.LogError(exception, "Custom HTTP status error {StatusCode} processing request {RequestId}: {Message}",
                exception.HttpStatusCode, context.TraceIdentifier, exception.Message);
        }
        else
        {
            _logger.LogInformation("Request {RequestId} resulted in custom status {StatusCode}: {Message}",
                context.TraceIdentifier, exception.HttpStatusCode, exception.Message);
        }

        // Create the error response with metadata
        var errorResponse = ApiResponse<object>.ErrorResult([exception.Message]);
        errorResponse.Message = exception.Message;
        
        // Extract and set error code from the exception
        var extractedErrorCode = ExtractErrorCode(exception);
        if (!string.IsNullOrEmpty(extractedErrorCode))
        {
            errorResponse.StatusCode = extractedErrorCode;
            _logger.LogDebug("Extracted error code '{ErrorCode}' from CustomHttpStatusException", 
                extractedErrorCode);
        }

        // Build and attach metadata
        errorResponse.Metadata = await _metadataBuilder.BuildAsync(context, null, null, null);

        // Set response properties with custom status code
        context.Response.StatusCode = exception.HttpStatusCode;
        context.Response.ContentType = "application/json";

        try
        {
            await context.Response.WriteAsJsonAsync(errorResponse);
        }
        catch (Exception writeException)
        {
            _logger.LogError(writeException, "Failed to write custom status error response for request {RequestId}",
                context.TraceIdentifier);
        }
    }

    /// <summary>
    /// Enhanced exception handling with automatic error code extraction and promotion for all exception types.
    /// This method provides comprehensive error code support while maintaining backward compatibility
    /// with existing error handling patterns.
    /// </summary>
    /// <param name="context">The HTTP context for the current request</param>
    /// <param name="exception">The exception that occurred</param>
    /// <param name="userMessage">User-friendly error message from configuration</param>
    /// <param name="errors">List of specific error messages</param>
    /// <param name="statusCode">HTTP status code to return</param>
    /// <param name="shouldLogAsError">Whether this exception should be logged as an error level</param>
    /// <returns>A task representing the asynchronous exception handling operation</returns>
    /// <remarks>
    /// This enhanced method provides universal error code extraction that works with all
    /// ApplicationExceptionBase-derived exceptions as well as system exceptions. The method
    /// maintains backward compatibility while adding sophisticated error identification
    /// capabilities that enable rich client-side error handling.
    /// 
    /// **Universal Error Code Support**: The method automatically extracts error codes from
    /// any exception that derives from ApplicationExceptionBase, ensuring consistent error
    /// identification across all custom exception types without requiring specific handling code.
    /// 
    /// **Fallback Error Codes**: For system exceptions and exceptions without explicit codes,
    /// the method provides appropriate fallback error codes based on exception type, ensuring
    /// that all error responses include machine-readable error identification.
    /// 
    /// **Metadata Consistency**: All error responses include the same rich metadata structure
    /// regardless of exception type, providing consistent debugging and monitoring capabilities
    /// across the entire application.
    /// </remarks>
    private async Task HandleExceptionAsync(
        HttpContext context,
        Exception exception,
        string userMessage,
        List<string> errors,
        HttpStatusCode statusCode,
        bool shouldLogAsError = true)
    {
        if (context.Response.HasStarted)
        {
            _logger.LogWarning("Response for request {RequestId} has already started; the error envelope cannot be written.",
                context.TraceIdentifier);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
        }

        // Log the exception based on its severity and type
        if (shouldLogAsError)
        {
            _logger.LogError(exception, "Error processing request {RequestId}: {Message}",
                context.TraceIdentifier, userMessage);
        }
        else
        {
            _logger.LogInformation("Request {RequestId} resulted in expected error: {Message}",
                context.TraceIdentifier, userMessage);
        }

        // Create the error response with metadata
        var errorResponse = ApiResponse<object>.ErrorResult(errors);
        errorResponse.Message = userMessage;
        
        // Extract and set error code from any exception type
        var extractedErrorCode = ExtractErrorCode(exception);
        if (!string.IsNullOrEmpty(extractedErrorCode))
        {
            errorResponse.StatusCode = extractedErrorCode;
            _logger.LogDebug("Extracted error code '{ErrorCode}' from {ExceptionType}", 
                extractedErrorCode, exception.GetType().Name);
        }

        // Build and attach metadata if enabled
        errorResponse.Metadata = await _metadataBuilder.BuildAsync(context, null, null, null);

        // Set response properties and send the response
        context.Response.StatusCode = (int)statusCode;
        context.Response.ContentType = "application/json";

        try
        {
            await context.Response.WriteAsJsonAsync(errorResponse);
        }
        catch (Exception writeException)
        {
            // If we can't write the structured response, log the issue but don't throw
            // This prevents infinite exception loops
            _logger.LogError(writeException, "Failed to write error response for request {RequestId}",
                context.TraceIdentifier);
        }
    }
    
    /// <summary>
    /// Enhanced error code extraction that supports all ApplicationExceptionBase-derived exceptions
    /// and provides appropriate fallback codes for system exceptions. This method enables universal
    /// error code support across the entire exception hierarchy.
    /// </summary>
    /// <param name="exception">The exception to extract error code from</param>
    /// <returns>The extracted error code, or a fallback code based on exception type</returns>
    /// <remarks>
    /// This enhanced extraction method provides comprehensive error code support that works with:
    /// 
    /// **Custom Application Exceptions**: All exceptions derived from ApplicationExceptionBase
    /// automatically provide their configured error codes, enabling rich error identification
    /// across the entire custom exception hierarchy.
    /// 
    /// **System Exception Mapping**: Common system exceptions are mapped to appropriate error
    /// codes that provide meaningful identification for client-side error handling while
    /// maintaining security by not exposing internal system details.
    /// 
    /// **Fallback Strategy**: The method implements a comprehensive fallback strategy that
    /// ensures all exceptions result in some form of error code, preventing scenarios where
    /// error responses lack machine-readable identification.
    /// 
    /// **Type-Safe Processing**: The method uses pattern matching and type checking to ensure
    /// safe error code extraction that doesn't fail even with unexpected exception types
    /// or malformed exception instances.
    /// 
    /// **Extensibility**: The extraction logic can be easily extended to support additional
    /// exception types or custom error code mapping strategies without affecting existing
    /// error handling behavior.
    /// </remarks>
    private string? ExtractErrorCode(Exception exception)
    {
        try
        {
            // First, check if it's one of our custom exceptions with error codes
            if (exception is ApplicationExceptionBase appException && !string.IsNullOrEmpty(appException.Code))
            {
                return appException.Code;
            }

            if (exception.Data.Contains("ErrorCode") &&
                exception.Data["ErrorCode"] is string dataErrorCode &&
                !string.IsNullOrEmpty(dataErrorCode))
            {
                return dataErrorCode;
            }

            // Provide fallback error codes for system exceptions and specific exception types
            return exception switch
            {
                ValidationException => "VALIDATION_ERROR",
                NotFoundException => "NOT_FOUND", 
                ConflictException => "CONFLICT",
                UnauthorizedException => "UNAUTHORIZED",
                ForbiddenAccessException => "FORBIDDEN",
                BadRequestException => "BAD_REQUEST",
                BusinessException => "BUSINESS_RULE_VIOLATION",
                Exceptions.TimeoutException => "TIMEOUT",
                TooManyRequestsException => "TOO_MANY_REQUESTS",
                ServiceUnavailableException => "SERVICE_UNAVAILABLE",
                CustomHttpStatusException customEx => customEx.Code,
                
                // System exception mappings
                UnauthorizedAccessException => "UNAUTHORIZED",
                ArgumentException => "INVALID_ARGUMENT",
                InvalidOperationException => "INVALID_OPERATION",
                NotSupportedException => "NOT_SUPPORTED",
                System.TimeoutException => "TIMEOUT",
                ApplicationException => "APPLICATION_ERROR",
                
                // Generic fallback for any other exception
                _ => "INTERNAL_ERROR"
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to extract error code from exception {ExceptionType}", 
                exception.GetType().Name);
            return "INTERNAL_ERROR"; // Safe fallback
        }
    }

    /// <summary>
    /// Creates a safe error message from an exception, preventing sensitive information leakage
    /// while providing meaningful error communication. This enhanced version provides more
    /// comprehensive exception type mapping for better user experience.
    /// </summary>
    /// <param name="exception">The exception to create a safe message from</param>
    /// <returns>A safe error message appropriate for API response</returns>
    /// <remarks>
    /// This enhanced safe message strategy provides more comprehensive exception mapping
    /// while maintaining security principles that prevent information disclosure. The method
    /// balances providing helpful error information with protecting sensitive system details.
    /// </remarks>
    private static string GetSafeErrorMessage(Exception exception)
    {
        return exception switch
        {
            ArgumentException => "Invalid request parameters",
            InvalidOperationException => "Operation cannot be completed at this time",
            NotSupportedException => "Requested operation is not supported",
            System.TimeoutException => "Request timed out",
            UnauthorizedAccessException => "Access denied",
            ApplicationException => "Application error occurred",
            _ => "An unexpected error occurred" // Generic message for unknown exceptions
        };
    }

}