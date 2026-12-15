using System.Collections.Concurrent;
using System.Reflection;
using uCodeFirst.Attributes;
using uCodeFirst.DataTypes;

namespace uCodeFirst.Discovery;

/// <summary>
/// The one rule for a property's Umbraco alias: its data type attribute's <c>Alias</c> if set, otherwise the property
/// name with its first letter lowered. Sync (<see cref="DocumentTypeScanner"/>) and reading values
/// (<see cref="PublishedValueExtensions"/>) both go through it, so they can't disagree.
/// </summary>
internal static class PropertyAlias
{
    private static readonly ConcurrentDictionary<(Type Type, string PropertyName), string> ByModelProperty = new();

    public static string Of(PropertyInfo property, DataTypeBase dataType) =>
        dataType.Alias ?? DocumentTypeScanner.ToAlias(property.Name);

    /// <summary>
    /// The alias of the property <paramref name="propertyName"/> of a model: where it's declared on the model or a base
    /// class, else where a composition it implements declares it — the <c>[CompositionType]</c> interface, or the class
    /// of a <c>[CompositionOf]</c> one. A property declared nowhere with a data type attribute gets the name rule.
    /// </summary>
    public static string Resolve(Type modelType, string propertyName) =>
        ByModelProperty.GetOrAdd((modelType, propertyName[(propertyName.LastIndexOf('.') + 1)..]), // "ISeo.PageTitle": explicit implementation
            static key => Find(key.Type, key.PropertyName));

    private static string Find(Type modelType, string propertyName)
    {
        var sources = new[] { modelType }.Concat(modelType.GetInterfaces()
            .Select(i => i.IsDefined(typeof(CompositionTypeAttribute)) ? i : i.GetCustomAttribute<CompositionOfAttribute>()?.Type)
            .OfType<Type>());

        foreach (var source in sources)
        {
            if (Declared(source, propertyName) is { } property && property.GetCustomAttribute<DataTypeBase>() is { } dataType)
                return Of(property, dataType);
        }

        return DocumentTypeScanner.ToAlias(propertyName);
    }

    // The most derived declaration, without the AmbiguousMatchException GetProperty throws for "new" properties.
    private static PropertyInfo? Declared(Type type, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { } property)
                return property;
        }

        return null;
    }
}
