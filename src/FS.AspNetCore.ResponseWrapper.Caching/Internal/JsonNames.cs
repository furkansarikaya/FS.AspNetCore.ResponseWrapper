using System.Text;
using System.Text.Json;

namespace FS.AspNetCore.ResponseWrapper.Caching.Internal;

/// <summary>
/// Matching of envelope property names under any of System.Text.Json's built-in naming policies (none/PascalCase,
/// camelCase, snake_case and kebab-case, lower or upper): ASCII case and the <c>_</c> / <c>-</c> word separators are
/// ignored.
/// </summary>
internal static class JsonNames
{
    private const int MaxNameLength = 64;

    /// <summary>
    /// Whether the current property name is <paramref name="asciiName"/> (camelCase ASCII letters) written with a
    /// built-in naming policy.
    /// </summary>
    public static bool Equals(ref Utf8JsonReader reader, ReadOnlySpan<byte> asciiName)
    {
        if (!reader.ValueIsEscaped)
        {
            return Matches(reader.ValueSpan, asciiName);
        }

        if (reader.ValueSpan.Length > MaxNameLength)
        {
            return false;
        }

        Span<byte> unescaped = stackalloc byte[MaxNameLength];
        var length = reader.CopyString(unescaped);
        return Matches(unescaped[..length], asciiName);
    }

    private static bool Matches(ReadOnlySpan<byte> name, ReadOnlySpan<byte> asciiName)
    {
        var matched = 0;
        foreach (var b in name)
        {
            if (b is (byte)'_' or (byte)'-')
            {
                continue;
            }

            if (matched == asciiName.Length || ToLower(b) != ToLower(asciiName[matched]))
            {
                return false;
            }

            matched++;
        }

        return matched == asciiName.Length;
    }

    private static byte ToLower(byte b) => b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + 32) : b;
}

/// <summary>
/// The property names of the <c>metadata.cache</c> block, written with the naming policy the stored envelope was
/// written with. The policy is recognized from the envelope's own <c>requestId</c> name.
/// </summary>
internal sealed class CacheBlockNames
{
    private static readonly CacheBlockNames[] BuiltIn =
    [
        new(null),
        new(JsonNamingPolicy.CamelCase),
        new(JsonNamingPolicy.SnakeCaseLower),
        new(JsonNamingPolicy.SnakeCaseUpper),
        new(JsonNamingPolicy.KebabCaseLower),
        new(JsonNamingPolicy.KebabCaseUpper),
    ];

    private readonly byte[] _requestId;

    private CacheBlockNames(JsonNamingPolicy? policy)
    {
        _requestId = Encoding.UTF8.GetBytes(Convert("RequestId"));
        Cache = Convert("Cache");
        Hit = Convert("Hit");
        StoredAt = Convert("StoredAt");
        Age = Convert("Age");

        string Convert(string name) => policy?.ConvertName(name) ?? name;
    }

    /// <summary>No naming policy (the CLR names, PascalCase).</summary>
    public static CacheBlockNames PascalCase => BuiltIn[0];

    /// <summary>camelCase, the ASP.NET Core default.</summary>
    public static CacheBlockNames CamelCase => BuiltIn[1];

    public string Cache { get; }

    public string Hit { get; }

    public string StoredAt { get; }

    public string Age { get; }

    /// <summary>The names of the policy that writes <c>RequestId</c> as the reader's current property name, if any.</summary>
    public static CacheBlockNames? FromRequestIdName(ref Utf8JsonReader reader)
    {
        foreach (var names in BuiltIn)
        {
            if (reader.ValueTextEquals(names._requestId))
            {
                return names;
            }
        }

        return null;
    }
}
