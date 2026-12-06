namespace FS.AspNetCore.ResponseWrapper.Endpoints;

/// <summary>
/// Endpoint metadata marking a minimal API endpoint whose responses ResponseWrapper writes as envelopes.
/// Added by <c>.WithResponseWrapper()</c> and by endpoints that return <c>Result</c> / <c>Result&lt;T&gt;</c>.
/// </summary>
/// <remarks>
/// Do not test for this marker directly to decide whether an endpoint is wrapped: MVC actions are wrapped by other
/// rules, and <c>[SkipApiResponseWrapper]</c> wins over the marker. Use
/// <see cref="ResponseWrapperEndpoints.IsWrapped(IEnumerable{object}, Models.ResponseWrapperOptions)"/>.
/// The marker carries no response type metadata on purpose: OpenAPI integrations describe the envelope around the
/// endpoint's own declared response types, so a group-level marker never fights them.
/// </remarks>
public sealed class ResponseWrapperEndpointMetadata
{
    private ResponseWrapperEndpointMetadata()
    {
    }

    /// <summary>The single instance; the marker has no state.</summary>
    public static ResponseWrapperEndpointMetadata Instance { get; } = new();
}
