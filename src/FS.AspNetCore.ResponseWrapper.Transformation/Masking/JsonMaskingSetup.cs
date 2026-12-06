using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Options;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Masking;

/// <summary>
/// Adds <see cref="MaskingContractModifier"/> to the host's JSON options for MVC and Minimal APIs. Post-configuration runs
/// after the application's own <c>Configure</c> calls, so a resolver the application sets (a source-generated context, for
/// example) is wrapped instead of replacing the modifier.
/// </summary>
internal sealed class JsonMaskingSetup(MaskingContractModifier modifier)
    : IPostConfigureOptions<MvcJsonOptions>, IPostConfigureOptions<HttpJsonOptions>
{
    public void PostConfigure(string? name, MvcJsonOptions options) => Apply(options.JsonSerializerOptions);

    public void PostConfigure(string? name, HttpJsonOptions options) => Apply(options.SerializerOptions);

    private void Apply(JsonSerializerOptions options) =>
        options.TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(modifier.Modify);
}
