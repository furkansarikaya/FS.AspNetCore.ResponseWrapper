namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle;

/// <summary>
/// Options of the Swashbuckle integration. Which operations are wrapped, and how, always comes from
/// <c>ResponseWrapperOptions</c>; these options only control what the add-on adds to the document.
/// </summary>
public sealed class ResponseWrapperOpenApiOptions
{
    /// <summary>
    /// Adds a <c>500</c> response with the error schema to every wrapped operation that does not declare one.
    /// Ignored when <c>ResponseWrapperOptions.WrapErrorResponses</c> is <c>false</c>, because the framework then
    /// answers errors itself. Default <c>true</c>.
    /// </summary>
    public bool DocumentServerError { get; set; } = true;
}
