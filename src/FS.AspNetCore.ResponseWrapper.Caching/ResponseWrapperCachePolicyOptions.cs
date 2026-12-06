namespace FS.AspNetCore.ResponseWrapper.Caching;

/// <summary>
/// Settings of one <see cref="ResponseWrapperCachePolicy"/>. Vary-by rules, locking and eviction beyond these
/// settings come from Output Caching itself (<c>OutputCachePolicyBuilder</c>, <c>IOutputCacheStore.EvictByTagAsync</c>).
/// </summary>
public sealed class ResponseWrapperCachePolicyOptions
{
    private TimeSpan? _expiration;

    /// <summary>
    /// How long a stored envelope is served. <c>null</c> uses <c>OutputCacheOptions.DefaultExpirationTimeSpan</c> (60 seconds).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is zero or negative.</exception>
    public TimeSpan? Expiration
    {
        get => _expiration;
        set
        {
            if (value is { } expiration)
            {
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(expiration, TimeSpan.Zero, nameof(Expiration));
            }

            _expiration = value;
        }
    }

    /// <summary>
    /// Caches responses of authenticated requests, one entry per user. Off by default: requests with an
    /// <c>Authorization</c> header or an authenticated user are neither served from nor stored in the cache.
    /// When on, the user key is the <c>NameIdentifier</c> claim, else <c>sub</c>, else the identity name; requests whose
    /// user has none of them are not cached. The key is hashed before it reaches the cache store.
    /// <c>UseAuthentication()</c> must run before <c>UseResponseWrapperCaching()</c>.
    /// </summary>
    public bool VaryByUser { get; set; }

    /// <summary>
    /// Adds a weak <c>ETag</c> to stored responses so clients can revalidate with <c>If-None-Match</c> and get a
    /// body-less <c>304</c>. The tag is unique per stored entry. Default: <c>true</c>.
    /// </summary>
    public bool EnableETag { get; set; } = true;

    /// <summary>Tags added to stored entries, for eviction with <c>IOutputCacheStore.EvictByTagAsync</c>.</summary>
    public ISet<string> Tags { get; } = new HashSet<string>(StringComparer.Ordinal);

    internal ResponseWrapperCachePolicyOptions Clone()
    {
        var clone = new ResponseWrapperCachePolicyOptions
        {
            Expiration = Expiration,
            VaryByUser = VaryByUser,
            EnableETag = EnableETag,
        };
        clone.Tags.UnionWith(Tags);
        return clone;
    }
}
