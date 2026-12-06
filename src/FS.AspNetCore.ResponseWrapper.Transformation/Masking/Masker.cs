namespace FS.AspNetCore.ResponseWrapper.Transformation.Masking;

/// <summary>The algorithms behind the built-in <see cref="MaskStrategy"/> values.</summary>
internal static class Masker
{
    public static string Partial(string value, int keepFirst, int keepLast, char mask)
    {
        if (value.Length <= keepFirst + keepLast)
        {
            return new string(mask, value.Length);
        }

        // A kept part never ends or starts inside a surrogate pair: half a character is invalid UTF-16 (written as
        // U+FFFD) and still reveals part of the masked character, so the boundary character is masked instead.
        if (keepFirst > 0 && char.IsHighSurrogate(value[keepFirst - 1]))
        {
            keepFirst--;
        }

        if (keepLast > 0 && char.IsLowSurrogate(value[^keepLast]))
        {
            keepLast--;
        }

        return string.Create(value.Length, (value, keepFirst, keepLast, mask), static (span, state) =>
        {
            var (source, first, last, m) = state;
            source.AsSpan().CopyTo(span);
            span[first..^last].Fill(m);
        });
    }

    public static string Email(string value, char mask, int fullLength)
    {
        var at = value.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0)
        {
            return new string(mask, fullLength);
        }

        var visible = at > 1 && !char.IsSurrogate(value[0]) ? value[..1] : string.Empty;
        return string.Concat(visible, new string(mask, 3), value.AsSpan(at));
    }

    public static string Digits(string value, int keepLast, char mask)
    {
        var digits = 0;
        foreach (var c in value)
        {
            if (char.IsAsciiDigit(c))
            {
                digits++;
            }
        }

        // Like Partial: a value with no more digits than the kept ones is masked entirely.
        var toMask = digits <= keepLast ? digits : digits - keepLast;
        return string.Create(value.Length, (value, toMask, mask), static (span, state) =>
        {
            var (source, remaining, m) = state;
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                if (remaining > 0 && char.IsAsciiDigit(c))
                {
                    span[i] = m;
                    remaining--;
                }
                else
                {
                    span[i] = c;
                }
            }
        });
    }
}

/// <summary>Adapts a built-in algorithm to <see cref="IMaskingStrategy"/>.</summary>
internal sealed class DelegateMaskingStrategy(Func<string, string> mask) : IMaskingStrategy
{
    public string Mask(string value) => mask(value);
}
