using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace uCodeFirst.Analyzers;

/// <summary>
/// Flags Umbraco's <c>ValueFor(x =&gt; x.Property, ...)</c> on a property without ModelsBuilder's
/// <c>[ImplementPropertyType]</c>: it finds the alias through that attribute and throws at runtime without it — which
/// is every uCodeFirst model property. <c>PropertyValueFor</c> takes the same arguments and finds the alias the way sync does.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ValueForAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "UCF004";

    private const string ImplementPropertyTypeAttribute = "Umbraco.Cms.Infrastructure.ModelsBuilder.ImplementPropertyTypeAttribute";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "ValueFor needs [ImplementPropertyType] on the property",
        messageFormat: "Umbraco's ValueFor finds the alias of '{0}' through [ImplementPropertyType], which it doesn't have, so it throws at runtime. Use PropertyValueFor (using uCodeFirst;) instead.",
        category: "uCodeFirst",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "ValueFor reads ModelsBuilder's [ImplementPropertyType] attribute to turn the property into an alias. uCodeFirst models don't carry it: PropertyValueFor takes the same arguments and uses the alias sync gives the property.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        // Razor views compile to generated code, and that's where ValueFor is mostly used.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        if (invocation.TargetMethod is not { Name: "ValueFor", ContainingType.ContainingNamespace: var ns } || ns.ToDisplayString() != "Umbraco.Extensions")
            return;

        var property = invocation.Arguments.Select(a => Lambda(a.Value)).FirstOrDefault(l => l is not null) is { } lambda
            ? ReturnedProperty(lambda)
            : null;
        if (property is null || HasImplementPropertyType(property))
            return;

        var location = invocation.Syntax is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
            ? access.Name.GetLocation()
            : invocation.Syntax.GetLocation();
        context.ReportDiagnostic(Diagnostic.Create(Rule, location, $"{property.ContainingType.Name}.{property.Name}"));
    }

    private static IAnonymousFunctionOperation? Lambda(IOperation operation)
    {
        while (true)
        {
            switch (operation)
            {
                case IAnonymousFunctionOperation lambda:
                    return lambda;
                case IConversionOperation conversion:
                    operation = conversion.Operand;
                    break;
                case IDelegateCreationOperation creation:
                    operation = creation.Target;
                    break;
                default:
                    return null;
            }
        }
    }

    // "x => x.Property": the lambda's single return, of a property of its parameter.
    private static IPropertySymbol? ReturnedProperty(IAnonymousFunctionOperation lambda)
    {
        var returned = lambda.Body.Operations.OfType<IReturnOperation>().FirstOrDefault()?.ReturnedValue;
        while (returned is IConversionOperation conversion)
            returned = conversion.Operand;
        return returned is IPropertyReferenceOperation { Instance: IParameterReferenceOperation } reference ? reference.Property : null;
    }

    private static bool HasImplementPropertyType(IPropertySymbol property)
    {
        for (var current = property; current is not null; current = current.OverriddenProperty)
        {
            if (current.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ImplementPropertyTypeAttribute))
                return true;
        }

        return false;
    }
}
