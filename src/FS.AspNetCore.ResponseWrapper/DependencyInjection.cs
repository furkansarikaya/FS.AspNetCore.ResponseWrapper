using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Middlewares;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper;

/// <summary>
/// Registers ResponseWrapper services.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds ResponseWrapper: the MVC envelope filter, per-request <see cref="IResponseContext"/>, metadata
    /// building and the exception handling middleware. Safe to call more than once; later calls only add
    /// configuration. Options can also be configured with <c>services.Configure&lt;ResponseWrapperOptions&gt;</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configureOptions">Configures wrapping behavior.</param>
    /// <param name="configureErrorMessages">Configures user-facing error messages.</param>
    public static IServiceCollection AddResponseWrapper(
        this IServiceCollection services,
        Action<ResponseWrapperOptions>? configureOptions = null,
        Action<ErrorMessageConfiguration>? configureErrorMessages = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var wrapperOptions = services.AddOptions<ResponseWrapperOptions>().ValidateOnStart();
        if (configureOptions is not null)
        {
            wrapperOptions.Configure(configureOptions);
        }

        var errorOptions = services.AddOptions<ErrorMessageConfiguration>();
        if (configureErrorMessages is not null)
        {
            errorOptions.Configure(configureErrorMessages);
        }

        if (services.Any(d => d.ServiceType == typeof(ResponseWrapperMarker)))
        {
            return services;
        }

        services.AddSingleton<ResponseWrapperMarker>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<ResponseWrapperOptions>, ResponseWrapperOptionsValidator>());

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<ResponseWrapperOptions>>().Value);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<ErrorMessageConfiguration>>().Value);

        services.TryAddScoped<IResponseContext, ResponseContext>();
        services.TryAddSingleton<ResponseMetadataBuilder>();
        services.TryAddSingleton<PaginationResolver>();
        services.TryAddSingleton<EnvelopeComposer>();
        services.TryAddSingleton<ApiResponseWrapperFilter>();
        services.TryAddSingleton(sp => new GlobalExceptionHandlingMiddleware(
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<GlobalExceptionHandlingMiddleware>>(),
            sp.GetRequiredService<IOptions<ResponseWrapperOptions>>(),
            sp.GetRequiredService<ErrorMessageConfiguration>(),
            sp.GetRequiredService<ResponseMetadataBuilder>()));

        services.Configure<MvcOptions>(mvc => mvc.Filters.AddService<ApiResponseWrapperFilter>());

        return services;
    }

    /// <summary>Marks that ResponseWrapper's core services are registered.</summary>
    private sealed class ResponseWrapperMarker;
}
