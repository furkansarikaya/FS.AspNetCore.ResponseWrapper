namespace FS.AspNetCore.ResponseWrapper.Models;

/// <summary>Shape of error responses written by ResponseWrapper.</summary>
public enum ErrorResponseFormat
{
    /// <summary>The <see cref="ApiResponse{T}"/> envelope with <c>success: false</c>.</summary>
    Envelope,

    /// <summary>
    /// RFC 9457 ProblemDetails (<c>application/problem+json</c>) with the extensions <c>code</c>, <c>requestId</c>,
    /// <c>correlationId</c> and <c>errors</c>.
    /// </summary>
    ProblemDetails,
}
