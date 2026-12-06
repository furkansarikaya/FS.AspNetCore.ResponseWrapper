using FS.AspNetCore.ResponseWrapper.Caching;
using FS.AspNetCore.ResponseWrapper.Transformation;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Extensions;

/// <summary>One-call setup of ResponseWrapper with its optional add-ons.</summary>
public static class DependencyInjection
{
    private const string PipelineMarkerKey = "FS.AspNetCore.ResponseWrapper.Extensions.PipelineConfigured";

    /// <summary>
    /// Registers the core wrapper and the add-ons the <paramref name="preset"/> selects: Minimal = core only,
    /// Standard = core + <c>[Mask]</c> masking, Full = Standard + <c>?fields=</c> field selection + the output caching policy.
    /// Pair it with <see cref="UseResponseWrapperDefaults"/>. Safe to call more than once: every call adds its
    /// configuration and enables what it selects; nothing is registered twice and nothing is disabled.
    /// </summary>
    /// <remarks>
    /// Distributed caching: the cache store is whatever <c>IOutputCacheStore</c> the application registers, for example
    /// <c>services.AddStackExchangeRedisOutputCache(...)</c> (package <c>Microsoft.AspNetCore.OutputCaching.StackExchangeRedis</c>).
    /// This package depends on no store, exporter or OpenAPI UI. Telemetry is built into the core package: add the
    /// OpenTelemetry SDK and <c>AddAspNetCoreInstrumentation()</c> in the application.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="preset">The starting configuration.</param>
    /// <param name="configure">Overrides the preset's choices and configures the individual packages.</param>
    /// <example>
    /// <code>
    /// builder.Services.AddControllers();
    /// builder.Services.AddResponseWrapperDefaults(ResponseWrapperPreset.Full, o =&gt;
    ///     o.ConfigureCaching(c =&gt; c.DefaultPolicy.Expiration = TimeSpan.FromMinutes(5)));
    ///
    /// var app = builder.Build();
    /// app.UseAuthentication();
    /// app.UseAuthorization();
    /// app.UseResponseWrapperDefaults();
    /// app.MapControllers();
    /// </code>
    /// </example>
    public static IServiceCollection AddResponseWrapperDefaults(
        this IServiceCollection services,
        ResponseWrapperPreset preset = ResponseWrapperPreset.Standard,
        Action<ResponseWrapperDefaultsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = ResponseWrapperDefaultsOptions.For(preset);
        configure?.Invoke(options);

        var state = GetOrAddState(services);
        services.AddResponseWrapper(options.ApplyWrapper);

        if (options.TransformationEnabled)
        {
            services.AddResponseWrapperTransformation(options.ApplyTransformation);
        }

        if (options.EnableCaching)
        {
            services.AddResponseWrapperCaching(options.ApplyCaching);
            state.CachingEnabled = true;
        }

        return services;
    }

    /// <summary>
    /// Adds the exception handler (<c>app.UseExceptionHandler()</c>) and, when caching was enabled, the ResponseWrapper
    /// caching middleware (<c>app.UseResponseWrapperCaching()</c>), in that order. Place it after <c>UseRouting</c>,
    /// <c>UseCors</c>, <c>UseAuthentication</c> and <c>UseAuthorization</c> and before the endpoints, because caching
    /// requires that position. Do not also call <c>UseExceptionHandler</c> or <c>UseOutputCache</c>. Safe to call more than once.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <exception cref="InvalidOperationException"><c>AddResponseWrapperDefaults</c> was not called.</exception>
    public static IApplicationBuilder UseResponseWrapperDefaults(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var state = app.ApplicationServices.GetService<ResponseWrapperDefaultsState>()
            ?? throw new InvalidOperationException(
                "ResponseWrapper defaults are not registered: call services.AddResponseWrapperDefaults() before app.UseResponseWrapperDefaults().");

        if (app.Properties.ContainsKey(PipelineMarkerKey))
        {
            return app;
        }

        app.Properties[PipelineMarkerKey] = true;
        app.UseExceptionHandler();
        if (state.CachingEnabled)
        {
            app.UseResponseWrapperCaching();
        }

        return app;
    }

    private static ResponseWrapperDefaultsState GetOrAddState(IServiceCollection services)
    {
        var existing = services
            .FirstOrDefault(d => d.ServiceType == typeof(ResponseWrapperDefaultsState))?.ImplementationInstance;
        if (existing is ResponseWrapperDefaultsState state)
        {
            return state;
        }

        state = new ResponseWrapperDefaultsState();
        services.AddSingleton(state);
        return state;
    }
}
