using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Masking;

/// <summary>
/// System.Text.Json contract modifier that wraps the getter of every <see cref="MaskAttribute"/> property. It runs once per
/// type when STJ builds the type's contract; serializing afterwards costs one strategy call per masked value and no reflection.
/// </summary>
internal sealed class MaskingContractModifier(IServiceProvider services)
{
    private readonly ConcurrentDictionary<Type, IMaskingStrategy> _customStrategies = new();

    public void Modify(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        foreach (var property in typeInfo.Properties)
        {
            var attribute = FindAttribute(property);
            if (attribute is null || property.Get is not { } getter)
            {
                continue;
            }

            if (property.PropertyType != typeof(string))
            {
                throw new InvalidOperationException(
                    $"[Mask] is on {typeInfo.Type.FullName}.{MemberName(property)} of type {property.PropertyType}. " +
                    "Only string properties can be masked; remove the attribute or expose the value as a string.");
            }

            var strategy = Resolve(attribute);
            property.Get = owner => getter(owner) is string value ? strategy.Mask(value) : null;
        }
    }

    private static MaskAttribute? FindAttribute(JsonPropertyInfo property) =>
        Find(property.AttributeProvider) ?? Find(property.AssociatedParameter?.AttributeProvider);

    private static MaskAttribute? Find(ICustomAttributeProvider? provider) =>
        provider?.GetCustomAttributes(typeof(MaskAttribute), inherit: true) is [MaskAttribute attribute, ..] ? attribute : null;

    private static string MemberName(JsonPropertyInfo property) =>
        (property.AttributeProvider as MemberInfo)?.Name ?? property.Name;

    private IMaskingStrategy Resolve(MaskAttribute attribute)
    {
        if (attribute.StrategyType is not { } type)
        {
            return attribute.CreateBuiltInStrategy();
        }

        if (!typeof(IMaskingStrategy).IsAssignableFrom(type))
        {
            throw new InvalidOperationException(
                $"[Mask(typeof({type}))]: {type} does not implement {nameof(IMaskingStrategy)}.");
        }

        return _customStrategies.GetOrAdd(type, static (t, sp) =>
            (IMaskingStrategy)(sp.GetService(t) ?? ActivatorUtilities.CreateInstance(sp, t)), services);
    }
}
