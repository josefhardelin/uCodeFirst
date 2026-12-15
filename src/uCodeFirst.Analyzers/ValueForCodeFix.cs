using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace uCodeFirst.Analyzers;

/// <summary>Renames <c>ValueFor</c> to <c>PropertyValueFor</c> (same arguments) and adds <c>using uCodeFirst;</c>.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ValueForCodeFix)), Shared]
public sealed class ValueForCodeFix : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => [ValueForAnalyzer.DiagnosticId];

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root?.FindNode(context.Diagnostics[0].Location.SourceSpan) is not SimpleNameSyntax name)
            return;

        context.RegisterCodeFix(
            CodeAction.Create(
                title: "Use PropertyValueFor",
                createChangedDocument: _ => Task.FromResult(context.Document.WithSyntaxRoot(Fix(root, name))),
                equivalenceKey: "UsePropertyValueFor"),
            context.Diagnostics[0]);
    }

    private static SyntaxNode Fix(SyntaxNode root, SimpleNameSyntax name)
    {
        var renamed = name.WithIdentifier(SyntaxFactory.Identifier("PropertyValueFor").WithTriviaFrom(name.Identifier));
        var newRoot = root.ReplaceNode(name, renamed);
        if (newRoot is not CompilationUnitSyntax unit || unit.Usings.Any(u => u.Name?.ToString() == "uCodeFirst"))
            return newRoot;

        // In the file's own line ending, taken from the using above it.
        var newLine = unit.Usings.LastOrDefault()?.GetTrailingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.EndOfLineTrivia)) is { } eol
            && eol.IsKind(SyntaxKind.EndOfLineTrivia) ? eol : SyntaxFactory.ElasticCarriageReturnLineFeed;
        return unit.AddUsings(SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("uCodeFirst")).NormalizeWhitespace()
            .WithTrailingTrivia(newLine));
    }
}
