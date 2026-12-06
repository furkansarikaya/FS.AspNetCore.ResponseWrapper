namespace FS.AspNetCore.ResponseWrapper.Models;

/// <summary>
/// Adds entries to the envelope's <c>metadata.additional</c> from the returned object: when the root object of a
/// wrapped success response implements this interface, the entries of <see cref="Metadata"/> are merged into
/// <c>metadata.additional</c>.
/// </summary>
/// <remarks>
/// <para>
/// Only the <b>root</b> object is inspected (the value an action or endpoint returns, or the value of a
/// <c>Result&lt;T&gt;</c>); nested objects and list items are not. The value is <b>copied</b>: the property stays in
/// <c>data</c> as the serializer writes it (add <c>[JsonIgnore]</c> to keep it out of <c>data</c>). On a key collision
/// the higher-precedence source wins: <c>Result.WithMetadata()</c>, then <c>IResponseContext.Metadata</c>, then this
/// interface. Applies to success envelopes only.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// public class RegisterNextStepDto : IHasStatusCode, IHasMetadata
/// {
///     public string StatusCode { get; set; } = "VERIFY_2FA";
///     public string Message { get; set; } = "Please enter the 2FA code sent to your device.";
///     
///     public Dictionary&lt;string, object&gt; Metadata { get; set; } = new()
///     {
///         { "verificationType", "2fa" },
///         { "canResend", true },
///         { "resendCooldown", 30 }
///     };
/// }
/// </code>
/// </example>
public interface IHasMetadata
{
    /// <summary>
    /// Gets the custom metadata dictionary containing application-specific information
    /// that should be included in the response metadata structure.
    /// </summary>
    /// <value>
    /// A dictionary containing custom metadata key-value pairs, or null if no custom
    /// metadata is available. The keys should be descriptive strings, and values
    /// can be any serializable object type.
    /// </value>
    /// <remarks>
    /// The metadata dictionary provides a flexible way to include custom information
    /// in API responses that goes beyond the standard business data and system metadata.
    /// 
    /// **Key Naming Conventions**: Use descriptive, camelCase key names that clearly
    /// indicate the purpose of the metadata. Keys are written as given under <c>metadata.additional</c>; they never
    /// replace standard metadata fields such as <c>requestId</c> or <c>timestamp</c>.
    /// 
    /// **Value Types**: Values can be any type that can be serialized to JSON, including
    /// primitives, objects, arrays, and nested structures. Consider the client's ability
    /// to process complex structures when designing metadata values.
    /// 
    /// **Performance Considerations**: Keep metadata reasonably sized since it's included
    /// in every response. Large or complex metadata structures can impact response size
    /// and serialization performance.
    /// 
    /// **Null Handling**: Returning null or an empty dictionary is acceptable and will
    /// result in no custom metadata being added to the response.
    /// </remarks>
    Dictionary<string, object>? Metadata { get; }
}