namespace FS.AspNetCore.ResponseWrapper.Caching;

/// <summary>
/// Configures ResponseWrapper output caching. Every policy here is registered as a named Output Caching policy;
/// <see cref="DefaultPolicy"/> is registered as <see cref="ResponseWrapperCaching.PolicyName"/>.
/// </summary>
public sealed class ResponseWrapperCachingOptions
{
    /// <summary>
    /// Adds <c>metadata.cache = { hit: true, storedAt, age }</c> to envelopes served from the cache (<c>age</c> in
    /// whole seconds). Misses carry no <c>cache</c> block. Default: <c>true</c>.
    /// </summary>
    public bool IncludeCacheMetadata { get; set; } = true;

    /// <summary>Settings of the policy registered as <see cref="ResponseWrapperCaching.PolicyName"/>.</summary>
    public ResponseWrapperCachePolicyOptions DefaultPolicy { get; } = new();

    internal Dictionary<string, ResponseWrapperCachePolicyOptions> Policies { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Registers an additional named policy, usable as <c>[OutputCache(PolicyName = name)]</c> or <c>.CacheOutput(name)</c>.
    /// Adding a name twice configures the same policy.
    /// </summary>
    /// <param name="name">The policy name.</param>
    /// <param name="configure">Configures the policy.</param>
    public ResponseWrapperCachingOptions AddPolicy(string name, Action<ResponseWrapperCachePolicyOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        if (string.Equals(name, ResponseWrapperCaching.PolicyName, StringComparison.OrdinalIgnoreCase))
        {
            configure(DefaultPolicy);
            return this;
        }

        if (!Policies.TryGetValue(name, out var policy))
        {
            Policies[name] = policy = new ResponseWrapperCachePolicyOptions();
        }

        configure(policy);
        return this;
    }
}
