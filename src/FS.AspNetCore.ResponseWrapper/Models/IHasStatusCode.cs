namespace FS.AspNetCore.ResponseWrapper.Models;

/// <summary>
/// Supplies the envelope's application-specific <c>statusCode</c> (not the HTTP status) from the returned object: when
/// the root object of a wrapped success response implements this interface, its <see cref="StatusCode"/> becomes
/// <c>ApiResponse&lt;T&gt;.StatusCode</c>.
/// </summary>
/// <remarks>
/// <para>
/// Only the <b>root</b> object is inspected (the value an action or endpoint returns, or the value of a
/// <c>Result&lt;T&gt;</c>); nested objects and list items are not. The value is <b>copied</b>: the property stays in
/// <c>data</c> as the serializer writes it (add <c>[JsonIgnore]</c> to keep it out of <c>data</c>). Precedence, highest
/// first: <c>Result.With*()</c>, <c>IResponseContext</c>, this interface. Applies to success envelopes only.
/// </para>
/// </remarks>
public interface IHasStatusCode
{
    /// <summary>
    /// Gets the application-specific status code for this response object.
    /// This code provides semantic meaning about the operation outcome and any
    /// required next steps for the API consumer.
    /// </summary>
    /// <value>
    /// A string representing the status code, or null if no specific status applies.
    /// The format and values are determined by the implementing application's requirements.
    /// </value>
    string? StatusCode { get; }
}