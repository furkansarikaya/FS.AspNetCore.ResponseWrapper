namespace FS.AspNetCore.ResponseWrapper.Errors;

/// <summary>
/// Category of an <see cref="Error"/>. Each category maps to an HTTP status code; the defaults can be changed
/// with <c>ResponseWrapperOptions.MapErrorType</c>.
/// </summary>
public enum ErrorType
{
    /// <summary>Unexpected failure. Default: 500, code <c>INTERNAL_ERROR</c>.</summary>
    Failure,

    /// <summary>Invalid input, optionally with field-level errors. Default: 400, code <c>VALIDATION_ERROR</c>.</summary>
    Validation,

    /// <summary>Malformed or unacceptable request. Default: 400, code <c>BAD_REQUEST</c>.</summary>
    BadRequest,

    /// <summary>The resource does not exist. Default: 404, code <c>NOT_FOUND</c>.</summary>
    NotFound,

    /// <summary>The request conflicts with the current state. Default: 409, code <c>CONFLICT</c>.</summary>
    Conflict,

    /// <summary>Authentication is required. Default: 401, code <c>UNAUTHORIZED</c>.</summary>
    Unauthorized,

    /// <summary>The caller is not allowed to do this. Default: 403, code <c>FORBIDDEN</c>.</summary>
    Forbidden,

    /// <summary>Rate limit exceeded. Default: 429, code <c>TOO_MANY_REQUESTS</c>.</summary>
    TooManyRequests,

    /// <summary>The operation timed out. Default: 408, code <c>TIMEOUT</c>.</summary>
    Timeout,

    /// <summary>A dependency is unavailable. Default: 503, code <c>SERVICE_UNAVAILABLE</c>.</summary>
    Unavailable,
}
