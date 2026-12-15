using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace uCodeFirst.Importer.Generation;

/// <summary>A ModelsBuilder output file, parsed just enough to find its models and their composition interfaces.</summary>
internal sealed class ModelFile
{
    private ModelFile(string path, string text, bool hasBom)
    {
        Path = path;
        Text = text;
        HasBom = hasBom;
        NewLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        Root = CSharpSyntaxTree.ParseText(text, path: path).GetCompilationUnitRoot();

        Models = Root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Select(c => (Class: c, Alias: AttributeArgument(c.AttributeLists, "PublishedModel")))
            .Where(x => x.Alias is not null)
            .Select(x => new ModelClass(x.Class, x.Alias!))
            .ToList();
        Interfaces = Root.DescendantNodes().OfType<InterfaceDeclarationSyntax>().ToList();
        TypeNames = Root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Select(t => t.Identifier.Text).ToList();
        Namespace = Root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString();
    }

    public string Path { get; }
    public string Text { get; }
    public bool HasBom { get; }
    public string NewLine { get; }
    public CompilationUnitSyntax Root { get; }
    public IReadOnlyList<ModelClass> Models { get; }
    public IReadOnlyList<InterfaceDeclarationSyntax> Interfaces { get; }
    public IReadOnlyList<string> TypeNames { get; }
    public string? Namespace { get; }

    /// <summary>"Article.generated.cs" → "Article.cs": Roslyn treats <c>*.generated.cs</c> as generated code, which analyzers skip.</summary>
    public string OutputFileName =>
        System.IO.Path.GetFileName(Path).Replace(".generated.cs", ".cs", StringComparison.OrdinalIgnoreCase);

    public static ModelFile Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return new ModelFile(path, new UTF8Encoding(false).GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0)), hasBom);
    }

    public static ModelFile Parse(string text, string path = "Model.generated.cs") => new(path, text, hasBom: false);

    /// <summary>
    /// Moves code from namespace <paramref name="from"/> to <paramref name="to"/>: the namespace declaration, usings of
    /// it, and every name qualified with it (ModelsBuilder writes <c>global::Umbraco.Cms.Web.Common.PublishedModels.X</c>).
    /// </summary>
    public static string WithNamespace(string text, string from, string to)
    {
        if (from == to)
            return text;

        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var changes = new List<TextChange>();
        foreach (var node in root.DescendantNodes().OfType<ExpressionSyntax>())
        {
            var name = node.ToString();
            var prefix = name.StartsWith("global::", StringComparison.Ordinal) ? "global::" : "";
            if (name[prefix.Length..] != from)
                continue;

            var isNamespaceReference = node.Parent switch
            {
                BaseNamespaceDeclarationSyntax ns => ns.Name == node,
                UsingDirectiveSyntax u => u.Name == node,
                QualifiedNameSyntax q => q.Left == node,
                MemberAccessExpressionSyntax m => m.Expression == node,
                _ => false,
            };
            if (isNamespaceReference)
                changes.Add(new TextChange(node.Span, prefix + to));
        }

        return changes.Count == 0 ? text : SourceText.From(text).WithChanges(changes).ToString();
    }

    /// <summary>The same file with different text (e.g. after <see cref="ModelsBuilderCleanup"/>), re-parsed.</summary>
    public ModelFile WithText(string text) => new(Path, text, HasBom);

    /// <summary>The first string argument of the named attribute (<c>[PublishedModel("article")]</c> → "article").</summary>
    public static string? AttributeArgument(SyntaxList<AttributeListSyntax> lists, string attributeName) =>
        FindAttribute(lists, attributeName)?.Attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression
            is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
            ? literal.Token.ValueText
            : null;

    public static (AttributeListSyntax List, AttributeSyntax Attribute)? FindAttribute(SyntaxList<AttributeListSyntax> lists, string attributeName)
    {
        foreach (var list in lists)
        {
            foreach (var attribute in list.Attributes)
            {
                var name = SimpleName(attribute.Name);
                if (name == attributeName || name == attributeName + "Attribute")
                    return (list, attribute);
            }
        }

        return null;
    }

    public static string SimpleName(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
        AliasQualifiedNameSyntax aliased => aliased.Name.Identifier.Text,
        GenericNameSyntax generic => generic.Identifier.Text,
        SimpleNameSyntax simple => simple.Identifier.Text,
        _ => type.ToString(),
    };

    public static IEnumerable<string> BaseTypeNames(TypeDeclarationSyntax type) =>
        type.BaseList?.Types.Select(t => SimpleName(t.Type)) ?? [];
}

internal sealed record ModelClass(ClassDeclarationSyntax Declaration, string Alias)
{
    public string Name => Declaration.Identifier.Text;
}
