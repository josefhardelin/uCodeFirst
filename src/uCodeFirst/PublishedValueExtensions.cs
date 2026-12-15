using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using uCodeFirst.Discovery;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Extensions;

namespace uCodeFirst;

/// <summary>
/// Reads a model property's value without spelling out its alias. The alias is the one sync uses — the data type
/// attribute's <c>Alias</c> if set, otherwise the property name with its first letter lowered — looked up on the
/// property, its base classes or the composition declaring it (once per model type and property).
/// </summary>
public static class PublishedValueExtensions
{
    /// <summary>
    /// For a model's property getter: <c>public string? Heading => this.PropertyValue&lt;string&gt;(_publishedValueFallback);</c>.
    /// The property is found by the caller's name, so call it straight from the getter; anywhere else, use
    /// <see cref="PropertyValueFor{TModel,TValue}(TModel,Expression{Func{TModel,TValue}},string?,string?,Fallback,TValue?)"/>.
    /// </summary>
    public static T? PropertyValue<T>(this IPublishedContent content, IPublishedValueFallback publishedValueFallback,
        string? culture = null, string? segment = null, Fallback fallback = default, T? defaultValue = default,
        [CallerMemberName] string propertyName = "") =>
        content.Value(publishedValueFallback, PropertyAlias.Resolve(content.GetType(), propertyName), culture, segment, fallback, defaultValue);

    /// <inheritdoc cref="PropertyValue{T}(IPublishedContent,IPublishedValueFallback,string?,string?,Fallback,T?,string)"/>
    public static T? PropertyValue<T>(this IPublishedElement element, IPublishedValueFallback publishedValueFallback,
        string? culture = null, string? segment = null, Fallback fallback = default, T? defaultValue = default,
        [CallerMemberName] string propertyName = "") =>
        element.Value(publishedValueFallback, PropertyAlias.Resolve(element.GetType(), propertyName), culture, segment, fallback, defaultValue);

    /// <summary>
    /// A model property's value in another culture or segment: <c>startPage.PropertyValueFor(x =&gt; x.Heading, "sv")</c>.
    /// Use it instead of Umbraco's <c>ValueFor</c>, which needs ModelsBuilder's <c>[ImplementPropertyType]</c> on the
    /// property to find the alias, and throws without it.
    /// </summary>
    public static TValue? PropertyValueFor<TModel, TValue>(this TModel model, Expression<Func<TModel, TValue>> property,
        string? culture = null, string? segment = null, Fallback fallback = default, TValue? defaultValue = default)
        where TModel : IPublishedElement =>
        model.PropertyValueFor(StaticServiceProvider.Instance.GetRequiredService<IPublishedValueFallback>(), property, culture, segment, fallback, defaultValue);

    /// <inheritdoc cref="PropertyValueFor{TModel,TValue}(TModel,Expression{Func{TModel,TValue}},string?,string?,Fallback,TValue?)"/>
    public static TValue? PropertyValueFor<TModel, TValue>(this TModel model, IPublishedValueFallback publishedValueFallback,
        Expression<Func<TModel, TValue>> property, string? culture = null, string? segment = null, Fallback fallback = default,
        TValue? defaultValue = default)
        where TModel : IPublishedElement
    {
        var alias = PropertyAlias.Resolve(model.GetType(), PropertyName(property));
        return model is IPublishedContent content
            ? content.Value(publishedValueFallback, alias, culture, segment, fallback, defaultValue)
            : model.Value(publishedValueFallback, alias, culture, segment, fallback, defaultValue);
    }

    private static string PropertyName<TModel, TValue>(Expression<Func<TModel, TValue>> property)
    {
        var body = property.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : property.Body;
        return body is MemberExpression { Member: PropertyInfo member, Expression: ParameterExpression }
            ? member.Name
            : throw new ArgumentException($"Expected a property of the model, like 'x => x.Heading', not '{property}'.", nameof(property));
    }
}
