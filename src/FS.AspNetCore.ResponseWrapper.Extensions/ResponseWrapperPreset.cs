namespace FS.AspNetCore.ResponseWrapper.Extensions;

/// <summary>
/// A named starting point for <see cref="ResponseWrapperDefaultsOptions"/>. Presets only choose initial option
/// values; every value can be overridden in the <c>configure</c> callback of <c>AddResponseWrapperDefaults</c>.
/// </summary>
public enum ResponseWrapperPreset
{
    /// <summary>The core wrapper only: no masking, no field selection, no caching.</summary>
    Minimal,

    /// <summary>The core wrapper plus <c>[Mask]</c> masking. This is the default.</summary>
    Standard,

    /// <summary>
    /// <see cref="Standard"/> plus <c>?fields=</c> field selection and the ResponseWrapper output caching policy
    /// (<c>ResponseWrapperCaching.PolicyName</c>), which endpoints opt into with <c>[OutputCache]</c> or <c>.CacheOutput()</c>.
    /// </summary>
    Full,
}
