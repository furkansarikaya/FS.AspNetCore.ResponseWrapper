using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle;

/// <summary>Registers the ResponseWrapper integration with Swashbuckle.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Makes every generated Swagger document describe what ResponseWrapper really sends: the typed success envelope,
    /// the shared error envelope (or ProblemDetails) and the metadata and pagination schemas.
    /// Call it next to <c>AddResponseWrapper()</c> and <c>AddSwaggerGen()</c>; the order does not matter and calling
    /// it more than once is safe (the configuration actions accumulate).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional add-on options.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddResponseWrapperSwashbuckle(
        this IServiceCollection services,
        Action<ResponseWrapperOpenApiOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = services.AddOptions<ResponseWrapperOpenApiOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IConfigureOptions<SwaggerGenOptions>, ConfigureSwaggerGen>());
        return services;
    }
}
