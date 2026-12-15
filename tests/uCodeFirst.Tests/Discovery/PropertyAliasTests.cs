using uCodeFirst.Attributes;
using uCodeFirst.DataTypes;
using uCodeFirst.Discovery;

namespace uCodeFirst.Tests.Discovery;

[TestFixture]
public class PropertyAliasTests
{
    private class Page : IMixinFace, IComposition
    {
        [TextString] public string? Heading => null;
        [TextString(Alias = "SEOTitle")] public string? SeoTitle => null;
        public string? Undeclared => null;
        public string? Shared => null;
        public string? Pure => null;
    }

    private class Mixin : IMixinFace
    {
        [TextString(Alias = "shared_alias")] public string? Shared => null;
    }

    [CompositionOf(typeof(Mixin))]
    private interface IMixinFace
    {
        string? Shared { get; }
    }

    [CompositionType("Property Alias Test Composition", Guid = "5b0f3c1e-8d2a-4e7b-9c6f-1a2b3c4d5e6f")]
    private interface IComposition
    {
        [TextString(Alias = "PURE")] string? Pure { get; }
    }

    private class DerivedPage : Page;

    [TestCase(typeof(Page), "Heading", "heading", TestName = "Name rule")]
    [TestCase(typeof(Page), "SeoTitle", "SEOTitle", TestName = "Attribute alias")]
    [TestCase(typeof(Page), "Undeclared", "undeclared", TestName = "No attribute anywhere")]
    [TestCase(typeof(Page), "Shared", "shared_alias", TestName = "From the [CompositionOf] class")]
    [TestCase(typeof(Page), "Pure", "PURE", TestName = "From the [CompositionType] interface")]
    [TestCase(typeof(DerivedPage), "SeoTitle", "SEOTitle", TestName = "From a base class")]
    public void Resolve_MatchesWhatSyncUses(Type model, string propertyName, string expected) =>
        Assert.That(PropertyAlias.Resolve(model, propertyName), Is.EqualTo(expected));
}
