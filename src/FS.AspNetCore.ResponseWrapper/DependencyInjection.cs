using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Middlewares;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper;

/// <summary>
/// Registers ResponseWrapper services.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds ResponseWrapper: the MVC envelope filter, the minimal API filter (opt in per endpoint or group with
    /// <c>.WithResponseWrapper()</c>), per-request <see cref="IResponseContext"/>, metadata
    /// building and the exception handler (activate it with <c>app.UseExceptionHandler()</c>). Safe to call more than once; later calls only add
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
        services.TryAddSingleton<ErrorRegistry>();
        services.TryAddSingleton<ErrorResponseWriter>();
        services.TryAddSingleton<ApiResponseWrapperFilter>();
        services.TryAddSingleton<ResponseWrapperEndpointFilter>();
        services.TryAddSingleton<ResultResponseWriter>();
        services.AddExceptionHandler<ResponseWrapperExceptionHandler>();

        // app.UseExceptionHandler() without options requires IProblemDetailsService; it also writes the response
        // when the ResponseWrapper handler declines (error wrapping disabled, excluded path) and backs the
        // ProblemDetails error format.
        services.AddProblemDetails();
#pragma warning disable CS0618 // The obsolete middleware stays resolvable until it is removed.
        services.TryAddSingleton(sp => new GlobalExceptionHandlingMiddleware(
            sp.GetRequiredService<IOptions<ResponseWrapperOptions>>(),
            sp.GetRequiredService<ResponseMetadataBuilder>(),
            sp.GetRequiredService<ErrorResponseWriter>(),
            sp.GetRequiredService<ILogger<GlobalExceptionHandlingMiddleware>>()));
#pragma warning restore CS0618

        // Runs before [ApiController]'s client-error filter (order -2000), so body-less results such as NotFound()
        // get the configured message instead of a generic ProblemDetails title.
        services.Configure<MvcOptions>(mvc => mvc.Filters.AddService<ApiResponseWrapperFilter>(ApiResponseWrapperFilter.FilterOrder));

        return services;
    }

    /// <summary>Marks that ResponseWrapper's core services are registered.</summary>
    private sealed class ResponseWrapperMarker;
}
