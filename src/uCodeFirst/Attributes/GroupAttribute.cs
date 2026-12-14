namespace uCodeFirst.Attributes;

/// <summary>
/// Assigns a property to a named backoffice tab or group. Properties without this attribute fall into
/// Umbraco's default "Content" tab.
/// </summary>
/// <remarks>
/// Without <see cref="Tab"/>, <c>name</c> is a top-level tab and the property sits directly on it. With
/// <see cref="Tab"/>, <c>name</c> is a group nested inside that tab — Umbraco's "Group" container type, e.g.
/// <c>[Group("Meta Tags", Tab = "SEO")]</c>. The tab/group's own alias, sort order and container type default
/// sensibly; declare a <see cref="PropertyGroupAttribute"/> on the class/interface only to override them.
/// <c>[Group(Groups.None)]</c> puts the property in no tab or group at all.
/// </remarks>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class GroupAttribute : Attribute
{
    /// <param name="name">Name of the tab/group as shown in the backoffice.</param>
    /// <param name="SortOrder">Sort order of the <em>property</em> within its tab/group.</param>
    public GroupAttribute(string name, int SortOrder = 0)
    {
        Name = name;
        this.SortOrder = SortOrder;
    }

    /// <summary>Name of the tab/group as shown in the backoffice.</summary>
    public string Name { get; }
    /// <summary>Sort order of the <em>property</em> within its tab/group.</summary>
    public int SortOrder { get; }
    /// <summary>
    /// Name of the tab this group is nested in. Leave unset for a property that sits directly on a top-level
    /// tab (or top-level group, see <see cref="PropertyGroupAttribute.IsGroup"/>).
    /// </summary>
    public string? Tab { get; set; }
}
