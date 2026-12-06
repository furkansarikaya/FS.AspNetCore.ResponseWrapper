namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag;

/// <summary>
/// Options of the NSwag integration. What the envelope looks like (which operations are wrapped, the error format,
/// excluded paths and types) is read from <c>ResponseWrapperOptions</c>; these options only cover documentation.
/// </summary>
public sealed class ResponseWrapperOpenApiOptions
{
    /// <summary>
    /// Adds a <c>500</c> response with the shared error schema to every wrapped operation that does not declare one,
    /// because the exception handler turns any unhandled exception into that response. Default: <c>true</c>.
    /// </summary>
    public bool DocumentServerError { get; set; } = true;
}
