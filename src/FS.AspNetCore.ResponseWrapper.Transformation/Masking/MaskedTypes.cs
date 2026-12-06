using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Nodes;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Masking;

/// <summary>
/// Whether a type can carry a <see cref="MaskAttribute"/> value anywhere in its declared graph: its public properties and
/// fields, constructor parameters (records), collection elements and dictionary values, at any depth. Computed once per
/// root type with reflection and cached; members typed <see cref="object"/> are not followed.
/// A <see cref="JsonNode"/> anywhere in the graph counts too: <c>?fields=</c> turns the data into one, it is already
/// masked JSON, and only System.Text.Json can write it.
/// </summary>
internal static class MaskedTypes
{
    private static readonly ConcurrentDictionary<Type, bool> Cache = new();

    public static bool Contains(Type type) => Cache.GetOrAdd(type, static t => Walk(t, []));

    // Only the root result is cached: a type cut short by a cycle could otherwise be cached as unmasked.
    private static bool Walk(Type type, HashSet<Type> visited)
    {
        if (typeof(JsonNode).IsAssignableFrom(type))
        {
            return true;
        }

        if (IsLeaf(type) || !visited.Add(type))
        {
            return false;
        }

        if (type.IsArray)
        {
            return Walk(type.GetElementType()!, visited);
        }

        if (HasMaskedMember(type))
        {
            return true;
        }

        foreach (var element in ElementTypes(type))
        {
            if (Walk(element, visited))
            {
                return true;
            }
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length == 0 && Walk(property.PropertyType, visited))
            {
                return true;
            }
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (Walk(field.FieldType, visited))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLeaf(Type type) =>
        type.IsPrimitive
        || type.IsEnum
        || type.IsPointer
        || type == typeof(string)
        || type == typeof(object)
        || type == typeof(decimal)
        || type == typeof(DateTime)
        || type == typeof(DateTimeOffset)
        || type == typeof(TimeSpan)
        || type == typeof(Guid)
        || typeof(Type).IsAssignableFrom(type)
        || typeof(Delegate).IsAssignableFrom(type);

    private static bool HasMaskedMember(Type type)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.IsDefined(typeof(MaskAttribute), inherit: true))
            {
                return true;
            }
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (field.IsDefined(typeof(MaskAttribute), inherit: true))
            {
                return true;
            }
        }

        // Records: the attribute usually sits on the primary-constructor parameter only.
        foreach (var constructor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
        {
            foreach (var parameter in constructor.GetParameters())
            {
                if (parameter.IsDefined(typeof(MaskAttribute), inherit: true))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Element types of the collection interfaces <paramref name="type"/> implements (dictionaries: key/value pairs).</summary>
    private static IEnumerable<Type> ElementTypes(Type type)
    {
        if (!typeof(IEnumerable).IsAssignableFrom(type))
        {
            yield break;
        }

        var interfaces = type.IsInterface ? [type, .. type.GetInterfaces()] : type.GetInterfaces();
        foreach (var candidate in interfaces)
        {
            if (candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                yield return candidate.GetGenericArguments()[0];
            }
        }
    }
}
