using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Transformation.FieldSelection;
using FS.AspNetCore.ResponseWrapper.Transformation.Masking;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.Transformation;

/// <summary>
/// Registers data masking and field selection.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds <see cref="MaskAttribute"/> masking to the host's JSON options (MVC and Minimal APIs) and the
    /// <c>?fields=</c> transformer (enable it with <see cref="TransformationOptions.EnableFieldSelection"/>). Safe to call
    /// more than once; later calls only add configuration. Options can also be configured with
    /// <c>services.Configure&lt;TransformationOptions&gt;</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// services.AddResponseWrapper();
    /// services.AddResponseWrapperTransformation(o => o.EnableFieldSelection = true);
    /// </code>
    /// </example>
    public static IServiceCollection AddResponseWrapperTransformation(
        this IServiceCollection services,
        Action<TransformationOptions>? configureOptions = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = services.AddOptions<TransformationOptions>();
        if (configureOptions is not null)
        {
            options.Configure(configureOptions);
        }

        if (services.Any(d => d.ServiceType == typeof(TransformationMarker)))
        {
            return services;
        }

        services.AddSingleton<TransformationMarker>();
        options
            .Validate(o => o.MaxSelectedFields > 0, $"{nameof(TransformationOptions.MaxSelectedFields)} must be positive.")
            .Validate(o => o.MaxFieldDepth > 0, $"{nameof(TransformationOptions.MaxFieldDepth)} must be positive.")
            .Validate(
                o => !string.IsNullOrWhiteSpace(o.FieldSelectionParameterName),
                $"{nameof(TransformationOptions.FieldSelectionParameterName)} is required.")
            .ValidateOnStart();

        services.TryAddSingleton<MaskingContractModifier>();
        services.TryAddSingleton<JsonMaskingSetup>();
        services.AddSingleton<IPostConfigureOptions<MvcJsonOptions>>(sp => sp.GetRequiredService<JsonMaskingSetup>());
        services.AddSingleton<IPostConfigureOptions<HttpJsonOptions>>(sp => sp.GetRequiredService<JsonMaskingSetup>());
        services.AddSingleton<IPostConfigureOptions<MvcOptions>, MaskingFormatterSetup>();

        services.TryAddSingleton<FieldSelectionTransformer>();
        services.AddOptions<ResponseWrapperOptions>()
            .Configure<FieldSelectionTransformer>((wrapper, transformer) => wrapper.ResponseTransformers.Add(transformer));

        return services;
    }

    /// <summary>Marks that the Transformation services are registered.</summary>
    private sealed class TransformationMarker;
}
