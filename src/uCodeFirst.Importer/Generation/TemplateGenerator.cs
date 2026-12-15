using System.Text;
using uCodeFirst.Importer.USync;

namespace uCodeFirst.Importer.Generation;

/// <summary>The generated templates class, and the C# expression for each template alias (e.g. <c>"Templates.Home"</c>).</summary>
internal sealed record GeneratedTemplates(string ClassName, string Code, IReadOnlyDictionary<string, string> ConstByAlias);

/// <summary>
/// Turns uSync templates into one static class of <c>[Template]</c> consts — the shape uCodeFirst declares templates
/// in: each const's value is the template's alias, its master a sibling const via <c>Master =</c>, and its
/// <c>Guid</c> the uSync key, so the adopted site keeps its existing template identities. View content isn't
/// touched: sync never manages it.
/// </summary>
internal sealed class TemplateGenerator(string @namespace, string className = "Templates", string newLine = "\n")
{
    public GeneratedTemplates? Generate(IReadOnlyList<USyncTemplate> templates, ICollection<string> warnings)
    {
        if (templates.Count == 0)
            return null;

        var byAlias = new Dictionary<string, USyncTemplate>(StringComparer.OrdinalIgnoreCase);
        foreach (var template in templates.OrderBy(t => t.Alias, StringComparer.Ordinal))
        {
            if (!byAlias.TryAdd(template.Alias, template))
                warnings.Add($"template: alias '{template.Alias}' appears more than once in uSync — only the first is declared.");
        }

        // A member can't share its enclosing type's name (CS0542), nor another member's.
        var used = new HashSet<string>(StringComparer.Ordinal) { className };
        var fieldByAlias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var alias in byAlias.Keys)
            fieldByAlias[alias] = Unique(CSharp.ToPascalIdentifier(alias), used);

        var nl = newLine;
        var code = new StringBuilder();
        code.Append("// Imported by uCodeFirst.Importer from uSync's Templates folder. Declares which templates exist, their master").Append(nl);
        code.Append("// and key; view content stays in Views/ (sync never touches it). Re-running the importer overwrites this file.").Append(nl);
        code.Append("using uCodeFirst.Attributes;").Append(nl).Append(nl);
        code.Append("namespace ").Append(@namespace).Append(';').Append(nl).Append(nl);
        code.Append("public static class ").Append(className).Append(nl).Append('{').Append(nl);

        var first = true;
        foreach (var (alias, template) in byAlias)
        {
            if (!first)
                code.Append(nl);
            first = false;

            var args = new List<string>();
            if (template.ParentAlias is { } parent)
            {
                if (fieldByAlias.TryGetValue(parent, out var masterField))
                    args.Add($"Master = {masterField}");
                else
                    warnings.Add($"template: '{alias}' has master '{parent}', which isn't a uSync template — declared without one.");
            }

            args.Add($"Guid = \"{template.Key:D}\"");

            var name = fieldByAlias[alias];
            var value = name == alias ? $"nameof({name})" : CSharp.Literal(alias);
            code.Append("    [Template(").Append(string.Join(", ", args)).Append(")]").Append(nl);
            code.Append("    public const string ").Append(name).Append(" = ").Append(value).Append(';').Append(nl);
        }

        code.Append('}').Append(nl);
        return new GeneratedTemplates(className, code.ToString(),
            fieldByAlias.ToDictionary(p => p.Key, p => $"{className}.{p.Value}", StringComparer.OrdinalIgnoreCase));
    }

    private static string Unique(string name, HashSet<string> used)
    {
        var candidate = name;
        for (var i = 2; !used.Add(candidate); i++)
            candidate = $"{name}{i}";
        return candidate;
    }
}
