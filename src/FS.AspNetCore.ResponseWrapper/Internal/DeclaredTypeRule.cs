using System.Collections.Concurrent;
using System.Text.Json;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Whether wrapped data is serialized as its declared type instead of its runtime type: when the declared type has a
/// polymorphic JSON contract (<c>[JsonPolymorphic]</c> / <c>[JsonDerivedType]</c> or a resolver that configures
/// polymorphism). The same rule MVC's JSON output formatter and minimal API typed results apply to an unwrapped value,
/// so the envelope's <c>data</c> keeps the type discriminator (<c>$type</c>) the unwrapped response would have.
/// The decision is cached per declared type.
/// </summary>
internal sealed class DeclaredTypeRule(Func<JsonSerializerOptions> options)
{
    private readonly ConcurrentDictionary<Type, bool> _polymorphic = new();

    /// <summary>Whether <paramref name="value"/> is written as <paramref name="declaredType"/>.</summary>
    public bool KeepsDeclaredType(Type? declaredType, object? value) =>
        declaredType is not null
        && value is not null
        && value.GetType() != declaredType
        && declaredType.IsInstanceOfType(value)
        && _polymorphic.GetOrAdd(declaredType, static (type, rule) => rule.IsPolymorphic(type), this);

    private bool IsPolymorphic(Type type)
    {
        try
        {
            return options().GetTypeInfo(type).PolymorphismOptions is not null;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return false; // The serializer cannot describe the type; the runtime type is used as before.
        }
    }
}
