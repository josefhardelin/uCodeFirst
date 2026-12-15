using System.Text;
using uCodeFirst.Importer.USync;

namespace uCodeFirst.Importer.Generation;

/// <summary>
/// Turns uSync dictionary items into one <c>[DictionaryItem]</c> keys class: root items become fields of the class,
/// items with children become nested static classes (which is how uCodeFirst declares a parent item), their children
/// fields inside. Every field's value is the item's real key, so <c>DictionaryKeys.Search.NoResults</c> works directly
/// in <c>Umbraco.GetDictionaryValue(...)</c>. Every item, parent classes included, carries its uSync key as its
/// <c>Guid</c>, so the adopted site keeps its existing item identities. Only keys and hierarchy: sync never manages
/// translation text.
/// </summary>
internal sealed class DictionaryGenerator(string @namespace, string className = "DictionaryKeys", string newLine = "\n")
{
    private sealed class Node(USyncDictionaryItem item)
    {
        public USyncDictionaryItem Item { get; } = item;
        public List<Node> Children { get; } = [];
    }

    public string? Generate(IReadOnlyList<USyncDictionaryItem> items, ICollection<string> warnings)
    {
        if (items.Count == 0)
            return null;

        var byKey = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.OrderBy(i => i.ItemKey, StringComparer.Ordinal))
        {
            if (!byKey.TryAdd(item.ItemKey, new Node(item)))
                warnings.Add($"dictionary: key '{item.ItemKey}' appears more than once in uSync — only the first is declared.");
        }

        var roots = new List<Node>();
        foreach (var node in byKey.Values)
        {
            if (node.Item.ParentItemKey is not { } parentKey)
            {
                roots.Add(node);
            }
            else if (byKey.TryGetValue(parentKey, out var parent) && !IsAncestor(node, parent, byKey))
            {
                parent.Children.Add(node);
            }
            else
            {
                warnings.Add($"dictionary: '{node.Item.ItemKey}' has parent '{parentKey}', which isn't a uSync dictionary item (or forms a cycle) — declared at the root.");
                roots.Add(node);
            }
        }

        var nl = newLine;
        var code = new StringBuilder();
        code.Append("// Imported by uCodeFirst.Importer from the site's dictionary items. Declares dictionary keys and their hierarchy;").Append(nl);
        code.Append("// translations stay in the backoffice (sync never touches them). Re-running the importer overwrites this file.").Append(nl);
        code.Append("using uCodeFirst.Attributes;").Append(nl).Append(nl);
        code.Append("namespace ").Append(@namespace).Append(';').Append(nl).Append(nl);
        code.Append("public static class ").Append(className).Append(nl).Append('{').Append(nl);
        WriteMembers(code, roots, indent: "    ", enclosingName: className);
        code.Append('}').Append(nl);
        return code.ToString();
    }

    private static bool IsAncestor(Node node, Node candidateParent, IReadOnlyDictionary<string, Node> byKey)
    {
        var visited = new HashSet<Node>();
        for (var current = candidateParent; current is not null && visited.Add(current);)
        {
            if (current == node)
                return true;
            current = current.Item.ParentItemKey is { } key && byKey.TryGetValue(key, out var next) ? next : null;
        }

        return false;
    }

    private void WriteMembers(StringBuilder code, List<Node> nodes, string indent, string enclosingName, string? ownKey = null)
    {
        var nl = newLine;
        // A member can't share its enclosing type's name (CS0542), nor another member's.
        var used = new HashSet<string>(StringComparer.Ordinal) { enclosingName };
        var first = true;

        void Separate()
        {
            if (!first)
                code.Append(nl);
            first = false;
        }

        if (ownKey is not null)
        {
            Separate();
            used.Add("Key");
            code.Append(indent).Append("/// <summary>This parent item's own key (for lookups; the class itself declares the item).</summary>").Append(nl);
            code.Append(indent).Append("public const string Key = ").Append(CSharp.Literal(ownKey)).Append(';').Append(nl);
        }

        foreach (var leaf in nodes.Where(n => n.Children.Count == 0))
        {
            Separate();
            var name = Unique(CSharp.ToPascalIdentifier(leaf.Item.ItemKey), used);
            var value = name == leaf.Item.ItemKey ? $"nameof({name})" : CSharp.Literal(leaf.Item.ItemKey);
            code.Append(indent).Append(Attribute(alias: null, leaf.Item.Key)).Append(nl);
            code.Append(indent).Append("public const string ").Append(name).Append(" = ").Append(value).Append(';').Append(nl);
        }

        foreach (var parent in nodes.Where(n => n.Children.Count > 0))
        {
            Separate();
            var name = Unique(CSharp.ToPascalIdentifier(parent.Item.ItemKey), used);
            var alias = name == parent.Item.ItemKey ? null : parent.Item.ItemKey;
            code.Append(indent).Append(Attribute(alias, parent.Item.Key)).Append(nl);
            code.Append(indent).Append("public static class ").Append(name).Append(nl);
            code.Append(indent).Append('{').Append(nl);
            WriteMembers(code, parent.Children, indent + "    ", name, parent.Item.ItemKey);
            code.Append(indent).Append('}').Append(nl);
        }
    }

    private static string Attribute(string? alias, Guid key) => alias is null
        ? $"[DictionaryItem(Guid = \"{key:D}\")]"
        : $"[DictionaryItem(Alias = {CSharp.Literal(alias)}, Guid = \"{key:D}\")]";

    private static string Unique(string name, HashSet<string> used)
    {
        var candidate = name;
        for (var i = 2; !used.Add(candidate); i++)
            candidate = $"{name}{i}";
        return candidate;
    }
}
