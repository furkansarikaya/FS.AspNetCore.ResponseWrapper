using FS.AspNetCore.ResponseWrapper.Transformation.Masking;

namespace FS.AspNetCore.ResponseWrapper.Transformation;

/// <summary>
/// Masks a <see cref="string"/> property whenever the host's JSON options serialize it: inside and outside the
/// response envelope, in nested objects, collections and records, for MVC and Minimal APIs alike. Reading JSON
/// (model binding) is not affected. Register it with <c>services.AddResponseWrapperTransformation()</c>.
/// </summary>
/// <remarks>
/// <para>
/// Only <see cref="string"/> properties can be masked. Placing the attribute on any other type fails when the type's
/// JSON contract is first built (the first serialization of the type), with an <see cref="InvalidOperationException"/>
/// naming the property: masking a number or an object cannot keep its JSON type, and silently skipping it would leak data.
/// </para>
/// <para>
/// On records, put the attribute on the primary-constructor parameter (<c>record User([Mask] string Email)</c>) or on the
/// property (<c>[property: Mask]</c>); both are honored. <c>null</c> values are written as <c>null</c>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// public sealed class UserDto
/// {
///     [Mask(MaskStrategy.Email)] public string Email { get; init; }   // j***@example.com
///     [Mask] public string ApiKey { get; init; }                      // ********
///     [Mask(MaskStrategy.Partial, KeepLast = 4)] public string Iban { get; init; }
///     [Mask(typeof(MyStrategy))] public string Note { get; init; }
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter, AllowMultiple = false)]
public sealed class MaskAttribute : Attribute
{
    private const int FullMaskLength = 8;

    private int _keepFirst;
    private int _keepLast = -1;

    /// <summary>Masks the whole value with <see cref="MaskStrategy.Full"/>.</summary>
    public MaskAttribute()
        : this(MaskStrategy.Full)
    {
    }

    /// <summary>Masks the value with a built-in strategy.</summary>
    public MaskAttribute(MaskStrategy strategy)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan((int)strategy, (int)MaskStrategy.Full, nameof(strategy));
        ArgumentOutOfRangeException.ThrowIfGreaterThan((int)strategy, (int)MaskStrategy.CreditCard, nameof(strategy));
        Strategy = strategy;
    }

    /// <summary>Masks the value with a custom strategy; <paramref name="strategyType"/> must implement <see cref="IMaskingStrategy"/>.</summary>
    public MaskAttribute(Type strategyType)
    {
        ArgumentNullException.ThrowIfNull(strategyType);
        StrategyType = strategyType;
    }

    /// <summary>The built-in strategy; ignored when <see cref="StrategyType"/> is set.</summary>
    public MaskStrategy Strategy { get; }

    /// <summary>The custom <see cref="IMaskingStrategy"/> type, if any.</summary>
    public Type? StrategyType { get; }

    /// <summary>Character that replaces hidden characters. Default: <c>*</c>.</summary>
    public char MaskCharacter { get; set; } = '*';

    /// <summary>Leading characters left visible by <see cref="MaskStrategy.Partial"/>. Default: 0.</summary>
    public int KeepFirst
    {
        get => _keepFirst;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _keepFirst = value;
        }
    }

    /// <summary>
    /// Trailing characters (<see cref="MaskStrategy.Partial"/>) or digits (<see cref="MaskStrategy.Phone"/>,
    /// <see cref="MaskStrategy.CreditCard"/>) left visible. Default: 4 for Partial and CreditCard, 2 for Phone.
    /// </summary>
    public int KeepLast
    {
        get => _keepLast < 0 ? DefaultKeepLast(Strategy) : _keepLast;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _keepLast = value;
        }
    }

    /// <summary>Creates the strategy for a built-in <see cref="Strategy"/>; custom types are resolved by the caller.</summary>
    internal IMaskingStrategy CreateBuiltInStrategy()
    {
        if (StrategyType is not null)
        {
            throw new InvalidOperationException($"{StrategyType} is a custom strategy and is resolved from services.");
        }

        var mask = MaskCharacter;
        return Strategy switch
        {
            MaskStrategy.Partial => new DelegateMaskingStrategy(v => Masker.Partial(v, KeepFirst, KeepLast, mask)),
            MaskStrategy.Email => new DelegateMaskingStrategy(v => Masker.Email(v, mask, FullMaskLength)),
            MaskStrategy.Phone or MaskStrategy.CreditCard => new DelegateMaskingStrategy(v => Masker.Digits(v, KeepLast, mask)),
            _ => new DelegateMaskingStrategy(_ => new string(mask, FullMaskLength)),
        };
    }

    private static int DefaultKeepLast(MaskStrategy strategy) => strategy == MaskStrategy.Phone ? 2 : 4;
}

/// <summary>Built-in masking strategies for <see cref="MaskAttribute"/>.</summary>
public enum MaskStrategy
{
    /// <summary>Replaces the whole value with a fixed <c>********</c>, so the length is not revealed either.</summary>
    Full = 0,

    /// <summary>
    /// Keeps <see cref="MaskAttribute.KeepFirst"/> leading and <see cref="MaskAttribute.KeepLast"/> trailing characters
    /// and masks the rest, keeping the length. Values not longer than the kept characters are masked entirely.
    /// </summary>
    Partial = 1,

    /// <summary>
    /// <c>john.doe@example.com</c> → <c>j***@example.com</c>: first character of the local part and the domain stay.
    /// A one-character local part is fully masked; a value with no <c>@</c>, or nothing before it, is masked like <see cref="Full"/>.
    /// </summary>
    Email = 2,

    /// <summary>
    /// Masks every digit except the last <see cref="MaskAttribute.KeepLast"/> (default 2); separators such as
    /// <c>+ ( ) - </c> and spaces stay: <c>+1 (555) 123-4567</c> → <c>+* (***) ***-**67</c>.
    /// </summary>
    Phone = 3,

    /// <summary>
    /// Masks every digit except the last <see cref="MaskAttribute.KeepLast"/> (default 4); separators stay:
    /// <c>4111 1111 1111 1234</c> → <c>**** **** **** 1234</c>.
    /// </summary>
    CreditCard = 4,
}
