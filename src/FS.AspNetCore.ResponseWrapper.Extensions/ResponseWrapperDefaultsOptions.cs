using FS.AspNetCore.ResponseWrapper.Caching;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Transformation;

namespace FS.AspNetCore.ResponseWrapper.Extensions;

/// <summary>
/// What <c>AddResponseWrapperDefaults</c> registers. The preset passed to it sets the initial values; the
/// <c>configure</c> callback can then change anything.
/// </summary>
public sealed class ResponseWrapperDefaultsOptions
{
    private readonly List<Action<ResponseWrapperOptions>> _wrapper = [];
    private readonly List<Action<TransformationOptions>> _transformation = [];
    private readonly List<Action<ResponseWrapperCachingOptions>> _caching = [];

    /// <summary>Registers the Transformation package so <c>[Mask]</c> properties are masked. Standard and Full: <c>true</c>.</summary>
    public bool EnableMasking { get; set; }

    /// <summary>Enables <c>?fields=</c> field selection (registers Transformation). Full: <c>true</c>.</summary>
    public bool EnableFieldSelection { get; set; }

    /// <summary>
    /// Registers the ResponseWrapper output caching policies and puts <c>app.UseResponseWrapperCaching()</c> in the pipeline.
    /// Full: <c>true</c>. The cache store is the <c>IOutputCacheStore</c> the application registers: in-memory by default,
    /// or distributed, for example <c>services.AddStackExchangeRedisOutputCache(...)</c> from
    /// <c>Microsoft.AspNetCore.OutputCaching.StackExchangeRedis</c>. This package does not depend on Redis.
    /// </summary>
    public bool EnableCaching { get; set; }

    /// <summary>Configures the core <see cref="ResponseWrapperOptions"/>.</summary>
    public ResponseWrapperDefaultsOptions ConfigureResponseWrapper(Action<ResponseWrapperOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _wrapper.Add(configure);
        return this;
    }

    /// <summary>Configures <see cref="TransformationOptions"/>; applied when masking or field selection is enabled.</summary>
    public ResponseWrapperDefaultsOptions ConfigureTransformation(Action<TransformationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _transformation.Add(configure);
        return this;
    }

    /// <summary>Configures <see cref="ResponseWrapperCachingOptions"/>; applied when caching is enabled.</summary>
    public ResponseWrapperDefaultsOptions ConfigureCaching(Action<ResponseWrapperCachingOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _caching.Add(configure);
        return this;
    }

    internal bool TransformationEnabled => EnableMasking || EnableFieldSelection;

    internal void ApplyWrapper(ResponseWrapperOptions options) => _wrapper.ForEach(a => a(options));

    internal void ApplyTransformation(TransformationOptions options)
    {
        options.EnableFieldSelection |= EnableFieldSelection;
        _transformation.ForEach(a => a(options));
    }

    internal void ApplyCaching(ResponseWrapperCachingOptions options) => _caching.ForEach(a => a(options));

    internal static ResponseWrapperDefaultsOptions For(ResponseWrapperPreset preset) => preset switch
    {
        ResponseWrapperPreset.Minimal => new(),
        ResponseWrapperPreset.Standard => new() { EnableMasking = true },
        ResponseWrapperPreset.Full => new() { EnableMasking = true, EnableFieldSelection = true, EnableCaching = true },
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown ResponseWrapper preset."),
    };
}
