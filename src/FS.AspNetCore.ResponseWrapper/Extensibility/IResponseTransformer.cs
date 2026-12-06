using Microsoft.AspNetCore.Http;

namespace FS.AspNetCore.ResponseWrapper.Extensibility;

/// <summary>
/// Defines a contract for transforming response data before it is wrapped in an API response.
/// Extension packages (Transformation, FieldSelection, etc.) implement this interface to modify,
/// filter, or reshape response data based on request parameters or business logic.
/// </summary>
/// <remarks>
/// <para>
/// The IResponseTransformer interface provides a pre-wrapping hook that allows modification
/// of response data before the ResponseWrapper filter processes it. This is useful for scenarios
/// like field filtering (sparse fieldsets), case conversion, data masking, or dynamic data shaping.
/// </para>
///
/// <para><strong>Execution Timing:</strong></para>
/// <para>
/// Transformers execute BEFORE the response is wrapped, allowing them to modify the actual data
/// that will be included in the ApiResponse.Data property. This is in contrast to enrichers,
/// which run after wrapping and can only add metadata or headers.
/// </para>
///
/// <para><strong>Transformation Pipeline:</strong></para>
/// <para>
/// Multiple transformers can be registered and will execute in registration order. Each transformer
/// receives the output of the previous transformer, creating a transformation pipeline. Transformers
/// should use <see cref="CanTransform"/> to determine if they should process a given response type.
/// </para>
///
/// <para><strong>Common Use Cases:</strong></para>
/// <list type="bullet">
/// <item><description>Sparse fieldsets: Filter response to include only requested fields (e.g., ?fields=id,name)</description></item>
/// <item><description>Case conversion: Transform property names (camelCase, snake_case, PascalCase)</description></item>
/// <item><description>Data masking: Redact or mask sensitive fields based on user permissions</description></item>
/// <item><description>Null handling: Remove null properties or convert them to default values</description></item>
/// <item><description>Localization: Transform enum values or messages to user's language</description></item>
/// <item><description>Data flattening: Reshape nested objects into flat structures</description></item>
/// </list>
///
/// <para><strong>Thread Safety:</strong></para>
/// <para>
/// Implementations must be thread-safe as transformers are registered as singletons and may be
/// invoked concurrently across multiple requests. Avoid using instance state.
/// </para>
///
/// <para><strong>Performance Considerations:</strong></para>
/// <para>
/// Transformers execute in the response pipeline and can impact response times, especially
/// for large payloads. Consider:
/// </para>
/// <list type="bullet">
/// <item><description>Using efficient serialization/deserialization approaches</description></item>
/// <item><description>Caching transformation schemas per endpoint</description></item>
/// <item><description>Short-circuiting when transformation is not needed</description></item>
/// <item><description>Avoiding reflection when possible</description></item>
/// </list>
/// </remarks>
/// <example>
/// <code>
/// public class FieldFilterTransformer : IResponseTransformer
/// {
///     public bool CanTransform(Type responseType) => true;
///
///     public object Transform(object data, HttpContext context)
///     {
///         // Check for ?fields= query parameter
///         if (!context.Request.Query.TryGetValue("fields", out var fieldsParam))
///             return data;
///
///         var requestedFields = fieldsParam.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries);
///         if (requestedFields.Length == 0)
///             return data;
///
///         // Serialize to JSON element for easy manipulation
///         var jsonElement = JsonSerializer.SerializeToElement(data);
///         var filtered = new Dictionary&lt;string, JsonElement&gt;();
///
///         foreach (var field in requestedFields)
///         {
///             if (jsonElement.TryGetProperty(field, out var value))
///             {
///                 filtered[field] = value;
///             }
///         }
///
///         return filtered;
///     }
/// }
///
/// // Register in Startup/Program.cs
/// services.AddResponseWrapper(options =>
/// {
///     options.ResponseTransformers.Add(new FieldFilterTransformer());
/// });
/// </code>
/// </example>
public interface IResponseTransformer
{
    /// <summary>
    /// Determines whether this transformer can process the specified response type.
    /// </summary>
    /// <param name="responseType">
    /// The runtime type of the current data: the value the endpoint returned, the output of an earlier transformer, or
    /// (in the <see cref="ResponseTransformerStage.AfterPagination"/> stage) a <see cref="Models.Paging.CleanPagedResult{T}"/>.
    /// Never the wrapped ApiResponse type.
    /// </param>
    /// <returns>
    /// <c>true</c> if this transformer can process the given type; otherwise, <c>false</c>.
    /// When multiple transformers are registered, only those returning <c>true</c> will
    /// be invoked for a given response.
    /// </returns>
    /// <remarks>
    /// <para><strong>Type Checking Strategies:</strong></para>
    /// <list type="bullet">
    /// <item><description>
    /// Return <c>true</c> to transform all responses (least selective, most flexible)
    /// </description></item>
    /// <item><description>
    /// Check for specific types: <c>responseType == typeof(MyDto)</c>
    /// </description></item>
    /// <item><description>
    /// Check for interface implementation: <c>typeof(ITransformable).IsAssignableFrom(responseType)</c>
    /// </description></item>
    /// <item><description>
    /// Check for generic types: <c>responseType.IsGenericType &amp;&amp; responseType.GetGenericTypeDefinition() == typeof(List&lt;&gt;)</c>
    /// </description></item>
    /// <item><description>
    /// Exclude specific types: <c>responseType != typeof(FileResult)</c>
    /// </description></item>
    /// </list>
    ///
    /// <para><strong>Performance Tip:</strong></para>
    /// <para>
    /// This method is called for every response, so it should be fast. Avoid expensive
    /// reflection operations or I/O. Cache type checks if needed.
    /// </para>
    /// </remarks>
    bool CanTransform(Type responseType);

    /// <summary>
    /// Transforms the response data according to the transformer's logic.
    /// </summary>
    /// <param name="data">
    /// The current response data (see <see cref="CanTransform"/>). This can be any
    /// object type (DTO, entity, collection, primitive, etc.); it is never <c>null</c>: transformers do not run for a
    /// <c>null</c> value.
    /// </param>
    /// <param name="context">
    /// The HTTP context for the current request. Use this to:
    /// <list type="bullet">
    /// <item><description>Read query parameters via <c>context.Request.Query</c></description></item>
    /// <item><description>Check request headers via <c>context.Request.Headers</c></description></item>
    /// <item><description>Access route data via <c>context.Request.RouteValues</c></description></item>
    /// <item><description>Get endpoint metadata via <c>context.GetEndpoint()</c></description></item>
    /// <item><description>Retrieve services via <c>context.RequestServices</c></description></item>
    /// </list>
    /// </param>
    /// <returns>
    /// The transformed data. This can be:
    /// <list type="bullet">
    /// <item><description>The same instance if no transformation is needed</description></item>
    /// <item><description>A modified copy of the original data</description></item>
    /// <item><description>A completely different object or structure</description></item>
    /// </list>
    /// Never <c>null</c>: the next transformer receives the result.
    /// The returned object will be serialized and included in ApiResponse.Data.
    /// </returns>
    /// <remarks>
    /// <para><strong>Transformation Guidelines:</strong></para>
    /// <list type="bullet">
    /// <item><description>
    /// Return the original data unchanged if transformation is not needed for the current request.
    /// This is more efficient than creating a copy.
    /// </description></item>
    /// <item><description>
    /// Return a value for every input; to drop the data, return an empty object or collection.
    /// </description></item>
    /// <item><description>
    /// Preserve the semantic meaning of the data. Don't transform in ways that would
    /// break client assumptions about the data structure.
    /// </description></item>
    /// <item><description>
    /// Use immutable transformations when possible to avoid side effects.
    /// </description></item>
    /// <item><description>
    /// Document the transformation behavior clearly for API consumers.
    /// </description></item>
    /// </list>
    ///
    /// <para><strong>Error Handling:</strong></para>
    /// <para>
    /// If transformation fails, the transformer can:
    /// </para>
    /// <list type="bullet">
    /// <item><description>Throw an exception (will result in error response to client)</description></item>
    /// <item><description>Return the original data (graceful degradation)</description></item>
    /// <item><description>Return an empty structure (fail-safe)</description></item>
    /// <item><description>Log the error and return a partial transformation</description></item>
    /// </list>
    ///
    /// <para><strong>Security Considerations:</strong></para>
    /// <para>
    /// Be cautious when using user input (query parameters, headers) to drive transformation
    /// logic. Validate and sanitize all inputs to prevent injection attacks or unintended
    /// data exposure. Consider implementing allowlists for permitted transformations.
    /// </para>
    /// </remarks>
    object Transform(object data, HttpContext context);

    /// <summary>
    /// Transforms <paramref name="data"/> knowing the type it is serialized as. ResponseWrapper calls this overload; the
    /// default implementation calls <see cref="Transform(object, HttpContext)"/>.
    /// </summary>
    /// <param name="data">The data to transform.</param>
    /// <param name="dataType">
    /// The type <paramref name="data"/> is written as: its declared type when that type has a polymorphic JSON contract
    /// (so a type discriminator such as <c>$type</c> is written), otherwise its runtime type. A transformer that
    /// serializes the data itself should use this type rather than <c>data.GetType()</c>.
    /// </param>
    /// <param name="context">The current request.</param>
    /// <returns>The transformed data.</returns>
    object Transform(object data, Type dataType, HttpContext context) => Transform(data, context);

    /// <summary>
    /// When the transformer runs. <see cref="ResponseTransformerStage.BeforePagination"/> (default) sees the value the
    /// endpoint returned; <see cref="ResponseTransformerStage.AfterPagination"/> sees a page as its
    /// <see cref="Models.Paging.CleanPagedResult{T}"/> (the future <c>data</c>), after <c>metadata.pagination</c> was taken.
    /// </summary>
    ResponseTransformerStage Stage => ResponseTransformerStage.BeforePagination;
}

/// <summary>When an <see cref="IResponseTransformer"/> runs relative to pagination resolution.</summary>
public enum ResponseTransformerStage
{
    /// <summary>Before pagination resolution: the transformer sees the endpoint's value and may produce a page.</summary>
    BeforePagination = 0,

    /// <summary>
    /// After pagination resolution: a page arrives as <see cref="Models.Paging.CleanPagedResult{T}"/>; other values arrive
    /// as returned (after the <see cref="BeforePagination"/> transformers). Use it to reshape what becomes <c>data</c>
    /// without breaking <c>metadata.pagination</c>.
    /// </summary>
    AfterPagination = 1,
}
