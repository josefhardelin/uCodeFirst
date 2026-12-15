using uCodeFirst.Attributes;
using uCodeFirst.Discovery;
using uCodeFirst.Validation;

namespace uCodeFirst.Tests.Validation;

[TestFixture]
public class PreFlightValidatorTemplatesTests
{
    private static class ValidTemplates
    {
        [Template(Guid = "40000000-0000-0000-0000-000000000001")]
        public const string Layout = "_layout";

        [Template(Master = Layout, Guid = "40000000-0000-0000-0000-000000000002")]
        public const string Page = "page";
    }

    private static class CyclicTemplates
    {
        [Template(Master = B, Guid = "40000000-0000-0000-0000-000000000003")]
        public const string A = "a";

        [Template(Master = A, Guid = "40000000-0000-0000-0000-000000000004")]
        public const string B = "b";
    }

    private static class SelfReferencingTemplate
    {
        [Template(Master = Self, Guid = "40000000-0000-0000-0000-000000000005")]
        public const string Self = "self";
    }

    private static class DuplicateGuidTemplates
    {
        [Template(Guid = "40000000-0000-0000-0000-000000000006")]
        public const string First = "first";

        [Template(Guid = "40000000-0000-0000-0000-000000000006")]
        public const string Second = "second";
    }

    private static IReadOnlyList<TemplateDefinition> Scan(Type containingType) =>
        new DocumentTypeScanner().ScanTemplates(new[] { containingType.Assembly })
            .Where(d => d.Member.DeclaringType == containingType)
            .ToList();

    [Test]
    public void MasterChain_WithoutCycle_ProducesNoError()
    {
        var definitions = Scan(typeof(ValidTemplates));

        var errors = new PreFlightValidator().Validate(
            Array.Empty<DocumentTypeDefinition>(),
            templateDefinitions: definitions);

        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void MasterChain_WithCycle_ProducesError()
    {
        var definitions = Scan(typeof(CyclicTemplates));

        var errors = new PreFlightValidator().Validate(
            Array.Empty<DocumentTypeDefinition>(),
            templateDefinitions: definitions);

        Assert.That(errors, Has.Some.Contains("cycle"));
    }

    [Test]
    public void MasterReferencingItself_ProducesCycleError()
    {
        var definitions = Scan(typeof(SelfReferencingTemplate));

        var errors = new PreFlightValidator().Validate(
            Array.Empty<DocumentTypeDefinition>(),
            templateDefinitions: definitions);

        Assert.That(errors, Has.Some.Contains("cycle"));
    }

    [Test]
    public void DuplicateGuid_ProducesError()
    {
        var definitions = Scan(typeof(DuplicateGuidTemplates));

        var errors = new PreFlightValidator().Validate(
            Array.Empty<DocumentTypeDefinition>(),
            templateDefinitions: definitions);

        Assert.That(errors, Has.Some.Contains("Duplicate template GUID"));
    }
}
