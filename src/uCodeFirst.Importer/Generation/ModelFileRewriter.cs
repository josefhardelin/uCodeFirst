using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using uCodeFirst.Importer.USync;
using Umbraco.Cms.Core;

namespace uCodeFirst.Importer.Generation;

/// <summary>Everything the rewriter needs to know about the whole import, not just the file at hand.</summary>
internal sealed class ImportContext
{
    public required IReadOnlyDictionary<string, USyncContentType> ContentTypesByAlias { get; init; }
    public required IReadOnlyDictionary<Guid, GeneratedDataType> DataTypesByKey { get; init; }

    /// <summary>Content type alias → model class name, for every imported model.</summary>
    public required IReadOnlyDictionary<string, string> ClassNameByAlias { get; init; }

    /// <summary>Model class name → its ModelsBuilder mixin interface ("SEO" → "ISEO"), for composition targets.</summary>
    public required IReadOnlyDictionary<string, string> CompositionFaceByClass { get; init; }

    /// <summary>Every type declared in the models namespace, to spot attribute names they would shadow.</summary>
    public required ISet<string> ModelTypeNames { get; init; }

    public required string DataTypesNamespace { get; init; }

    /// <summary>ModelsBuilder's static mixin getters (<c>SeoMixin.GetMetaTitle</c>), by class and method name.</summary>
    public IReadOnlyDictionary<(string Class, string Method), ValueRead> StaticGetters { get; init; } = new Dictionary<(string, string), ValueRead>();

    /// <summary>Template alias → the generated const that holds it ("home" → "Templates.Home").</summary>
    public IReadOnlyDictionary<string, string> TemplateConstByAlias { get; init; } = new Dictionary<string, string>();

    public List<string> Warnings { get; } = [];
}

/// <summary>A ModelsBuilder <c>x.Value&lt;T&gt;(fallback, "alias")</c> read: its type argument and alias.</summary>
internal sealed record ValueRead(string TypeArgument, string Alias);

/// <summary>
/// Adds uCodeFirst attributes to one ModelsBuilder file and leaves everything else in it byte-for-byte as it was:
/// the attributes are inserted as lines at positions found with Roslyn, not by re-printing the syntax tree.
/// </summary>
internal sealed class ModelFileRewriter(ImportContext context)
{
    private const string AttributesNamespace = "uCodeFirst.Attributes";

    // Namespaces only some files need a using for (e.g. "uCodeFirst" for Groups.None), collected per file.
    private readonly HashSet<string> _extraNamespaces = [];

    public string Rewrite(ModelFile file)
    {
        _extraNamespaces.Clear();
        var source = SourceText.From(file.Text);
        var changes = new List<TextChange>();
        var unit = file.Text.Contains("\n\t", StringComparison.Ordinal) ? "\t" : "    ";

        foreach (var model in file.Models)
        {
            if (!context.ContentTypesByAlias.TryGetValue(model.Alias, out var contentType))
                continue;

            var declaredProperties = model.Declaration.Members.OfType<PropertyDeclarationSyntax>()
                .Select(p => (Syntax: p, Implements: ModelFile.FindAttribute(p.AttributeLists, "ImplementPropertyType"),
                    Alias: ModelFile.AttributeArgument(p.AttributeLists, "ImplementPropertyType")))
                .Where(p => p.Alias is not null)
                .ToList();

            var ownByAlias = contentType.Properties.ToDictionary(p => p.Alias, StringComparer.OrdinalIgnoreCase);
            var own = declaredProperties.Where(p => ownByAlias.ContainsKey(p.Alias!)).ToList();

            foreach (var missing in contentType.Properties.Where(p => own.All(o => !string.Equals(o.Alias, p.Alias, StringComparison.OrdinalIgnoreCase))))
                context.Warnings.Add($"{contentType.Alias}: property '{missing.Alias}' has no model property — it isn't declared in code, and the Destructive strategy would delete it.");

            CheckCompositions(model, contentType);

            var typeLines = TypeAttributes(contentType, model, own.Select(p => ownByAlias[p.Alias!]).ToList());
            changes.Add(InsertLinesBefore(source, model.Declaration.SpanStart, typeLines, unit, file.NewLine));

            // [ImplementPropertyType] is only read by ModelsBuilder: own properties get uCodeFirst's attributes in its
            // place, and every getter reads by the property name instead (PropertyValue), or by the alias where
            // nothing in code would tell PropertyValue it differs from the name.
            var withAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (syntax, implements, alias) in declaredProperties)
            {
                var ownProperty = ownByAlias.GetValueOrDefault(alias!);
                var lines = ownProperty is null ? [] : PropertyAttributes(contentType, ownProperty, syntax.Identifier.Text);
                if (ownProperty is not null && context.DataTypesByKey.ContainsKey(ownProperty.DataTypeKey))
                    withAttributes.Add(alias!);
                changes.AddRange(ReplaceAttributeList(source, implements!.Value, lines, unit, file.NewLine));

                if (Getter(model, syntax) is { } getter)
                    changes.Add(new TextChange(getter.Span, ValueCall(getter, syntax.Identifier.Text, withAttributes.Contains(getter.Read.Alias))));
            }

            // Inlined into every getter above (in this file and the composing types'), so nothing calls them.
            foreach (var method in model.Declaration.Members.OfType<MethodDeclarationSyntax>()
                         .Where(m => context.StaticGetters.ContainsKey((model.Name, m.Identifier.Text))))
                changes.Add(new TextChange(WholeLines(source, method.FullSpan), ""));
        }

        foreach (var face in file.Interfaces)
        {
            var owner = file.Models.FirstOrDefault(m =>
                context.ContentTypesByAlias.ContainsKey(m.Alias)
                && context.CompositionFaceByClass.TryGetValue(m.Name, out var faceName)
                && faceName == face.Identifier.Text);
            if (owner is null)
                continue;

            var nestedFaces = ModelFile.BaseTypeNames(face).Where(context.CompositionFaceByClass.Values.Contains).ToList();
            if (nestedFaces.Count > 0)
                context.Warnings.Add($"{owner.Alias}: composes {string.Join(", ", nestedFaces)} itself. Every type composing {owner.Name} would then also compose those directly, which Umbraco doesn't — review.");

            changes.Add(InsertLinesBefore(source, face.SpanStart,
                [$"[{Attribute("CompositionOf")}(typeof({owner.Name}))]"], unit, file.NewLine));
        }

        if (changes.Count == 0)
            return file.Text;

        changes.AddRange(HeaderAndUsings(file, source));
        return source.WithChanges(changes.OrderBy(c => c.Span.Start)).ToString();
    }

    private void CheckCompositions(ModelClass model, USyncContentType contentType)
    {
        var faceTargets = context.CompositionFaceByClass.ToDictionary(kv => kv.Value, kv => kv.Key);
        var implemented = ModelFile.BaseTypeNames(model.Declaration)
            .Where(faceTargets.ContainsKey)
            .Select(face => faceTargets[face])
            .Where(target => target != model.Name)
            .ToHashSet();

        var expected = contentType.Compositions
            .Select(c => context.ClassNameByAlias.TryGetValue(c.Alias, out var name) ? name : $"<{c.Alias}>")
            .ToHashSet();

        if (!implemented.SetEquals(expected))
            context.Warnings.Add($"{contentType.Alias}: uSync composes [{string.Join(", ", expected.Order())}] but the model implements the composition interfaces of [{string.Join(", ", implemented.Order())}].");
    }

    private List<string> TypeAttributes(USyncContentType contentType, ModelClass model, IReadOnlyList<USyncProperty> own)
    {
        var args = new List<string> { CSharp.Literal(contentType.Name) };

        if (contentType.Alias != CSharp.DefaultAlias(model.Name))
            args.Add($"Alias: {CSharp.Literal(contentType.Alias)}");

        var (icon, color) = SplitIcon(contentType);
        if (icon is not null)
            args.Add($"Icon: {CSharp.Literal(icon)}");
        if (color is not null)
            args.Add($"Color: {CSharp.Literal(color)}");
        if (contentType.Description is not null)
            args.Add($"Description: {CSharp.Literal(contentType.Description)}");
        if (contentType.AllowAtRoot && !contentType.IsElement)
            args.Add("AllowedAtRoot: true");
        if (contentType.Folder is not null)
            args.Add($"Folder: {CSharp.Literal(contentType.Folder)}");
        if (contentType.DefaultTemplate is not null && !contentType.IsElement)
            args.Add($"DefaultTemplate: {context.TemplateConstByAlias.GetValueOrDefault(contentType.DefaultTemplate, CSharp.Literal(contentType.DefaultTemplate))}");
        if (contentType.VariesByCulture)
            args.Add("VariesByCulture: true");
        if (IsContainer(contentType))
            args.Add("IsContainer: true");

        if (!contentType.IsElement)
        {
            if (contentType.PreventCleanup)
                args.Add("PreventCleanup: true");
            if (contentType.KeepAllVersionsNewerThanDays is { } keepAll)
                args.Add($"KeepAllVersionsNewerThanDays: {keepAll}");
            if (contentType.KeepLatestVersionPerDayForDays is { } keepLatest)
                args.Add($"KeepLatestVersionPerDayForDays: {keepLatest}");
        }
        else
        {
            WarnElementSettings(contentType);
        }

        WarnUnsupported(contentType);
        args.Add($"Guid = \"{contentType.Key:D}\"");

        var lines = Wrap(Attribute(contentType.IsElement ? "ElementType" : "DocumentType"), args);

        var children = contentType.AllowedChildren
            .Select(c => context.ClassNameByAlias.TryGetValue(c.Alias, out var name) ? name : null)
            .ToList();
        foreach (var unresolved in contentType.AllowedChildren.Where((_, i) => children[i] is null))
            context.Warnings.Add($"{contentType.Alias}: allowed child '{unresolved.Alias}' has no imported model — left out of [AllowedChildren].");
        if (children.Any(c => c is not null))
            lines.AddRange(Wrap(Attribute("AllowedChildren"), children.OfType<string>().Select(c => $"typeof({c})").ToList()));

        foreach (var declaration in GroupLayout.Declarations(contentType, own, context.Warnings))
        {
            var groupArgs = new List<string> { CSharp.Literal(declaration.Name) };
            if (declaration.Tab is not null)
                groupArgs.Add($"Tab = {CSharp.Literal(declaration.Tab)}");
            if (declaration.Alias is not null)
                groupArgs.Add($"Alias = {CSharp.Literal(declaration.Alias)}");
            if (declaration.SortOrder is { } sortOrder)
                groupArgs.Add($"SortOrder = {sortOrder}");
            if (declaration.IsGroup is { } isGroup)
                groupArgs.Add($"IsGroup = {CSharp.Literal(isGroup)}");
            lines.Add($"[{Attribute("PropertyGroup")}({string.Join(", ", groupArgs)})]");
        }

        return lines;
    }

    private List<string> PropertyAttributes(USyncContentType contentType, USyncProperty property, string propertyName)
    {
        if (!context.DataTypesByKey.TryGetValue(property.DataTypeKey, out var dataType))
        {
            context.Warnings.Add($"{contentType.Alias}.{property.Alias}: data type {property.DataTypeKey} isn't in uSync's DataTypes — property left undeclared.");
            return [$"// uCodeFirst.Importer: data type {property.DataTypeKey} wasn't found in uSync, so this property isn't declared for sync."];
        }

        var lines = new List<string>();

        if (GroupLayout.Placement(contentType, property) is var (group, tab))
        {
            var groupArgs = CSharp.Literal(group)
                + (property.SortOrder != 0 ? $", SortOrder: {property.SortOrder}" : "")
                + (tab is not null ? $", Tab = {CSharp.Literal(tab)}" : "");
            lines.Add($"[{Attribute("Group")}({groupArgs})]");
        }
        else
        {
            // In no tab/group at all in uSync (Umbraco allows that).
            var groups = Qualified("Groups", "uCodeFirst");
            if (!groups.StartsWith("global::", StringComparison.Ordinal))
                _extraNamespaces.Add("uCodeFirst");
            lines.Add($"[{Attribute("Group")}({groups}.None{(property.SortOrder != 0 ? $", SortOrder: {property.SortOrder}" : "")})]");
            if (property.ContainerAlias is not null)
                context.Warnings.Add($"{contentType.Alias}.{property.Alias}: uSync puts it in '{property.ContainerAlias}', which isn't in the type's tabs — declared in no group.");
        }

        if (!property.Variations.Equals("Culture", StringComparison.OrdinalIgnoreCase) && !property.Variations.Equals("Nothing", StringComparison.OrdinalIgnoreCase))
            context.Warnings.Add($"{contentType.Alias}.{property.Alias}: variations '{property.Variations}' — only culture variation is supported.");

        var args = new List<string>();
        if (property.Name != propertyName)
            args.Add($"Name = {CSharp.Literal(property.Name)}");
        if (property.Alias != CSharp.DefaultAlias(propertyName))
            args.Add($"Alias = {CSharp.Literal(property.Alias)}");
        if (property.Description is not null)
            args.Add($"Description = {CSharp.Literal(property.Description)}");
        if (property.Mandatory)
            args.Add("Mandatory = true");
        if (property.MandatoryMessage is not null)
            args.Add($"MandatoryMessage = {CSharp.Literal(property.MandatoryMessage)}");
        if (property.ValidationRegex is not null)
            args.Add($"ValidationRegex = {CSharp.Literal(property.ValidationRegex)}");
        if (property.ValidationRegexMessage is not null)
            args.Add($"ValidationRegexMessage = {CSharp.Literal(property.ValidationRegexMessage)}");
        if (property.LabelOnTop)
            args.Add("LabelOnTop = true");
        if (property.VariesByCulture)
            args.Add("VariesByCulture = true");
        if (property.Key != Guid.Empty)
            args.Add($"Guid = \"{property.Key:D}\"");

        var name = DataTypeAttribute(dataType.ClassName);
        lines.Add(args.Count == 0 ? $"[{name}]" : $"[{name}({string.Join(", ", args)})]");
        return lines;
    }

    private (string? Icon, string? Color) SplitIcon(USyncContentType contentType)
    {
        var raw = contentType.Icon?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            context.Warnings.Add($"{contentType.Alias}: has no icon in uSync — sync will set 'icon-document'.");
            return (null, null);
        }

        var space = raw.IndexOf(' ');
        var icon = space < 0 ? raw : raw[..space];
        var color = space < 0 ? null : raw[(space + 1)..].Trim();
        // "icon-document" is what sync uses when no icon is set.
        return (icon == "icon-document" ? null : icon, string.IsNullOrEmpty(color) ? null : color);
    }

    private static bool IsContainer(USyncContentType contentType) =>
        contentType.ListView == Constants.DataTypes.Guids.ListViewContentGuid;

    private void WarnUnsupported(USyncContentType contentType)
    {
        if (contentType.ListView != Guid.Empty && !IsContainer(contentType))
            context.Warnings.Add($"{contentType.Alias}: uses list view {contentType.ListView}; uCodeFirst only sets the default content list view (IsContainer) — sync would switch it.");

        if (!contentType.Variations.Equals("Culture", StringComparison.OrdinalIgnoreCase) && !contentType.Variations.Equals("Nothing", StringComparison.OrdinalIgnoreCase))
            context.Warnings.Add($"{contentType.Alias}: variations '{contentType.Variations}' — only culture variation is supported.");

        if (contentType.IsElement)
            return;

        var allowed = contentType.AllowedTemplates;
        var templatesMatch = contentType.DefaultTemplate is null
            ? allowed.Count == 0
            : allowed.Count == 1 && string.Equals(allowed[0], contentType.DefaultTemplate, StringComparison.OrdinalIgnoreCase);
        if (!templatesMatch)
            context.Warnings.Add($"{contentType.Alias}: allowed templates [{string.Join(", ", allowed)}] with default '{contentType.DefaultTemplate}' — uCodeFirst allows exactly the default template, so sync would change this.");
    }

    private void WarnElementSettings(USyncContentType contentType)
    {
        if (contentType.AllowAtRoot || contentType.DefaultTemplate is not null || contentType.AllowedTemplates.Count > 0
            || contentType.AllowedChildren.Count > 0 || contentType.PreventCleanup
            || contentType.KeepAllVersionsNewerThanDays is not null || contentType.KeepLatestVersionPerDayForDays is not null)
        {
            context.Warnings.Add($"{contentType.Alias}: element type with allowed-at-root, templates, allowed children or history cleanup set — [ElementType] can't express these, so sync would clear them.");
        }
    }

    // ---- Getters --------------------------------------------------------------------------------------------------

    /// <summary>
    /// ModelsBuilder's static mixin getters in <paramref name="files"/>: <c>static T GetX(IX that, IPublishedValueFallback f)
    /// => that.Value&lt;T&gt;(f, "alias")</c>, by class and method name.
    /// </summary>
    public static Dictionary<(string Class, string Method), ValueRead> FindStaticGetters(IEnumerable<ModelFile> files)
    {
        var getters = new Dictionary<(string, string), ValueRead>();
        foreach (var type in files.SelectMany(f => f.Root.DescendantNodes().OfType<ClassDeclarationSyntax>()))
        {
            foreach (var method in type.Members.OfType<MethodDeclarationSyntax>())
            {
                if (method.Modifiers.Any(SyntaxKind.StaticKeyword) && method.ParameterList.Parameters.Count == 2
                    && method.ExpressionBody?.Expression is InvocationExpressionSyntax body
                    && ValueRead(body, method.ParameterList.Parameters[0].Identifier.Text) is { } read)
                    getters[(type.Identifier.Text, method.Identifier.Text)] = read.Read;
            }
        }

        return getters;
    }

    // "receiver.Value<T>(fallback, "alias")", with the receiver named.
    private static (ValueRead Read, ExpressionSyntax Fallback)? ValueRead(InvocationExpressionSyntax invocation, string receiver) =>
        invocation is
        {
            Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.Text: "Value", TypeArgumentList.Arguments: [var type] } } access,
            ArgumentList.Arguments: [var fallback, { Expression: LiteralExpressionSyntax alias }],
        } && alias.IsKind(SyntaxKind.StringLiteralExpression) && access.Expression.ToString() == receiver
            ? (new ValueRead(type.ToString(), alias.Token.ValueText), fallback.Expression)
            : null;

    // A property's getter: "this.Value<T>(fallback, "alias")", or a call to a static mixin getter "[X.]GetY(this, fallback)".
    private (TextSpan Span, ValueRead Read, string Fallback)? Getter(ModelClass model, PropertyDeclarationSyntax property)
    {
        if (property.ExpressionBody?.Expression is not InvocationExpressionSyntax invocation)
            return null;

        if (ValueRead(invocation, "this") is { } read)
            return (invocation.Span, read.Read, read.Fallback.ToString());

        var (owner, method) = invocation.Expression switch
        {
            IdentifierNameSyntax name => (model.Name, name.Identifier.Text),
            MemberAccessExpressionSyntax { Expression: var qualifier, Name: IdentifierNameSyntax name } => (LastName(qualifier), name.Identifier.Text),
            _ => (null, null),
        };
        return owner is not null && invocation.ArgumentList.Arguments is [{ Expression: ThisExpressionSyntax }, var fallback]
            && context.StaticGetters.TryGetValue((owner, method!), out var getter)
            ? (invocation.Span, getter, fallback.Expression.ToString())
            : null;
    }

    private static string? LastName(ExpressionSyntax expression) => expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
        AliasQualifiedNameSyntax aliased => aliased.Name.Identifier.Text,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
        SimpleNameSyntax simple => simple.Identifier.Text,
        _ => null,
    };

    // PropertyValue finds the alias from the property name, or the data type attribute's Alias on it or its composition.
    // Where neither gives the alias (no attribute here, and it isn't the name's), the getter keeps it spelled out.
    private string ValueCall((TextSpan Span, ValueRead Read, string Fallback) getter, string propertyName, bool hasAttributes)
    {
        var (_, read, fallback) = getter;
        if (!hasAttributes && read.Alias != CSharp.DefaultAlias(propertyName))
            return $"this.Value<{read.TypeArgument}>({fallback}, {CSharp.Literal(read.Alias)})";

        _extraNamespaces.Add("uCodeFirst");
        return $"this.PropertyValue<{read.TypeArgument}>({fallback})";
    }

    // ---- Text edits ------------------------------------------------------------------------------------------

    // The attribute list's whole line, swapped for lines (none: just removed); just the list if it shares its line.
    private static IEnumerable<TextChange> ReplaceAttributeList(SourceText source, (AttributeListSyntax List, AttributeSyntax Attribute) attribute,
        IReadOnlyList<string> lines, string unit, string newLine)
    {
        var list = attribute.List;
        if (list.Attributes.Count > 1)
        {
            // [ImplementPropertyType("x"), Other] — keep the others.
            var index = list.Attributes.IndexOf(attribute.Attribute);
            var separator = index < list.Attributes.Count - 1 ? list.Attributes.GetSeparator(index) : list.Attributes.GetSeparator(index - 1);
            var span = index < list.Attributes.Count - 1
                ? TextSpan.FromBounds(attribute.Attribute.SpanStart, list.Attributes[index + 1].SpanStart)
                : TextSpan.FromBounds(separator.SpanStart, attribute.Attribute.Span.End);
            if (lines.Count > 0)
                yield return InsertLinesBefore(source, list.SpanStart, lines, unit, newLine);
            yield return new TextChange(span, "");
            yield break;
        }

        var line = source.Lines.GetLineFromPosition(list.SpanStart);
        if (string.IsNullOrWhiteSpace(source.ToString(TextSpan.FromBounds(line.Start, list.SpanStart)))
            && string.IsNullOrWhiteSpace(source.ToString(TextSpan.FromBounds(list.Span.End, line.End))))
        {
            var insert = InsertLinesBefore(source, list.SpanStart, lines, unit, newLine);
            yield return new TextChange(TextSpan.FromBounds(line.Start, line.EndIncludingLineBreak), lines.Count > 0 ? insert.NewText! : "");
            yield break;
        }

        if (lines.Count > 0)
            yield return InsertLinesBefore(source, list.SpanStart, lines, unit, newLine);
        yield return new TextChange(TextSpan.FromBounds(list.SpanStart, list.GetLastToken().GetNextToken().SpanStart), "");
    }

    // The lines a span touches, and the blank line before it if that leaves two in a row.
    private static TextSpan WholeLines(SourceText source, TextSpan span)
    {
        var first = source.Lines.GetLineFromPosition(span.Start);
        var last = source.Lines.GetLineFromPosition(Math.Max(span.Start, span.End - 1));
        var start = first.Start;
        if (first.LineNumber > 0 && string.IsNullOrWhiteSpace(source.Lines[first.LineNumber - 1].ToString())
            && last.LineNumber + 1 < source.Lines.Count && string.IsNullOrWhiteSpace(source.Lines[last.LineNumber + 1].ToString()))
            start = source.Lines[first.LineNumber - 1].Start;
        return TextSpan.FromBounds(start, last.EndIncludingLineBreak);
    }

    private static TextChange InsertLinesBefore(SourceText source, int position, IReadOnlyList<string> lines, string unit, string newLine)
    {
        var line = source.Lines.GetLineFromPosition(position);
        var indent = source.ToString(TextSpan.FromBounds(line.Start, position));
        if (!string.IsNullOrWhiteSpace(indent))
            return new TextChange(new TextSpan(position, 0), string.Join(" ", lines).Replace(Indent, " ") + " ");

        var text = string.Concat(lines.Select(l => indent + l.Replace(Indent, unit) + newLine));
        return new TextChange(new TextSpan(line.Start, 0), text);
    }

    // Marks one level of continuation indentation in generated lines, swapped for the file's own unit (tab or spaces).
    private const string Indent = "\u0001";

    private static List<string> Wrap(string attribute, IReadOnlyList<string> args)
    {
        var single = $"[{attribute}({string.Join(", ", args)})]";
        if (single.Length <= 110 || args.Count < 2)
            return [single];

        var lines = new List<string> { $"[{attribute}({args[0]}," };
        for (var i = 1; i < args.Count; i++)
            lines.Add(Indent + args[i] + (i == args.Count - 1 ? ")]" : ","));
        return lines;
    }

    private IEnumerable<TextChange> HeaderAndUsings(ModelFile file, SourceText source)
    {
        var nl = file.NewLine;
        var header =
            $"// Imported by uCodeFirst.Importer from ModelsBuilder output ({Path.GetFileName(file.Path)}) and the site's uSync/Deploy export.{nl}" +
            $"// This file is now the source of truth for its content type(s): edit it by hand. Re-running the importer overwrites it.{nl}";

        // ModelsBuilderCleanup already removed ModelsBuilder's "<auto-generated>" header.
        yield return new TextChange(new TextSpan(0, 0), header);

        var existing = file.Root.Usings.Select(u => u.Name?.ToString()).ToHashSet();
        var add = new[] { AttributesNamespace, context.DataTypesNamespace }.Concat(_extraNamespaces.Order(StringComparer.Ordinal))
            .Where(ns => !existing.Contains(ns))
            .ToList();
        if (add.Count == 0)
            yield break;

        var usingText = string.Concat(add.Select(ns => $"using {ns};{nl}"));
        if (file.Root.Usings.LastOrDefault() is { } lastUsing)
            yield return new TextChange(new TextSpan(source.Lines.GetLineFromPosition(lastUsing.Span.End).EndIncludingLineBreak, 0), usingText);
        else if (file.Root.Members.FirstOrDefault() is { } firstMember)
            yield return new TextChange(new TextSpan(source.Lines.GetLineFromPosition(firstMember.SpanStart).Start, 0), usingText + nl);
    }

    // ---- Attribute names --------------------------------------------------------------------------------------

    // A model class named like an attribute ("Group", "PropertyGroupAttribute") would win over the using-imported
    // attribute inside the models namespace, so such an attribute is written fully qualified instead.
    private string Attribute(string shortName) => Qualified(shortName, AttributesNamespace);

    private string DataTypeAttribute(string className) => Qualified(className, context.DataTypesNamespace);

    private string Qualified(string shortName, string @namespace) =>
        context.ModelTypeNames.Contains(shortName) || context.ModelTypeNames.Contains(shortName + "Attribute")
            ? $"global::{@namespace}.{shortName}"
            : shortName;
}
