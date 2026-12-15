using System.Text;
using uCodeFirst.Discovery;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Strings;

namespace uCodeFirst.Sync;

internal sealed record ResolvedContainer(string Alias, string Name, PropertyGroupType Type, int SortOrder);

// The tabs/groups and property placement one content/media type definition resolves to, plus the diff and
// apply logic for them. Shared by ContentTypeSyncEngine and MediaTypeSyncEngine, and — crucially — by both
// their plan (dry-run) and sync paths: the plan reports exactly the differences sync would then apply, so a
// type that's already in sync is neither listed by the plan nor re-saved by sync.
//
// Resolution rules (see GroupAttribute / PropertyGroupAttribute for the public contract):
// - [Group(Groups.None)] properties sit in no container at all; everything below is about the rest.
// - Containers appear in the order their first property is declared. Top-level ones are Tabs unless a
//   [PropertyGroup(IsGroup = true)] says otherwise; ones nested via [Group(Tab = ...)] are always Groups.
// - Sort order: the [PropertyGroup] value, else the container's index among its siblings.
// - Alias: the [PropertyGroup] value, else an existing container with the derived alias, else an existing
//   container with the same name under the same parent (so a site adopting code-first keeps whatever aliases
//   its tabs were created with), else the derived alias. Nested aliases are "{tabAlias}/{groupAlias}".
internal sealed class ContentTypeLayout
{
    private readonly Dictionary<string, ResolvedContainer> _containerByProperty;

    private ContentTypeLayout(IReadOnlyList<ResolvedContainer> containers, Dictionary<string, ResolvedContainer> containerByProperty)
    {
        Containers = containers;
        _containerByProperty = containerByProperty;
    }

    public IReadOnlyList<ResolvedContainer> Containers { get; }

    /// <summary>The property's tab/group; null for a <c>[Group(Groups.None)]</c> property, which has none.</summary>
    public ResolvedContainer? ContainerFor(PropertyDefinition property) =>
        _containerByProperty.GetValueOrDefault(property.Alias);

    internal static bool IsUngrouped(PropertyDefinition property) =>
        property.TabName is null && string.IsNullOrEmpty(property.GroupName);

    public static ContentTypeLayout Resolve(
        IReadOnlyList<PropertyDefinition> properties,
        IReadOnlyList<PropertyGroupDeclaration>? declarations,
        IContentTypeBase? existing)
    {
        declarations ??= [];
        var existingGroups = existing?.PropertyGroups.ToList() ?? [];

        var rootNames = new List<string>();
        var childNamesByTab = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        properties = properties.Where(p => !IsUngrouped(p)).ToList();
        foreach (var property in properties)
        {
            var rootName = property.TabName ?? property.GroupName;
            if (!rootNames.Contains(rootName))
                rootNames.Add(rootName);

            if (property.TabName is null)
                continue;

            if (!childNamesByTab.TryGetValue(property.TabName, out var children))
                childNamesByTab[property.TabName] = children = [];
            if (!children.Contains(property.GroupName))
                children.Add(property.GroupName);
        }

        var containers = new List<ResolvedContainer>();
        var rootByName = new Dictionary<string, ResolvedContainer>(StringComparer.Ordinal);
        var nestedByName = new Dictionary<(string Tab, string Name), ResolvedContainer>();

        for (var i = 0; i < rootNames.Count; i++)
        {
            var name = rootNames[i];
            var declaration = declarations.FirstOrDefault(d => d.Tab is null && d.Name == name);
            var type = !childNamesByTab.ContainsKey(name) && declaration?.IsGroup == true
                ? PropertyGroupType.Group
                : PropertyGroupType.Tab;

            var alias = declaration?.Alias
                ?? MatchExisting(existingGroups, parentAlias: null, name)
                ?? DeriveAlias(name);

            var container = new ResolvedContainer(alias, name, type, declaration?.SortOrder ?? i);
            containers.Add(container);
            rootByName[name] = container;
        }

        foreach (var (tabName, childNames) in childNamesByTab)
        {
            var tab = rootByName[tabName];
            for (var i = 0; i < childNames.Count; i++)
            {
                var name = childNames[i];
                var declaration = declarations.FirstOrDefault(d => d.Tab == tabName && d.Name == name);

                var alias = declaration?.Alias
                    ?? MatchExisting(existingGroups, tab.Alias, name)
                    ?? $"{tab.Alias}/{DeriveAlias(name)}";

                var container = new ResolvedContainer(alias, name, PropertyGroupType.Group, declaration?.SortOrder ?? i);
                containers.Add(container);
                nestedByName[(tabName, name)] = container;
            }
        }

        var containerByProperty = new Dictionary<string, ResolvedContainer>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in properties)
        {
            containerByProperty[property.Alias] = property.TabName is null
                ? rootByName[property.GroupName]
                : nestedByName[(property.TabName, property.GroupName)];
        }

        return new ContentTypeLayout(containers, containerByProperty);
    }

    // An existing container this one should adopt, when no explicit alias was declared: first one with the
    // derived alias (the alias code-first would create), then one with the same name under the same parent.
    private static string? MatchExisting(IReadOnlyList<PropertyGroup> existingGroups, string? parentAlias, string name)
    {
        var siblings = existingGroups.Where(g => ParentAlias(g.Alias) is { } p
            ? parentAlias is not null && string.Equals(p, parentAlias, StringComparison.OrdinalIgnoreCase)
            : parentAlias is null).ToList();

        var derived = parentAlias is null ? DeriveAlias(name) : $"{parentAlias}/{DeriveAlias(name)}";

        return siblings.FirstOrDefault(g => string.Equals(g.Alias, derived, StringComparison.OrdinalIgnoreCase))?.Alias
            ?? siblings.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.Ordinal))?.Alias;
    }

    private static string? ParentAlias(string alias)
    {
        var separator = alias.LastIndexOf('/');
        return separator < 0 ? null : alias[..separator];
    }

    // "Meta Tags" → "metaTags", "SEO" → "sEO", "Content" → "content": the first character of the first word
    // is lowercased and later words are joined with their first character uppercased, non-alphanumerics
    // dropped. Matches the aliases Umbraco's backoffice has historically generated for tabs (and the ones
    // earlier uCodeFirst versions produced for single-word names).
    internal static string DeriveAlias(string name)
    {
        var builder = new StringBuilder(name.Length);
        var startOfWord = true;

        foreach (var c in name)
        {
            if (!char.IsLetterOrDigit(c))
            {
                startOfWord = true;
                continue;
            }

            if (builder.Length == 0)
                builder.Append(char.ToLowerInvariant(c));
            else if (startOfWord)
                builder.Append(char.ToUpperInvariant(c));
            else
                builder.Append(c);

            startOfWord = false;
        }

        return builder.ToString();
    }

    // ---- Diff ----------------------------------------------------------------------------------------

    public void DiffContainers(IContentTypeBase existing, List<string> changes)
    {
        foreach (var container in Containers)
        {
            var kind = container.Type == PropertyGroupType.Tab ? "tab" : "group";
            var group = FindGroup(existing, container.Alias);
            if (group is null)
            {
                changes.Add($"add {kind} '{container.Name}' ({container.Alias})");
                continue;
            }

            if (group.Name != container.Name)
                changes.Add($"{kind} '{container.Alias}': name '{group.Name}' → '{container.Name}'");
            if (group.Type != container.Type)
                changes.Add($"{kind} '{container.Alias}': type {group.Type} → {container.Type}");
            if (group.SortOrder != container.SortOrder)
                changes.Add($"{kind} '{container.Alias}': sort order {group.SortOrder} → {container.SortOrder}");
        }
    }

    public void DiffProperties(IContentTypeBase existing, IReadOnlyList<PropertyDefinition> properties, List<string> changes)
    {
        foreach (var property in properties)
        {
            var existingProperty = FindProperty(existing, property.Alias);
            if (existingProperty is null)
            {
                changes.Add($"add property '{property.Alias}'");
                continue;
            }

            var prefix = $"property '{property.Alias}'";
            Compare(changes, prefix, "name", existingProperty.Name, property.Name);
            Compare(changes, prefix, "description", existingProperty.Description ?? "", property.Description ?? "");
            Compare(changes, prefix, "mandatory", existingProperty.Mandatory, property.Mandatory);
            Compare(changes, prefix, "mandatory message", existingProperty.MandatoryMessage ?? "", property.MandatoryMessage ?? "");
            Compare(changes, prefix, "validation regex", existingProperty.ValidationRegExp ?? "", property.ValidationRegex ?? "");
            Compare(changes, prefix, "validation regex message", existingProperty.ValidationRegExpMessage ?? "", property.ValidationRegexMessage ?? "");
            Compare(changes, prefix, "label on top", existingProperty.LabelOnTop, property.LabelOnTop);
            Compare(changes, prefix, "sort order", existingProperty.SortOrder, property.SortOrder);
            Compare(changes, prefix, "variations", existingProperty.Variations, PropertyVariations(property));
            Compare(changes, prefix, "data type", existingProperty.DataTypeKey, property.DataType.GetDescriptor().Key);
            if (property.Key is { } key)
                Compare(changes, prefix, "key", existingProperty.Key, key);

            var currentContainer = ContainerOf(existing, existingProperty.Alias)?.Alias;
            var targetContainer = ContainerFor(property)?.Alias;
            if (!string.Equals(currentContainer, targetContainer, StringComparison.OrdinalIgnoreCase))
                changes.Add($"{prefix}: move from '{currentContainer ?? "(no group)"}' to '{targetContainer ?? "(no group)"}'");
        }
    }

    private static void Compare<T>(List<string> changes, string prefix, string field, T current, T target)
    {
        if (!EqualityComparer<T>.Default.Equals(current, target))
            changes.Add($"{prefix}: {field} '{current}' → '{target}'");
    }

    // ---- Apply ---------------------------------------------------------------------------------------

    public void ApplyContainers(IContentTypeBase contentType)
    {
        foreach (var container in Containers)
        {
            var group = FindGroup(contentType, container.Alias);
            if (group is null)
            {
                contentType.PropertyGroups.Add(new PropertyGroup(isPublishing: true)
                {
                    Alias = container.Alias,
                    Name = container.Name,
                    Type = container.Type,
                    SortOrder = container.SortOrder
                });
                continue;
            }

            group.Name = container.Name;
            group.Type = container.Type;
            group.SortOrder = container.SortOrder;
        }
    }

    public void ApplyProperties(
        IContentTypeBase contentType,
        IReadOnlyList<PropertyDefinition> properties,
        Dictionary<Guid, IDataType> dataTypeByKey,
        IShortStringHelper shortStringHelper,
        ILogger logger,
        string typeName)
    {
        foreach (var property in properties)
        {
            if (!dataTypeByKey.TryGetValue(property.DataType.GetDescriptor().Key, out var dataType))
            {
                logger.LogWarning("Data type for property '{Alias}' on '{Type}' not found — skipping.", property.Alias, typeName);
                continue;
            }

            var container = ContainerFor(property);
            var existingProperty = FindProperty(contentType, property.Alias);

            if (existingProperty is null)
            {
                var propertyType = new PropertyType(shortStringHelper, dataType, property.Alias);
                if (property.Key is { } key)
                    propertyType.Key = key;
                ApplyPropertyFields(propertyType, property);
                // The constructor only copies the data type's id/key when it HasIdentity; set them explicitly.
                SetDataType(propertyType, dataType);
                if (container is null)
                    contentType.AddPropertyType(propertyType);
                else
                    contentType.AddPropertyType(propertyType, container.Alias, container.Name);
                continue;
            }

            // Updated in place to keep the property type's id — and with it, all content stored against it.
            ApplyPropertyFields(existingProperty, property);
            // Umbraco persists a changed key on update (the property's id, and its content, stay the same).
            if (property.Key is { } declaredKey && existingProperty.Key != declaredKey)
                existingProperty.Key = declaredKey;
            if (existingProperty.DataTypeKey != dataType.Key)
                SetDataType(existingProperty, dataType);

            var currentContainer = ContainerOf(contentType, existingProperty.Alias);
            // A null group alias moves the property out of any container.
            if (!string.Equals(currentContainer?.Alias, container?.Alias, StringComparison.OrdinalIgnoreCase))
                contentType.MovePropertyType(existingProperty.Alias, container?.Alias!);
        }

        // Adding to (or moving into) a group whose collection already holds a property with the same sort order
        // makes Umbraco bump the newcomer to max + 1 — so sort orders are only final once every property has
        // reached its group.
        foreach (var property in properties)
        {
            if (FindProperty(contentType, property.Alias) is { } propertyType && propertyType.SortOrder != property.SortOrder)
                propertyType.SortOrder = property.SortOrder;
        }
    }

    private static void SetDataType(IPropertyType target, IDataType dataType)
    {
        target.DataTypeId = dataType.Id;
        target.DataTypeKey = dataType.Key;
        target.PropertyEditorAlias = dataType.EditorAlias;
        target.ValueStorageType = dataType.DatabaseType;
    }

    private static void ApplyPropertyFields(IPropertyType target, PropertyDefinition property)
    {
        target.Name = property.Name;
        target.Description = property.Description ?? string.Empty;
        target.Mandatory = property.Mandatory;
        target.MandatoryMessage = property.MandatoryMessage ?? string.Empty;
        target.ValidationRegExp = property.ValidationRegex ?? string.Empty;
        target.ValidationRegExpMessage = property.ValidationRegexMessage ?? string.Empty;
        target.LabelOnTop = property.LabelOnTop;
        target.SortOrder = property.SortOrder;
        target.Variations = PropertyVariations(property);
    }

    // ---- Destructive pruning -------------------------------------------------------------------------

    // Strategy.Destructive only. Own properties whose alias is no longer declared in C#, and the containers
    // that removing them would leave empty — never a container the current layout still uses. No provenance
    // tracking: anything hand-added in the backoffice on a code-first-managed type is pruned too.
    public (IReadOnlyList<IPropertyType> Properties, IReadOnlyList<PropertyGroup> Groups) FindStale(
        IContentTypeBase existing,
        IReadOnlyList<PropertyDefinition> properties)
    {
        var declared = properties.Select(p => p.Alias).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var staleProperties = existing.PropertyTypes.Where(pt => !declared.Contains(pt.Alias)).ToList();
        var staleAliases = staleProperties.Select(p => p.Alias).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var layoutAliases = Containers.Select(c => c.Alias).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var staleGroups = existing.PropertyGroups
            .Where(g => !layoutAliases.Contains(g.Alias)
                && g.PropertyTypes is { Count: > 0 } types
                && types.Any(pt => staleAliases.Contains(pt.Alias))
                && types.All(pt => staleAliases.Contains(pt.Alias)))
            .ToList();

        return (staleProperties, staleGroups);
    }

    public void DiffStale(IContentTypeBase existing, IReadOnlyList<PropertyDefinition> properties, string typeAlias, TypeSyncPlan? plan, List<string> changes)
    {
        var (staleProperties, staleGroups) = FindStale(existing, properties);
        foreach (var stale in staleProperties)
        {
            changes.Add($"prune property '{stale.Alias}'");
            plan?.PrunedProperties.Add(new PrunedProperty(typeAlias, stale.Alias));
        }

        foreach (var group in staleGroups)
        {
            changes.Add($"prune empty group '{group.Alias}'");
            plan?.PrunedGroups.Add(new PrunedGroup(typeAlias, group.Alias));
        }
    }

    public void ApplyStale(IContentTypeBase contentType, IReadOnlyList<PropertyDefinition> properties, string typeAlias, ILogger logger)
    {
        var (staleProperties, staleGroups) = FindStale(contentType, properties);
        foreach (var stale in staleProperties)
        {
            contentType.RemovePropertyType(stale.Alias);
            logger.LogInformation("Pruned stale property '{Alias}' from '{Type}' (Destructive).", stale.Alias, typeAlias);
        }

        foreach (var group in staleGroups)
        {
            contentType.PropertyGroups.Remove(group.Alias);
            logger.LogInformation("Pruned empty property group '{Group}' from '{Type}' (Destructive).", group.Alias, typeAlias);
        }
    }

    // ---- Shared helpers ------------------------------------------------------------------------------

    internal static ContentVariation PropertyVariations(PropertyDefinition property) =>
        property.VariesByCulture ? ContentVariation.Culture : ContentVariation.Nothing;

    private static PropertyGroup? FindGroup(IContentTypeBase contentType, string alias) =>
        contentType.PropertyGroups.FirstOrDefault(g => string.Equals(g.Alias, alias, StringComparison.OrdinalIgnoreCase));

    private static IPropertyType? FindProperty(IContentTypeBase contentType, string alias) =>
        contentType.PropertyTypes.FirstOrDefault(pt => string.Equals(pt.Alias, alias, StringComparison.OrdinalIgnoreCase));

    private static PropertyGroup? ContainerOf(IContentTypeBase contentType, string propertyAlias) =>
        contentType.PropertyGroups.FirstOrDefault(g => g.PropertyTypes?.Any(pt => pt.Alias == propertyAlias) == true);
}
