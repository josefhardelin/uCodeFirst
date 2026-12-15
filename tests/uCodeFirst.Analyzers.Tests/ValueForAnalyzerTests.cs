using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Testing.Verifiers;
using uCodeFirst.Analyzers;

namespace uCodeFirst.Analyzers.Tests;

[TestFixture]
public class ValueForAnalyzerTests
{
    // See ShadowedBaseTypeAnalyzerTests: built against the running runtime's assemblies.
    private static readonly ImmutableArray<MetadataReference> RuntimeReferences =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();

    // Stand-ins with the real names: the analyzer matches by name, and this keeps Umbraco out of the test compilation.
    private const string Stubs = """
        using System;
        using System.Linq.Expressions;

        namespace Umbraco.Cms.Infrastructure.ModelsBuilder
        {
            public sealed class ImplementPropertyTypeAttribute : Attribute { public ImplementPropertyTypeAttribute(string alias) { } }
        }

        namespace Umbraco.Extensions
        {
            public static class FriendlyPublishedElementExtensions
            {
                public static TValue ValueFor<TModel, TValue>(this TModel model, Expression<Func<TModel, TValue>> property, string culture = null) => default;
            }
        }

        namespace uCodeFirst
        {
            public static class PublishedValueExtensions
            {
                public static TValue PropertyValueFor<TModel, TValue>(this TModel model, Expression<Func<TModel, TValue>> property, string culture = null) => default;
            }
        }

        namespace Site
        {
            public class StartPage
            {
                public string Heading => null;

                [Umbraco.Cms.Infrastructure.ModelsBuilder.ImplementPropertyType("legacy")]
                public string Legacy => null;
            }
        }
        """;

    [Test]
    public async Task ValueFor_OnPropertyWithoutImplementPropertyType_ReportsAndFixes()
    {
        const string source = """
            using Umbraco.Extensions;

            namespace Site
            {
                public static class View
                {
                    public static string Render(StartPage page) => page.{|#0:ValueFor|}(x => x.Heading, "sv");
                }
            }
            """;
        const string fixedSource = """
            using Umbraco.Extensions;
            using uCodeFirst;

            namespace Site
            {
                public static class View
                {
                    public static string Render(StartPage page) => page.PropertyValueFor(x => x.Heading, "sv");
                }
            }
            """;

        var expected = new DiagnosticResult(ValueForAnalyzer.DiagnosticId, DiagnosticSeverity.Error)
            .WithLocation(0)
            .WithArguments("StartPage.Heading");

        var test = new CSharpCodeFixTest<ValueForAnalyzer, ValueForCodeFix, NUnitVerifier>
        {
            TestState = { Sources = { source, Stubs } },
            FixedState = { Sources = { fixedSource, Stubs } },
        };
        test.TestState.ExpectedDiagnostics.Add(expected);
        test.SolutionTransforms.Add(UseRuntimeReferences);
        await test.RunAsync();
    }

    [Test]
    public async Task ValueFor_OnPropertyWithImplementPropertyType_ReportsNothing()
    {
        const string source = """
            using Umbraco.Extensions;

            namespace Site
            {
                public static class View
                {
                    public static string Render(StartPage page) => page.ValueFor(x => x.Legacy, "sv");
                }
            }
            """;

        var test = new CSharpAnalyzerTest<ValueForAnalyzer, NUnitVerifier> { TestState = { Sources = { source, Stubs } } };
        test.SolutionTransforms.Add(UseRuntimeReferences);
        await test.RunAsync();
    }

    private static Solution UseRuntimeReferences(Solution solution, ProjectId projectId) =>
        solution.GetProject(projectId)!.WithMetadataReferences(RuntimeReferences).Solution;
}
