namespace FS.AspNetCore.ResponseWrapper.Caching;

/// <summary>Well-known names of ResponseWrapper output caching.</summary>
public static class ResponseWrapperCaching
{
    /// <summary>
    /// Name of the default policy registered by <c>AddResponseWrapperCaching</c>:
    /// <c>[OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]</c> or <c>.CacheOutput(ResponseWrapperCaching.PolicyName)</c>.
    /// </summary>
    public const string PolicyName = "ResponseWrapper";
}
