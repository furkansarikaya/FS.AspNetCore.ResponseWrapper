using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;
using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Processors;
using Microsoft.Extensions.DependencyInjection;
using NSwag.Generation.AspNetCore;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag;

/// <summary>Registration of the ResponseWrapper NSwag integration.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Configures the NSwag integration (<see cref="ResponseWrapperOpenApiOptions"/>). Safe to call more than once:
    /// every call adds its configuration to the same options. Pair it with
    /// <see cref="AddResponseWrapper(AspNetCoreOpenApiDocumentGeneratorSettings, IServiceProvider)"/> inside
    /// <c>AddOpenApiDocument((settings, services) =&gt; ...)</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional configuration.</param>
    /// <returns>The same <paramref name="services"/>.</returns>
    public static IServiceCollection AddResponseWrapperNSwag(
        this IServiceCollection services,
        Action<ResponseWrapperOpenApiOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = services.AddOptions<ResponseWrapperOpenApiOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        return services;
    }

    /// <summary>
    /// Documents the ResponseWrapper envelope in the NSwag document built from <paramref name="settings"/>.
    /// Call it from the <c>(settings, services)</c> overload of <c>AddOpenApiDocument</c>; the application's
    /// <c>ResponseWrapperOptions</c> are read from <paramref name="services"/> while the document is generated.
    /// Adding it twice to the same settings has no extra effect.
    /// </summary>
    /// <param name="settings">The document generator settings.</param>
    /// <param name="services">The application's service provider, as passed to <c>AddOpenApiDocument</c>.</param>
    /// <returns>The same <paramref name="settings"/>.</returns>
    public static AspNetCoreOpenApiDocumentGeneratorSettings AddResponseWrapper(
        this AspNetCoreOpenApiDocumentGeneratorSettings settings,
        IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(services);

        if (!settings.OperationProcessors.Any(p => p is ResponseWrapperOperationProcessor))
        {
            settings.OperationProcessors.Add(new ResponseWrapperOperationProcessor(services));
        }

        if (!settings.DocumentProcessors.Any(p => p is ComponentPruner))
        {
            settings.DocumentProcessors.Add(new ComponentPruner());
        }

        return settings;
    }
}
