using FS.AspNetCore.ResponseWrapper.Caching.Internal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Caching;

/// <summary>Registers ResponseWrapper output caching.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds ASP.NET Core Output Caching (<c>AddOutputCache</c>) and the ResponseWrapper cache policies: the default
    /// policy <see cref="ResponseWrapperCaching.PolicyName"/> plus every policy added with
    /// <see cref="ResponseWrapperCachingOptions.AddPolicy"/>. The cache store is the registered <c>IOutputCacheStore</c>
    /// (in-memory unless the application registers another, e.g. <c>AddStackExchangeRedisOutputCache</c>).
    /// Activate it with <c>app.UseResponseWrapperCaching()</c>. Safe to call more than once; later calls only add configuration.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Configures caching.</param>
    public static IServiceCollection AddResponseWrapperCaching(
        this IServiceCollection services,
        Action<ResponseWrapperCachingOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = services.AddOptions<ResponseWrapperCachingOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        if (services.Any(d => d.ServiceType == typeof(ResponseWrapperCachingMarker)))
        {
            return services;
        }

        services.AddSingleton<ResponseWrapperCachingMarker>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddOutputCache();
        services.AddOptions<OutputCacheOptions>()
            .Configure<IOptions<ResponseWrapperCachingOptions>>(static (outputCache, caching) =>
            {
                outputCache.AddPolicy(ResponseWrapperCaching.PolicyName, new ResponseWrapperCachePolicy(caching.Value.DefaultPolicy));
                foreach (var (name, policy) in caching.Value.Policies)
                {
                    outputCache.AddPolicy(name, new ResponseWrapperCachePolicy(policy));
                }
            });

        return services;
    }

    /// <summary>
    /// Adds Output Caching wrapped by the ResponseWrapper layer that refreshes the request metadata of cached envelopes.
    /// Call it <b>instead of</b> <c>app.UseOutputCache()</c>: after <c>UseRouting</c>, <c>UseCors</c>,
    /// <c>UseAuthentication</c> and <c>UseAuthorization</c>, before the endpoints.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <exception cref="InvalidOperationException"><see cref="AddResponseWrapperCaching"/> was not called.</exception>
    public static IApplicationBuilder UseResponseWrapperCaching(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (app.ApplicationServices.GetService<ResponseWrapperCachingMarker>() is null)
        {
            throw new InvalidOperationException(
                "ResponseWrapper caching services are missing: call services.AddResponseWrapperCaching() before app.UseResponseWrapperCaching().");
        }

        app.UseMiddleware<ResponseWrapperCachingMiddleware>();
        return app.UseOutputCache();
    }
}
