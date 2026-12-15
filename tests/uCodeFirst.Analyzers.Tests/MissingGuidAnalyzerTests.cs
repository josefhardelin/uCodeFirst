using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Testing.Verifiers;
using uCodeFirst.Analyzers;
using uCodeFirst.Attributes;

namespace uCodeFirst.Analyzers.Tests;

[TestFixture]
public class MissingGuidAnalyzerTests
{
    // See ShadowedBaseTypeAnalyzerTests: built against the running runtime's assemblies.
    private static readonly ImmutableArray<MetadataReference> RuntimeReferences =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();

    [Test]
    public async Task DictionaryItemField_WithoutGuid_ReportsDiagnostic()
    {
        const string source = """
            using uCodeFirst.Attributes;

            public static class DictionaryKeys
            {
                [{|#0:DictionaryItem|}]
                public const string Submit = nameof(Submit);

                [{|#1:DictionaryItem(Alias = "Read more")|}]
                public const string ReadMore = nameof(ReadMore);
            }
            """;

        await Verify(source,
            new DiagnosticResult(MissingGuidAnalyzer.DiagnosticId, DiagnosticSeverity.Error).WithLocation(0).WithArguments("DictionaryItem", "Submit"),
            new DiagnosticResult(MissingGuidAnalyzer.DiagnosticId, DiagnosticSeverity.Error).WithLocation(1).WithArguments("DictionaryItem", "ReadMore"));
    }

    [Test]
    public async Task DictionaryItemParentClass_WithoutGuid_ReportsDiagnostic()
    {
        const string source = """
            using uCodeFirst.Attributes;

            public static class DictionaryKeys
            {
                [{|#0:DictionaryItem(Alias = "Site Footer")|}]
                public static class SiteFooter
                {
                    [DictionaryItem(Guid = "d0740a81-a456-486a-b0ee-1ada05c74fc2")]
                    public const string Copyright = nameof(Copyright);
                }
            }
            """;

        await Verify(source,
            new DiagnosticResult(MissingGuidAnalyzer.DiagnosticId, DiagnosticSeverity.Error).WithLocation(0).WithArguments("DictionaryItem", "SiteFooter"));
    }

    [Test]
    public async Task DictionaryItem_WithGuid_ReportsNoDiagnostic()
    {
        const string source = """
            using uCodeFirst.Attributes;

            public static class DictionaryKeys
            {
                public static class Buttons
                {
                    [DictionaryItem(Guid = "082d3c44-898d-49b8-966b-8ba6313b0f1a")]
                    public const string Submit = nameof(Submit);
                }
            }
            """;

        await Verify(source);
    }

    [Test]
    public async Task TemplateField_WithoutGuid_ReportsDiagnostic()
    {
        const string source = """
            using uCodeFirst.Attributes;

            public static class Templates
            {
                [{|#0:Template|}]
                public const string Layout = "_Layout";

                [{|#1:Template(Master = Layout)|}]
                public const string Page = "page";

                [Template(Master = Layout, Guid = "5c0e6f43-8a43-4d0b-9d0e-6f2d1b9e4a11")]
                public const string Article = "article";
            }
            """;

        await Verify(source,
            new DiagnosticResult(MissingGuidAnalyzer.DiagnosticId, DiagnosticSeverity.Error).WithLocation(0).WithArguments("Template", "Layout"),
            new DiagnosticResult(MissingGuidAnalyzer.DiagnosticId, DiagnosticSeverity.Error).WithLocation(1).WithArguments("Template", "Page"));
    }

    private static async Task Verify(string source, params DiagnosticResult[] expected)
    {
        var test = new CSharpAnalyzerTest<MissingGuidAnalyzer, NUnitVerifier>
        {
            TestState = { Sources = { source } },
        };

        test.SolutionTransforms.Add((solution, projectId) =>
        {
            var references = RuntimeReferences.Add(MetadataReference.CreateFromFile(typeof(DictionaryItemAttribute).Assembly.Location));
            return solution.GetProject(projectId)!.WithMetadataReferences(references).Solution;
        });

        test.ExpectedDiagnostics.AddRange(expected);
        await test.RunAsync();
    }
}
