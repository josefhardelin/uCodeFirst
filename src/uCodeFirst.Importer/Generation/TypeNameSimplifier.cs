using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace uCodeFirst.Importer.Generation;

/// <summary>
/// Drops the <c>global::Namespace.</c> ModelsBuilder writes before type names
/// (<c>global::Umbraco.Cms.Core.Models.PublishedContent.IPublishedContent</c> → <c>IPublishedContent</c>) wherever the
/// short name binds to the same type: its namespace is the file's own or has a using, and no model or other imported
/// type of that name shadows it. Decided by binding against a compilation of all the output code, so a name it can't
/// prove safe (a model called <c>Link</c>, a namespace without a using) stays qualified.
/// </summary>
internal static class TypeNameSimplifier
{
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

        return trees.Select(tree => Simplify(tree, compilation.GetSemanticModel(tree))).ToList();
    }

    private static string Simplify(SyntaxTree tree, SemanticModel model)
    {
        var changes = new List<TextChange>();
        foreach (var node in tree.GetCompilationUnitRoot().DescendantNodes(n => n is not UsingDirectiveSyntax))
        {
            var (qualifier, name, binding) = node switch
            {
                QualifiedNameSyntax q => (q.Left, q.Right, SpeculativeBindingOption.BindAsTypeOrNamespace),
                MemberAccessExpressionSyntax m => ((SyntaxNode)m.Expression, m.Name, SpeculativeBindingOption.BindAsExpression),
                _ => default,
            };
            if (qualifier is null || !qualifier.ToString().StartsWith("global::", StringComparison.Ordinal))
                continue;

            // Pre-order, so an outer name that already lost its qualifier covers the inner ones (nested types).
            var span = TextSpan.FromBounds(node.SpanStart, name.SpanStart);
            if (changes.Any(c => c.Span.OverlapsWith(span)))
                continue;

            if (model.GetSymbolInfo(node).Symbol is not INamedTypeSymbol type)
                continue;

            var shortName = name.ToString();
            var expression = binding == SpeculativeBindingOption.BindAsExpression
                ? SyntaxFactory.ParseExpression(shortName)
                : SyntaxFactory.ParseTypeName(shortName);
            if (SymbolEqualityComparer.Default.Equals(model.GetSpeculativeSymbolInfo(node.SpanStart, expression, binding).Symbol, type))
                changes.Add(new TextChange(span, ""));
        }

        var source = tree.GetText();
        return changes.Count == 0 ? source.ToString() : source.WithChanges(changes).ToString();
    }
}
