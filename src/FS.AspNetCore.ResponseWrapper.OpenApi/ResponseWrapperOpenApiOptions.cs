namespace FS.AspNetCore.ResponseWrapper.OpenApi;

/// <summary>
/// Options of the ResponseWrapper OpenAPI integration. The same options exist, with the same names, in the
/// Swashbuckle and NSwag integrations. Which operations are wrapped, excluded paths and types, success/error wrapping
/// and the error format come from <c>ResponseWrapperOptions</c>; they are not repeated here.
/// </summary>
public sealed class ResponseWrapperOpenApiOptions
{
    /// <summary>
    /// Adds a <c>500</c> response with the error schema to every wrapped operation that does not declare one, because
    /// the exception handler writes it for any unhandled exception. Default: <see langword="true"/>.
    /// Has no effect while <c>ResponseWrapperOptions.WrapErrorResponses</c> is off.
    /// </summary>
    public bool DocumentServerError { get; set; } = true;
}
