namespace uCodeFirst.Attributes;

/// <summary>
/// Overrides the alias, sort order or container type of one tab/group used by this type's properties.
/// Optional — without it, a tab/group named in <see cref="GroupAttribute"/> gets a derived alias, a sort order
/// matching the order its first property is declared in, and (when top-level) the Tab container type.
/// </summary>
/// <remarks>
/// Mostly needed when adopting an existing site, where tabs/groups were created in the backoffice with
/// aliases and sort orders the defaults wouldn't reproduce:
/// <code>
/// [PropertyGroup("Hero", SortOrder = 20)]
/// [PropertyGroup("Meta Tags", Tab = "SEO", Alias = "sEO/metaTags")]
/// public interface ISeo { ... }
/// </code>
/// Matches a container by <see cref="Name"/> plus <see cref="Tab"/>, the same pair
/// <see cref="GroupAttribute"/> uses to place a property.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, AllowMultiple = true, Inherited = false)]
public sealed class PropertyGroupAttribute : Attribute
{
    private int? _sortOrder;
    private bool? _isGroup;

    /// <param name="name">Name of the tab/group, as used in <see cref="GroupAttribute"/>.</param>
    public PropertyGroupAttribute(string name) => Name = name;

    /// <summary>Name of the tab/group, as used in <see cref="GroupAttribute"/>.</summary>
    public string Name { get; }

    /// <summary>Name of the tab this group is nested in, as used in <see cref="GroupAttribute.Tab"/>. Null for a top-level tab/group.</summary>
    public string? Tab { get; set; }

    /// <summary>
    /// The container's full Umbraco alias — for a nested group that includes the tab, e.g. <c>"sEO/metaTags"</c>.
    /// When unset, an existing container with the same name (under the same tab) keeps whatever alias it already
    /// has; a new one gets an alias derived from its name.
    /// </summary>
    public string? Alias { get; set; }

    /// <summary>Sort order of the tab/group itself, relative to its siblings.</summary>
    public int SortOrder
    {
        get => _sortOrder ?? 0;
        set => _sortOrder = value;
    }

    /// <summary>
    /// For a top-level container only: true makes it a plain Group (shown without tabs) rather than a Tab.
    /// Containers nested via <see cref="Tab"/> are always Groups.
    /// </summary>
    public bool IsGroup
    {
        get => _isGroup ?? false;
        set => _isGroup = value;
    }

    internal int? ExplicitSortOrder => _sortOrder;
    internal bool? ExplicitIsGroup => _isGroup;
}
