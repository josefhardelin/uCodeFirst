using uCodeFirst.DataTypes;
using uCodeFirst.Discovery;
using uCodeFirst.Importer.USync;
using uCodeFirst.Sync;
using Umbraco.Cms.Core.Models;

namespace uCodeFirst.Importer.Generation;

/// <summary>
/// Works out which <c>[PropertyGroup]</c> declarations a content type needs for sync to lay its tabs and groups
/// out exactly as uSync has them. It starts from a full declaration of every container and drops each setting the
/// sync's own resolution (<see cref="ContentTypeLayout.Resolve"/>) already reproduces, so the result is checked
/// against the real thing rather than a re-implementation of its defaults.
/// </summary>
internal static class GroupLayout
{
    private static readonly DataTypeBase Placeholder = new TextString();

    /// <summary>The <c>[Group]</c> name and tab for a property; null when uSync puts it in no container.</summary>
    public static (string Group, string? Tab)? Placement(USyncContentType contentType, USyncProperty property)
    {
        var container = contentType.Container(property.ContainerAlias);
        return container is null ? null : (container.Name, contentType.ParentOf(container)?.Name);
    }

    /// <param name="contentType">The uSync content type.</param>
    /// <param name="ownProperties">Its own properties, in the order they're declared in the model class.</param>
    /// <param name="warnings">Receives a warning when the layout can't be reproduced.</param>
    public static IReadOnlyList<PropertyGroupDeclaration> Declarations(
        USyncContentType contentType,
        IReadOnlyList<USyncProperty> ownProperties,
        ICollection<string> warnings)
    {
        var placed = ownProperties.Where(p => contentType.Container(p.ContainerAlias) is not null).ToList();
        var definitions = placed.Select(p =>
        {
            var (group, tab) = Placement(contentType, p)!.Value;
            return new PropertyDefinition(p.Alias, p.Name, group, p.SortOrder, Mandatory: false, Description: null,
                DataType: Placeholder, VariesByCulture: false, TabName: tab);
        }).ToList();

        // Every container a property sits in, tabs before the groups nested in them.
        var used = new List<USyncContainer>();
        foreach (var property in placed)
        {
            var container = contentType.Container(property.ContainerAlias)!;
            if (contentType.ParentOf(container) is { } parent && !used.Contains(parent))
                used.Add(parent);
            if (!used.Contains(container))
                used.Add(container);
        }

        var declarations = used.Select(c => new PropertyGroupDeclaration(
            Name: c.Name,
            Tab: contentType.ParentOf(c)?.Name,
            Alias: c.Alias,
            SortOrder: c.SortOrder,
            IsGroup: contentType.ParentOf(c) is null ? !c.IsTab : null)).ToList();

        bool Reproduces(IReadOnlyList<PropertyGroupDeclaration> candidate) =>
            ReproducesLayout(contentType, placed, definitions, candidate);

        if (!Reproduces(declarations))
        {
            warnings.Add($"{contentType.Alias}: its tabs/groups can't be reproduced exactly (e.g. two sibling containers share a name) — review the [PropertyGroup] declarations.");
            return declarations;
        }

        for (var i = 0; i < declarations.Count; i++)
        {
            var container = used[i];
            Func<PropertyGroupDeclaration, PropertyGroupDeclaration>[] simplifications =
            [
                d => d with { Alias = null },
                d => d with { IsGroup = null },
                // A container's default sort order is its position among siblings in property order, which a later
                // edit to the class could change — so it's only left implicit when it can't depend on that order.
                d => IsOnlyChildAtZero(contentType, used, container) ? d with { SortOrder = null } : d,
            ];

            foreach (var simplify in simplifications)
            {
                var candidate = declarations.ToList();
                candidate[i] = simplify(declarations[i]);
                if (candidate[i] != declarations[i] && Reproduces(candidate))
                    declarations = candidate;
            }
        }

        return declarations.Where(d => d.Alias is not null || d.SortOrder is not null || d.IsGroup is not null).ToList();
    }

    private static bool IsOnlyChildAtZero(USyncContentType contentType, List<USyncContainer> used, USyncContainer container) =>
        container.SortOrder == 0
        && used.Count(c => contentType.ParentOf(c) == contentType.ParentOf(container)) == 1;

    private static bool ReproducesLayout(
        USyncContentType contentType,
        IReadOnlyList<USyncProperty> placed,
        IReadOnlyList<PropertyDefinition> definitions,
        IReadOnlyList<PropertyGroupDeclaration> declarations)
    {
        var layout = ContentTypeLayout.Resolve(definitions, declarations, existing: null);

        for (var i = 0; i < placed.Count; i++)
        {
            var target = contentType.Container(placed[i].ContainerAlias)!;
            var parent = contentType.ParentOf(target);
            var resolved = layout.ContainerFor(definitions[i])!;

            var expectedType = parent is not null || !target.IsTab ? PropertyGroupType.Group : PropertyGroupType.Tab;
            if (!Same(resolved, target, expectedType))
                return false;

            if (parent is null)
                continue;

            var slash = resolved.Alias.LastIndexOf('/');
            var resolvedParent = slash < 0 ? null : layout.Containers.FirstOrDefault(c => c.Alias == resolved.Alias[..slash]);
            if (resolvedParent is null || !Same(resolvedParent, parent, PropertyGroupType.Tab))
                return false;
        }

        return true;
    }

    private static bool Same(ResolvedContainer resolved, USyncContainer target, PropertyGroupType type) =>
        resolved.Alias == target.Alias
        && resolved.Name == target.Name
        && resolved.Type == type
        && resolved.SortOrder == target.SortOrder;
}
