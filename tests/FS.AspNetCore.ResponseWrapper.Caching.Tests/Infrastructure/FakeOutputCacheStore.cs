using System.Collections.Concurrent;
using Microsoft.AspNetCore.OutputCaching;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;

/// <summary>
/// Output cache store whose expiry follows a <see cref="TimeProvider"/>, so expiration is tested without waiting
/// (the built-in in-memory store uses the system clock).
/// </summary>
public sealed class FakeOutputCacheStore(TimeProvider time) : IOutputCacheStore
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    public IReadOnlyDictionary<string, Entry> Entries => _entries;

    public ValueTask<byte[]?> GetAsync(string key, CancellationToken cancellationToken) =>
        ValueTask.FromResult(_entries.TryGetValue(key, out var entry) && entry.ExpiresAt > time.GetUtcNow() ? entry.Value : null);

    public ValueTask SetAsync(string key, byte[] value, string[]? tags, TimeSpan validFor, CancellationToken cancellationToken)
    {
        _entries[key] = new Entry(value, tags ?? [], time.GetUtcNow() + validFor);
        return ValueTask.CompletedTask;
    }

    public ValueTask EvictByTagAsync(string tag, CancellationToken cancellationToken)
    {
        foreach (var (key, entry) in _entries)
        {
            if (entry.Tags.Contains(tag))
            {
                _entries.TryRemove(key, out _);
            }
        }

        return ValueTask.CompletedTask;
    }

    public sealed record Entry(byte[] Value, string[] Tags, DateTimeOffset ExpiresAt);
}
