using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Decides, once per root data type, whether the value is a page and how to split it into
/// <c>data.items</c> and <c>metadata.pagination</c>. Sources, in order: <see cref="ResponseWrapperOptions.MapPagination{TSource,TItem}"/>,
/// <see cref="IPagedResult{T}"/>, <see cref="IPagedResult"/> (metadata only), strict duck typing.
/// </summary>
internal sealed class PaginationResolver(IOptions<ResponseWrapperOptions> options)
{
    private static readonly string[] DuckProperties =
        ["Items", "Page", "PageSize", "TotalPages", "TotalItems", "HasNextPage", "HasPreviousPage"];

    private static readonly MethodInfo FromInterfaceMethod =
        typeof(PaginationResolver).GetMethod(nameof(FromInterface), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo CleanFromObjectMethod =
        typeof(PaginationResolver).GetMethod(nameof(CleanFromObject), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly ResponseWrapperOptions _options = options.Value;
    private readonly ConcurrentDictionary<Type, Func<object, PageParts>?> _plans = new();

    public bool TryResolve(object value, out object data, out PaginationMetadata pagination)
    {
        var plan = _plans.GetOrAdd(value.GetType(), CreatePlan);
        if (plan is null)
        {
            data = value;
            pagination = null!;
            return false;
        }

        var parts = plan(value);
        data = parts.Data;
        pagination = parts.Pagination;
        return true;
    }

    private Func<object, PageParts>? CreatePlan(Type type)
    {
        if (_options.PaginationMappings.TryGetValue(type, out var mapping))
        {
            var clean = CreateCleanFactory(mapping.ItemType);
            return source => new PageParts(clean(mapping.Items(source)), mapping.Pagination(source));
        }

        var pagedInterface = FindPagedInterface(type);
        if (pagedInterface is not null)
        {
            var itemType = pagedInterface.GetGenericArguments()[0];
            return FromInterfaceMethod.MakeGenericMethod(itemType).CreateDelegate<Func<object, PageParts>>();
        }

        if (typeof(IPagedResult).IsAssignableFrom(type))
        {
            return source => new PageParts(source, ToMetadata((IPagedResult)source));
        }

        return _options.EnableDuckTypedPagination ? CreateDuckPlan(type) : null;
    }

    /// <summary>
    /// The <see cref="IPagedResult{T}"/> <paramref name="type"/> implements, or <paramref name="type"/> itself when it is
    /// that interface (a declared <c>IPagedResult&lt;T&gt;</c> return type).
    /// </summary>
    private static Type? FindPagedInterface(Type type) =>
        IsPagedInterface(type) ? type : Array.Find(type.GetInterfaces(), IsPagedInterface);

    private static bool IsPagedInterface(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IPagedResult<>);

    private static PageParts FromInterface<T>(object source)
    {
        var page = (IPagedResult<T>)source;
        return new PageParts(new CleanPagedResult<T> { Items = page.Items }, ToMetadata(page));
    }

    private static object CleanFromObject<T>(object items) => new CleanPagedResult<T> { Items = (IEnumerable<T>)items };

    private static Func<object, object> CreateCleanFactory(Type itemType) =>
        CleanFromObjectMethod.MakeGenericMethod(itemType).CreateDelegate<Func<object, object>>();

    private static PaginationMetadata ToMetadata(IPagedResult page) => new()
    {
        Page = page.Page,
        PageSize = page.PageSize,
        TotalPages = page.TotalPages,
        TotalItems = page.TotalItems,
        HasNextPage = page.HasNextPage,
        HasPreviousPage = page.HasPreviousPage,
    };

    /// <summary>
    /// The item type a value of <paramref name="type"/> is split into when it is wrapped (<c>data.items</c>), or
    /// <see langword="null"/> when it is not a page whose data is reshaped. Same rules and order as the runtime.
    /// </summary>
    internal static Type? GetItemType(Type type, ResponseWrapperOptions options)
    {
        if (!options.EnablePaginationMetadata)
        {
            return null;
        }

        if (options.PaginationMappings.TryGetValue(type, out var mapping))
        {
            return mapping.ItemType;
        }

        var pagedInterface = FindPagedInterface(type);
        if (pagedInterface is not null)
        {
            return pagedInterface.GetGenericArguments()[0];
        }

        if (typeof(IPagedResult).IsAssignableFrom(type) || !options.EnableDuckTypedPagination)
        {
            return null;
        }

        return TryGetDuckShape(type, out _, out var itemType) ? itemType : null;
    }

    /// <summary>
    /// A type is a duck-typed page only when its public readable properties are exactly the seven paging
    /// properties, so reshaping can never drop a property the user meant to return.
    /// </summary>
    private static bool TryGetDuckShape(Type type, out Dictionary<string, PropertyInfo> properties, out Type itemType)
    {
        properties = null!;
        itemType = null!;
        if (type.IsValueType || type.IsGenericTypeDefinition)
        {
            return false;
        }

        properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
            .ToDictionary(p => p.Name, StringComparer.Ordinal);

        if (properties.Count != DuckProperties.Length || !DuckProperties.All(properties.ContainsKey))
        {
            return false;
        }

        var items = FindEnumerableItemType(properties["Items"].PropertyType);
        if (items is null
            || properties["Page"].PropertyType != typeof(int)
            || properties["PageSize"].PropertyType != typeof(int)
            || properties["TotalPages"].PropertyType != typeof(int)
            || properties["TotalItems"].PropertyType is var total && total != typeof(int) && total != typeof(long)
            || properties["HasNextPage"].PropertyType != typeof(bool)
            || properties["HasPreviousPage"].PropertyType != typeof(bool))
        {
            return false;
        }

        itemType = items;
        return true;
    }

    /// <summary>Compiled accessors for a strict duck-typed page.</summary>
    private static Func<object, PageParts>? CreateDuckPlan(Type type)
    {
        if (!TryGetDuckShape(type, out var properties, out var itemType))
        {
            return null;
        }

        var source = Expression.Parameter(typeof(object), "source");
        var typed = Expression.Convert(source, type);
        Expression Read(string name) => Expression.Property(typed, properties[name]);

        var metadata = Expression.MemberInit(
            Expression.New(typeof(PaginationMetadata)),
            Expression.Bind(typeof(PaginationMetadata).GetProperty(nameof(PaginationMetadata.Page))!, Read("Page")),
            Expression.Bind(typeof(PaginationMetadata).GetProperty(nameof(PaginationMetadata.PageSize))!, Read("PageSize")),
            Expression.Bind(typeof(PaginationMetadata).GetProperty(nameof(PaginationMetadata.TotalPages))!, Read("TotalPages")),
            Expression.Bind(typeof(PaginationMetadata).GetProperty(nameof(PaginationMetadata.TotalItems))!,
                Expression.Convert(Read("TotalItems"), typeof(long))),
            Expression.Bind(typeof(PaginationMetadata).GetProperty(nameof(PaginationMetadata.HasNextPage))!, Read("HasNextPage")),
            Expression.Bind(typeof(PaginationMetadata).GetProperty(nameof(PaginationMetadata.HasPreviousPage))!, Read("HasPreviousPage")));

        var readMetadata = Expression.Lambda<Func<object, PaginationMetadata>>(metadata, source).Compile();
        var readItems = Expression.Lambda<Func<object, object>>(Expression.Convert(Read("Items"), typeof(object)), source).Compile();
        var clean = CreateCleanFactory(itemType);

        return value => new PageParts(clean(readItems(value) ?? Array.CreateInstance(itemType, 0)), readMetadata(value));
    }

    private static Type? FindEnumerableItemType(Type type)
    {
        if (type == typeof(string))
        {
            return null;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return type.GetGenericArguments()[0];
        }

        return type.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            ?.GetGenericArguments()[0];
    }

    private readonly record struct PageParts(object Data, PaginationMetadata Pagination);
}
