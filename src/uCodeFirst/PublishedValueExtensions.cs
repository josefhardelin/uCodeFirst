using System.Runtime.CompilerServices;
using uCodeFirst.Discovery;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Extensions;

namespace uCodeFirst;

/// <summary>
/// Reads a model property's value without spelling out its alias: <c>public string? Heading => this.PropertyValue&lt;string&gt;(_publishedValueFallback);</c>.
/// The alias is the one sync uses — the data type attribute's <c>Alias</c> if set, otherwise the property name with its
/// first letter lowered — looked up on the property, its base classes or the composition declaring it (once per
/// model type and property). Call it straight from the property's getter: the property is found by the caller's
/// name. Anywhere else, use Umbraco's <c>Value&lt;T&gt;(fallback, alias)</c>.
/// </summary>
public static class PublishedValueExtensions
{
    public static T? PropertyValue<T>(this IPublishedContent content, IPublishedValueFallback publishedValueFallback,
        string? culture = null, string? segment = null, Fallback fallback = default, T? defaultValue = default,
        [CallerMemberName] string propertyName = "") =>
        content.Value(publishedValueFallback, PropertyAlias.Resolve(content.GetType(), propertyName), culture, segment, fallback, defaultValue);

    public static T? PropertyValue<T>(this IPublishedElement element, IPublishedValueFallback publishedValueFallback,
        string? culture = null, string? segment = null, Fallback fallback = default, T? defaultValue = default,
        [CallerMemberName] string propertyName = "") =>
        element.Value(publishedValueFallback, PropertyAlias.Resolve(element.GetType(), propertyName), culture, segment, fallback, defaultValue);
}
