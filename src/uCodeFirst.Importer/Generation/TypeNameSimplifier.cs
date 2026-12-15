using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace uCodeFirst.Importer.Generation;

/// <summary>
/// Replaces the <c>global::Namespace.Type</c> names ModelsBuilder writes with a <c>using Namespace;</c> and the short
/// name (<c>global::Umbraco.Cms.Core.Models.Blocks.BlockListModel</c> → <c>BlockListModel</c>). Decided by binding against
/// a compilation of all the output code: a using is only added if no other name in the file then binds differently, and a
/// name is only shortened if it still binds to the same type. A short name something shadows (a model called <c>Link</c>)
/// keeps its namespace, just without <c>global::</c>, and only where that is unambiguous too. Usings left unused go.
/// </summary>
internal static class TypeNameSimplifier
{
    private const string Global = "global::";

    // Enough to tell any two symbols apart: namespaces, containing types, type arguments and parameter types.
    private static readonly SymbolDisplayFormat BindingFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .WithMemberOptions(SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeParameters)
        .WithParameterOptions(SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeParamsRefOut);

    /// <param name="files">The files to simplify.</param>
    /// <param name="otherCode">The rest of the output (data types, templates, ...), compiled alongside but left as is.</param>
    public static IReadOnlyList<string> Simplify(IReadOnlyList<string> files, IEnumerable<string> otherCode)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = files.Select(text => CSharpSyntaxTree.ParseText(text, parseOptions)).ToList();
        var compilation = CSharpCompilation.Create(
            "uCodeFirst.ImportNames",
            trees.Concat(otherCode.Select(text => CSharpSyntaxTree.ParseText(text, parseOptions))),
            CompilationReferences.All,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        return trees.Select(tree => Simplify(tree, compilation)).ToList();
    }

    private static string Simplify(SyntaxTree tree, CSharpCompilation compilation)
    {
        var root = tree.GetCompilationUnitRoot();
        var model = compilation.GetSemanticModel(tree);
        var imported = root.Usings.Where(u => u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None))
            .Select(u => u.Name!.ToString())
            .ToHashSet(StringComparer.Ordinal);
        // The file's own namespace and those around it are in scope already.
        foreach (var declared in root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>())
        {
            var name = declared.Name.ToString();
            for (var dot = name.Length; dot > 0; dot = name.LastIndexOf('.', dot - 1))
                imported.Add(name[..dot]);
        }

        var candidates = QualifiedTypes(root, model)
            .Select(x => NamespaceOf(x.Type))
            .Where(ns => ns.Length > 0 && !imported.Contains(ns))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        var (withUsings, added) = WithSafeUsings(tree, compilation, candidates);
        var (changes, needed) = Shorten(withUsings.GetCompilationUnitRoot(), compilation.ReplaceSyntaxTree(tree, withUsings).GetSemanticModel(withUsings));

        // A using no shortened name ended up needing (its type is shadowed) goes again.
        var text = withUsings.GetText();
        changes.AddRange(withUsings.GetCompilationUnitRoot().Usings
            .Where(u => added.Contains(u.Name!.ToString()) && !needed.Contains(u.Name!.ToString()))
            .Select(u => new TextChange(u.FullSpan, "")));
        var shortened = changes.Count == 0 ? withUsings : withUsings.WithChangedText(text.WithChanges(changes));
        return WithoutUnusedUsings(shortened, compilation.ReplaceSyntaxTree(tree, shortened)).ToString();
    }

    // Usings nothing in the file needs (ModelsBuilder's, once [ImplementPropertyType] and Value calls are gone). Only in a
    // file that compiles here: an unresolved name could be what needs one.
    private static SourceText WithoutUnusedUsings(SyntaxTree tree, CSharpCompilation compilation)
    {
        // The compiler only reports unused usings (CS8019) when it parses doc comments.
        var parsed = tree.WithRootAndOptions(tree.GetRoot(), ((CSharpParseOptions)tree.Options).WithDocumentationMode(DocumentationMode.Parse));
        var diagnostics = compilation.ReplaceSyntaxTree(tree, parsed).GetSemanticModel(parsed).GetDiagnostics();
        var text = parsed.GetText();
        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            return text;

        var unused = diagnostics.Where(d => d.Id == "CS8019").Select(d => d.Location.SourceSpan).ToList();
        var removals = parsed.GetCompilationUnitRoot().Usings
            .Where(u => unused.Any(span => span.IntersectsWith(u.Span)))
            .Select(u => new TextChange(TextSpan.FromBounds(text.Lines.GetLineFromPosition(u.SpanStart).Start, u.FullSpan.End), "")) // not the header above
            .ToList();
        return removals.Count == 0 ? text : text.WithChanges(removals);
    }

    // Tries every namespace at once, which is what normally works; if a name would bind differently (ambiguous, or another
    // type or extension method wins), adds them one at a time instead, keeping those that change nothing.
    private static (SyntaxTree Tree, IReadOnlySet<string> Added) WithSafeUsings(SyntaxTree tree, CSharpCompilation compilation, IReadOnlyList<string> namespaces)
    {
        if (namespaces.Count == 0)
            return (tree, new HashSet<string>());

        var before = Bindings(tree.GetCompilationUnitRoot(), compilation.GetSemanticModel(tree));

        SyntaxTree? Try(IReadOnlyList<string> set)
        {
            var candidate = WithUsings(tree, set);
            var after = Bindings(candidate.GetCompilationUnitRoot(), compilation.ReplaceSyntaxTree(tree, candidate).GetSemanticModel(candidate));
            return after.SequenceEqual(before) ? candidate : null;
        }

        if (Try(namespaces) is { } all)
            return (all, namespaces.ToHashSet(StringComparer.Ordinal));

        var accepted = new List<string>();
        foreach (var ns in namespaces)
        {
            if (Try([.. accepted, ns]) is not null)
                accepted.Add(ns);
        }

        return (WithUsings(tree, accepted), accepted.ToHashSet(StringComparer.Ordinal));
    }

    // What every name in the file (usings aside) binds to, in order; adding usings keeps the order. As text: symbols from
    // two compilations never compare equal.
    private static List<string?> Bindings(CompilationUnitSyntax root, SemanticModel model) =>
        root.DescendantNodes(n => n is not UsingDirectiveSyntax)
            .OfType<SimpleNameSyntax>()
            .Select(n => model.GetSymbolInfo(n).Symbol is { } symbol ? $"{symbol.Kind} {symbol.ToDisplayString(BindingFormat)}" : null)
            .ToList();

    // After the last using, in the file's line endings; before the first declaration if there are none.
    private static SyntaxTree WithUsings(SyntaxTree tree, IEnumerable<string> namespaces)
    {
        var root = tree.GetCompilationUnitRoot();
        var source = tree.GetText();
        var nl = source.ToString().Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = string.Concat(namespaces.Select(ns => $"using {ns};{nl}"));
        var change = root.Usings.LastOrDefault() is { } last
            ? new TextChange(new TextSpan(last.FullSpan.End, 0), lines)
            : new TextChange(new TextSpan(root.Members.FirstOrDefault()?.SpanStart ?? 0, 0), lines + nl);
        return tree.WithChangedText(source.WithChanges(change));
    }

    private static (List<TextChange> Changes, HashSet<string> NeededNamespaces) Shorten(CompilationUnitSyntax root, SemanticModel model)
    {
        var changes = new List<TextChange>();
        var needed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (node, name, type) in QualifiedTypes(root, model))
        {
            // Pre-order, so an outer name that already lost its qualifier covers the inner ones (nested types).
            var shortSpan = TextSpan.FromBounds(node.SpanStart, name.SpanStart);
            if (changes.Any(c => c.Span.OverlapsWith(shortSpan)))
                continue;

            if (BindsTo(model, node, name.ToString(), type))
            {
                changes.Add(new TextChange(shortSpan, ""));
                needed.Add(NamespaceOf(type));
            }
            else if (BindsTo(model, node, node.ToString()[Global.Length..], type))
            {
                changes.Add(new TextChange(new TextSpan(node.SpanStart, Global.Length), ""));
            }
        }

        return (changes, needed);
    }

    private static bool BindsTo(SemanticModel model, SyntaxNode node, string text, INamedTypeSymbol type)
    {
        var (syntax, binding) = node is ExpressionSyntax and not NameSyntax
            ? (SyntaxFactory.ParseExpression(text), SpeculativeBindingOption.BindAsExpression)
            : ((ExpressionSyntax)SyntaxFactory.ParseTypeName(text), SpeculativeBindingOption.BindAsTypeOrNamespace);
        return SymbolEqualityComparer.Default.Equals(model.GetSpeculativeSymbolInfo(node.SpanStart, syntax, binding).Symbol, type);
    }

    // Every "global::"-qualified name of a type, outermost first: a type name (QualifiedName) or the type in a static
    // member access (global::Ns.SeoMixin.GetMetaTitle(...)), with the part a using would leave.
    private static IEnumerable<(SyntaxNode Node, SimpleNameSyntax Name, INamedTypeSymbol Type)> QualifiedTypes(CompilationUnitSyntax root, SemanticModel model)
    {
        foreach (var node in root.DescendantNodes(n => n is not UsingDirectiveSyntax))
        {
            var (qualifier, name) = node switch
            {
                QualifiedNameSyntax q => (q.Left, q.Right),
                MemberAccessExpressionSyntax m => ((SyntaxNode)m.Expression, m.Name),
                _ => default,
            };
            if (qualifier is not null && qualifier.ToString().StartsWith(Global, StringComparison.Ordinal)
                && model.GetSymbolInfo(node).Symbol is INamedTypeSymbol type)
                yield return (node, name, type);
        }
    }

    // The namespace a using needs for the type's short name: a nested type's is its outermost type's.
    private static string NamespaceOf(INamedTypeSymbol type)
    {
        while (type.ContainingType is { } outer)
            type = outer;
        return type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString();
    }
}
