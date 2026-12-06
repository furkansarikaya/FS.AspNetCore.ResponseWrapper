using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Internal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper;

/// <summary>
/// Opts minimal API endpoints into (and out of) ResponseWrapper.
/// </summary>
public static class ResponseWrapperEndpointConventionBuilderExtensions
{
    /// <summary>
    /// Wraps the responses of the endpoint, or of every endpoint in the group, in the <c>ApiResponse&lt;T&gt;</c>
    /// envelope: returned objects and typed results with a value (<c>Ok&lt;T&gt;</c>, <c>Created&lt;T&gt;</c> with its
    /// <c>Location</c>, ...) become success envelopes with the original status; results with status ≥ 400
    /// (<c>ProblemHttpResult</c>, <c>ValidationProblem</c>, <c>NotFound</c>, <c>BadRequest&lt;T&gt;</c>, ...) become error
    /// responses in the configured format; <c>null</c> becomes 204. Files, streams, redirects, text and results
    /// without a value pass through. Exceptions are written by <c>app.UseExceptionHandler()</c>.
    /// </summary>
    /// <remarks>
    /// Requires <c>services.AddResponseWrapper()</c>. MVC actions are wrapped by the MVC filter, so applying this to
    /// controller endpoints changes nothing. Endpoints returning <c>Result</c> / <c>Result&lt;T&gt;</c> are written as
    /// envelopes with or without this call.
    /// </remarks>
    /// <exception cref="InvalidOperationException">At endpoint build time, when <c>AddResponseWrapper</c> was not called.</exception>
    public static TBuilder WithResponseWrapper<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.WithMetadata(ResponseWrapperEndpointMetadata.Instance);
        builder.AddEndpointFilterFactory(static (factoryContext, next) =>
        {
            var filter = factoryContext.ApplicationServices.GetService<ResponseWrapperEndpointFilter>()
                ?? throw new InvalidOperationException(
                    "WithResponseWrapper() requires ResponseWrapper services. Call services.AddResponseWrapper() at startup.");
            // Read once per endpoint when it is built: the declared type of a plain returned value.
            var returnType = ResponseWrapperEndpointFilter.DeclaredReturnType(factoryContext.MethodInfo);
            return context => filter.InvokeAsync(context, next, returnType);
        });
        return builder;
    }

    /// <summary>
    /// Excludes the endpoint from ResponseWrapper, also inside a group that uses <see cref="WithResponseWrapper{TBuilder}"/>.
    /// Same effect as <c>[SkipApiResponseWrapper]</c> on the handler.
    /// </summary>
    public static TBuilder SkipResponseWrapper<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new SkipApiResponseWrapperAttribute());
    }
}
