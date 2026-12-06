namespace FS.AspNetCore.ResponseWrapper.Extensions;

/// <summary>What the registration enabled, read by <c>UseResponseWrapperDefaults</c>.</summary>
internal sealed class ResponseWrapperDefaultsState
{
    public bool CachingEnabled { get; set; }
}
