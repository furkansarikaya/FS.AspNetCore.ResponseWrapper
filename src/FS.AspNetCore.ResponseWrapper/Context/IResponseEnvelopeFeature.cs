using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;

namespace FS.AspNetCore.ResponseWrapper.Context;

/// <summary>
/// <c>HttpContext</c> feature that tells whether ResponseWrapper writes the response body as an
/// <see cref="ApiResponse{T}"/> envelope, for add-ons that must tell an envelope apart from a plain body that only looks
/// like one (for example a type in <see cref="ResponseWrapperOptions.ExcludedTypes"/> with a root <c>success</c> and
/// <c>metadata</c> of its own).
/// </summary>
/// <remarks>
/// <para>
/// ResponseWrapper sets <see cref="IsEnvelope"/> to <c>true</c> before the body is written when the body is an envelope:
/// one it composed (success or error) or an <see cref="ApiResponse{T}"/> a wrapped endpoint returned. It never sets it for
/// bodies it does not wrap: excluded paths and types, <c>[SkipApiResponseWrapper]</c>, endpoints that are not wrapped,
/// files, streams and ProblemDetails. Without such a body the feature may be absent.
/// </para>
/// <para>
/// Error envelopes written by the exception handler set it only on a feature that is already present (adding one there
/// costs an allocation on every failed request, and error responses are never cached).
/// </para>
/// <para>
/// When no feature is present, ResponseWrapper adds its own. An add-on that needs to act before the body is written (for
/// example to record the answer in a response header that a cache stores) sets its own implementation before the
/// endpoint runs; ResponseWrapper then calls its setter.
/// </para>
/// </remarks>
public interface IResponseEnvelopeFeature
{
    /// <summary>Whether the response body is an <see cref="ApiResponse{T}"/> envelope written by ResponseWrapper.</summary>
    bool IsEnvelope { get; set; }
}

/// <summary>Default <see cref="IResponseEnvelopeFeature"/>, added when the request has none.</summary>
internal sealed class ResponseEnvelopeFeature : IResponseEnvelopeFeature
{
    public bool IsEnvelope { get; set; }

    /// <summary>Records that the body of <paramref name="httpContext"/>'s response is an envelope.</summary>
    public static void Mark(HttpContext httpContext)
    {
        var features = httpContext.Features;
        var feature = features.Get<IResponseEnvelopeFeature>();
        if (feature is null)
        {
            feature = new ResponseEnvelopeFeature();
            features.Set(feature);
        }

        feature.IsEnvelope = true;
    }

    /// <summary>
    /// Like <see cref="Mark"/>, but only on a feature an add-on installed: used on paths where adding a feature would
    /// allocate for every request (after the exception handler).
    /// </summary>
    public static void MarkInstalled(HttpContext httpContext)
    {
        if (httpContext.Features.Get<IResponseEnvelopeFeature>() is { } feature)
        {
            feature.IsEnvelope = true;
        }
    }
}
