using System.Runtime.CompilerServices;
using FS.AspNetCore.ResponseWrapper.OpenApi.Internal;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.OpenApi;

/// <summary>
/// Registers the ResponseWrapper transformers with Microsoft.AspNetCore.OpenApi, so generated documents describe the
/// <c>ApiResponse</c> envelope the runtime actually writes.
/// </summary>
public static class ResponseWrapperOpenApiExtensions
{
    private static readonly ConditionalWeakTable<OpenApiOptions, object> Registered = [];

    /// <summary>
    /// Adds the ResponseWrapper transformers to every OpenAPI document registered with <c>AddOpenApi(...)</c>,
    /// whatever its name. Safe to call more than once; <paramref name="configure"/> calls accumulate.
    /// </summary>
    /// <remarks>Requires <c>services.AddResponseWrapper()</c>, whose options decide which operations are wrapped.</remarks>
    public static IServiceCollection AddResponseWrapperOpenApi(
        this IServiceCollection services,
        Action<ResponseWrapperOpenApiOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = services.AddOptions<ResponseWrapperOpenApiOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        if (services.Any(d => d.ServiceType == typeof(ResponseWrapperOpenApiMarker)))
        {
            return services;
        }

        services.AddSingleton<ResponseWrapperOpenApiMarker>();
        services.ConfigureAll<OpenApiOptions>(openApi => openApi.AddResponseWrapper());
        return services;
    }

    /// <summary>
    /// Adds the ResponseWrapper transformers to one OpenAPI document:
    /// <c>services.AddOpenApi("v2", options => options.AddResponseWrapper())</c>.
    /// Adding them twice to the same document has no further effect. Options come from
    /// <see cref="AddResponseWrapperOpenApi"/> when it is called, defaults otherwise.
    /// </summary>
    public static OpenApiOptions AddResponseWrapper(this OpenApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (Registered.TryAdd(options, Registered))
        {
            options.AddOperationTransformer(EnvelopeOperationTransformer.Instance);
            options.AddDocumentTransformer(EnvelopeDocumentTransformer.Instance);
        }

        return options;
    }

    private sealed class ResponseWrapperOpenApiMarker;
}
