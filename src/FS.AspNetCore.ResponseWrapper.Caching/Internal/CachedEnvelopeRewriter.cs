using System.Buffers;
using System.Text.Json;

namespace FS.AspNetCore.ResponseWrapper.Caching.Internal;

/// <summary>Request metadata of the request a cached envelope is replayed to.</summary>
internal readonly record struct FreshMetadata(
    string RequestId,
    DateTime Timestamp,
    string? CorrelationId,
    long ExecutionTimeMs,
    CacheInfo? Cache,
    string? Version = null,
    string? Path = null);

/// <summary>The <c>metadata.cache</c> block of a hit.</summary>
internal readonly record struct CacheInfo(DateTime StoredAt, long AgeSeconds);

/// <summary>
/// Replaces the per-request fields of a cached envelope's root <c>metadata</c> object (<c>requestId</c>, <c>timestamp</c>,
/// <c>correlationId</c>, <c>executionTimeMs</c>, <c>version</c>, <c>path</c>) and adds <c>metadata.cache</c>. Works on the raw bytes: only those values
/// are spliced, every other byte (including all of <c>data</c>) is copied unchanged. Fields absent from the cached
/// envelope are not added, so host options that turned them off stay respected.
/// </summary>
internal static class CachedEnvelopeRewriter
{
    private enum Field
    {
        Other,
        RequestId,
        Timestamp,
        CorrelationId,
        ExecutionTimeMs,
        Version,
        Path,
        Cache,
    }

    /// <summary>Rewrites <paramref name="json"/>; returns <c>false</c> when it is not an envelope (an object with a root boolean <c>success</c> and a root <c>metadata</c> object).</summary>
    public static bool TryRewrite(ReadOnlySpan<byte> json, FreshMetadata fresh, out byte[] result)
    {
        result = [];
        var edits = new List<Edit>(5);
        try
        {
            if (!TryCollectEdits(json, fresh, edits))
            {
                return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }

        result = Apply(json, edits);
        return true;
    }

    private static bool TryCollectEdits(ReadOnlySpan<byte> json, FreshMetadata fresh, List<Edit> edits)
    {
        var reader = new Utf8JsonReader(json);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return false;
        }

        // An envelope has a root boolean "success" next to "metadata"; any other object with a "metadata" property is
        // the application's own JSON and is replayed byte for byte.
        bool hasSuccess = false, hasMetadata = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var isMetadata = JsonNames.Equals(ref reader, "metadata"u8);
            var isSuccess = !isMetadata && JsonNames.Equals(ref reader, "success"u8);
            var names = isMetadata && IsUpper(ref reader) ? CacheBlockNames.PascalCase : CacheBlockNames.CamelCase;
            reader.Read();

            if (isSuccess)
            {
                hasSuccess |= reader.TokenType is JsonTokenType.True or JsonTokenType.False;
                continue;
            }

            if (!isMetadata || hasMetadata)
            {
                reader.Skip();
                continue;
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            hasMetadata = true;
            CollectMetadataEdits(ref reader, fresh, names, edits);
        }

        return hasSuccess && hasMetadata;
    }

    /// <param name="reader">The reader, on the start of the root <c>metadata</c> object.</param>
    /// <param name="fresh">The values of the current request.</param>
    /// <param name="names">
    /// Names of the <c>cache</c> block, from the casing of <c>metadata</c>; replaced by the naming policy recognized from
    /// the <c>requestId</c> name when it is a built-in one (snake_case, kebab-case).
    /// </param>
    /// <param name="edits">Receives the edits.</param>
    private static void CollectMetadataEdits(ref Utf8JsonReader reader, FreshMetadata fresh, CacheBlockNames names, List<Edit> edits)
    {
        var hasProperties = false;
        var cacheWritten = false;

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            hasProperties = true;
            var field = Classify(ref reader);
            if (field == Field.RequestId)
            {
                names = CacheBlockNames.FromRequestIdName(ref reader) ?? names;
            }

            reader.Read();
            var start = (int)reader.TokenStartIndex;
            var tokenType = reader.TokenType;
            reader.Skip();
            var end = (int)reader.BytesConsumed;

            byte[]? value = field switch
            {
                Field.RequestId => Write(w => w.WriteStringValue(fresh.RequestId)),
                Field.Timestamp => Write(w => w.WriteStringValue(fresh.Timestamp)),
                Field.CorrelationId when fresh.CorrelationId is { } correlationId => Write(w => w.WriteStringValue(correlationId)),
                Field.ExecutionTimeMs when tokenType == JsonTokenType.Number => Write(w => w.WriteNumberValue(fresh.ExecutionTimeMs)),
                Field.Version when fresh.Version is { } version && tokenType == JsonTokenType.String => Write(w => w.WriteStringValue(version)),
                Field.Path when fresh.Path is { } path && tokenType == JsonTokenType.String => Write(w => w.WriteStringValue(path)),
                Field.Cache when fresh.Cache is { } cache => WriteCache(cache, names, withName: false),
                _ => null,
            };

            if (value is not null)
            {
                edits.Add(new Edit(start, end, value));
                cacheWritten |= field == Field.Cache;
            }
        }

        // The reader is on the EndObject of metadata.
        if (fresh.Cache is { } info && !cacheWritten)
        {
            var position = (int)reader.TokenStartIndex;
            var property = WriteCache(info, names, withName: true);
            edits.Add(new Edit(position, position, hasProperties ? [(byte)',', .. property] : property));
        }
    }

    private static Field Classify(ref Utf8JsonReader reader)
    {
        if (JsonNames.Equals(ref reader, "requestId"u8))
        {
            return Field.RequestId;
        }

        if (JsonNames.Equals(ref reader, "timestamp"u8))
        {
            return Field.Timestamp;
        }

        if (JsonNames.Equals(ref reader, "correlationId"u8))
        {
            return Field.CorrelationId;
        }

        if (JsonNames.Equals(ref reader, "executionTimeMs"u8))
        {
            return Field.ExecutionTimeMs;
        }

        if (JsonNames.Equals(ref reader, "version"u8))
        {
            return Field.Version;
        }

        if (JsonNames.Equals(ref reader, "path"u8))
        {
            return Field.Path;
        }

        return JsonNames.Equals(ref reader, "cache"u8) ? Field.Cache : Field.Other;
    }

    private static bool IsUpper(ref Utf8JsonReader reader)
    {
        var first = reader.ValueSpan[0];
        return first is >= (byte)'A' and <= (byte)'Z';
    }

    private static byte[] WriteCache(CacheInfo cache, CacheBlockNames names, bool withName) => Write(writer =>
    {
        if (withName)
        {
            // Inside a property list the writer needs an object around the property; strip it below.
            writer.WriteStartObject();
            writer.WritePropertyName(names.Cache);
        }

        writer.WriteStartObject();
        writer.WriteBoolean(names.Hit, true);
        writer.WriteString(names.StoredAt, cache.StoredAt);
        writer.WriteNumber(names.Age, cache.AgeSeconds);
        writer.WriteEndObject();

        if (withName)
        {
            writer.WriteEndObject();
        }
    }, stripOuterObject: withName);

    private static byte[] Write(Action<Utf8JsonWriter> write, bool stripOuterObject = false)
    {
        var buffer = new ArrayBufferWriter<byte>(64);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            write(writer);
        }

        var written = buffer.WrittenSpan;
        return stripOuterObject ? written[1..^1].ToArray() : written.ToArray();
    }

    private static byte[] Apply(ReadOnlySpan<byte> json, List<Edit> edits)
    {
        var length = json.Length;
        foreach (var edit in edits)
        {
            length += edit.Value.Length - (edit.End - edit.Start);
        }

        var result = new byte[length];
        var source = 0;
        var target = 0;
        foreach (var edit in edits)
        {
            var unchanged = json[source..edit.Start];
            unchanged.CopyTo(result.AsSpan(target));
            target += unchanged.Length;
            edit.Value.CopyTo(result.AsSpan(target));
            target += edit.Value.Length;
            source = edit.End;
        }

        json[source..].CopyTo(result.AsSpan(target));
        return result;
    }

    private readonly record struct Edit(int Start, int End, byte[] Value);
}
