using System.Text;
using System.Text.Json;

namespace FS.AspNetCore.ResponseWrapper.Caching.Internal;

/// <summary>Case-insensitive matching of envelope property names, so camelCase and PascalCase hosts both work.</summary>
internal static class JsonNames
{
    private const int MaxNameLength = 64;

    /// <summary>Whether the current property name equals <paramref name="asciiName"/>, ignoring ASCII case.</summary>
    public static bool Equals(ref Utf8JsonReader reader, ReadOnlySpan<byte> asciiName)
    {
        if (!reader.ValueIsEscaped)
        {
            return Ascii.EqualsIgnoreCase(reader.ValueSpan, asciiName);
        }

        if (reader.ValueSpan.Length > MaxNameLength)
        {
            return false;
        }

        Span<byte> unescaped = stackalloc byte[MaxNameLength];
        var length = reader.CopyString(unescaped);
        return Ascii.EqualsIgnoreCase(unescaped[..length], asciiName);
    }
}
