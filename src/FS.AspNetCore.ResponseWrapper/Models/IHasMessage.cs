namespace FS.AspNetCore.ResponseWrapper.Models;

/// <summary>
/// Supplies the envelope's <c>message</c> from the returned object: when the root object of a wrapped success
/// response implements this interface, its <see cref="Message"/> becomes <c>ApiResponse&lt;T&gt;.Message</c>.
/// </summary>
/// <remarks>
/// <para>
/// Only the <b>root</b> object is inspected (the value an action or endpoint returns, or the value of a
/// <c>Result&lt;T&gt;</c>); nested objects and list items are not. The value is <b>copied</b>: the property stays in
/// <c>data</c> as the serializer writes it (add <c>[JsonIgnore]</c> to keep it out of <c>data</c>). Precedence, highest
/// first: <c>Result.With*()</c>, <c>IResponseContext</c>, this interface. Applies to success envelopes only.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// public class UserRegistrationResult : IHasStatusCode, IHasMessage, IHasMetadata
/// {
///     public int UserId { get; set; }
///     public string Email { get; set; }
///     
///     public string StatusCode { get; set; } = "EMAIL_VERIFICATION_REQUIRED";
///     public string Message { get; set; } = "Account created successfully. Please verify your email.";
///     
///     public Dictionary&lt;string, object&gt; Metadata { get; set; } = new()
///     {
///         { "verificationSentTo", "user@example.com" },
///         { "canResend", true }
///     };
/// }
/// </code>
/// </example>
public interface IHasMessage
{
    /// <summary>
    /// Gets the human-readable message describing the operation outcome.
    /// This message provides context about the operation result and can be displayed
    /// directly to users or used for logging and debugging purposes.
    /// </summary>
    /// <value>
    /// A descriptive message about the operation result, or null if no specific message is needed.
    /// The message should be suitable for user display and provide clear, actionable information
    /// about the operation outcome.
    /// </value>
    /// <remarks>
    /// The message property serves as the primary human-readable communication channel between
    /// the API and its consumers. Understanding its role and best practices helps ensure
    /// effective user communication:
    /// 
    /// **User-Friendly Language**: Messages should use clear, non-technical language that
    /// users can understand and act upon. Avoid technical jargon or internal system details
    /// that don't help users understand what happened or what they need to do next.
    /// 
    /// **Actionable Information**: When possible, messages should include guidance about
    /// next steps or actions users can take. For example, "Please check your email to verify
    /// your account" is more helpful than "Verification required".
    /// 
    /// **Contextual Relevance**: Messages should provide appropriate context for the operation
    /// that was performed. Success messages might confirm what was accomplished, while error
    /// messages should explain what went wrong and how to resolve it.
    /// 
    /// **Localization Readiness**: While the ResponseWrapper framework doesn't handle
    /// localization directly, message content should be structured in a way that supports
    /// localization efforts, such as avoiding concatenated strings or embedded variables
    /// that might not translate well.
    /// 
    /// **Consistency**: Messages should follow consistent patterns and terminology across
    /// the application to provide a cohesive user experience and reduce confusion.
    /// </remarks>
    string? Message { get; }
}