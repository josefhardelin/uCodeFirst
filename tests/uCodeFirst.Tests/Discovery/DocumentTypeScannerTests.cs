using System.Reflection;
using uCodeFirst.Attributes;
using uCodeFirst.DataTypes;
using uCodeFirst.Discovery;

namespace uCodeFirst.Tests.Discovery;

[TestFixture]
public class DocumentTypeScannerTests
{
    // --- Fixtures -----------------------------------------------------------------------------

    [DocumentType(
        Name: "Article Page",
        Alias: "customArticleAlias",
        Icon: "icon-article",
        Color: "red",
        Description: "An article",
        AllowedAtRoot: true,
        Folder: "Pages/Articles",
        DefaultTemplate: "articleTemplate",
        VariesByCulture: true,
        IsContainer: true,
        PreventCleanup: true,
        KeepAllVersionsNewerThanDays: 30,
        KeepLatestVersionPerDayForDays: 90,
        Guid = "10000000-0000-0000-0000-000000000001")]
    private sealed class ArticlePageFixture
    {
        [TextString(Alias = "customHeadlineAlias", Name = "Headline Text", Mandatory = true, Description = "The headline", VariesByCulture = true)]
        public string? Headline { get; set; }

        [TextString]
        [Group("SEO", SortOrder: 5)]
        public string? MetaKeywords { get; set; }
    }

    [DocumentType(Name: "Landing Page", Guid = "10000000-0000-0000-0000-000000000002")]
    private sealed class LandingPageFixture
    {
        [TextString]
        public string? Subtitle { get; set; }
    }

    [ElementType(Name: "Simple Block", IsContainer: true, Guid = "10000000-0000-0000-0000-000000000003")]
    private sealed class SimpleBlockFixture
    {
        [TextString(Mandatory = true)]
        public string? Title { get; set; }
    }

    [CompositionType(Name: "Seo Composition", Guid = "10000000-0000-0000-0000-000000000004")]
    private interface ISeoComposition
    {
        [TextString(Alias = "metaTitle")]
        string? MetaTitle { get; set; }
    }

    [DocumentType(Name: "Landing Page With Composition", Guid = "10000000-0000-0000-0000-000000000005")]
    private sealed class LandingPageWithCompositionFixture : ISeoComposition
    {
        // No data-type attribute needed here at all -- exclusion is purely name-based against the
        // composition interface's own property names, independent of whether this redeclaration
        // carries a [TextString] attribute.
        public string? MetaTitle { get; set; }

        [TextString]
        public string? Headline { get; set; }
    }

    [DocumentType(Name: "Person Fixture", Guid = "10000000-0000-0000-0000-00000000000a")]
    private class PersonFixture : ISeoComposition
    {
        public string? MetaTitle { get; set; }

        [TextString]
        public string? PersonName { get; set; }
    }

    [DocumentType(Name: "Author Fixture", Guid = "10000000-0000-0000-0000-00000000000b")]
    private sealed class AuthorFixture : PersonFixture
    {
        [TextString]
        public string? Bio { get; set; }
    }

    [ElementType(Name: "Base Block Fixture", Guid = "10000000-0000-0000-0000-00000000000c")]
    private class BaseBlockFixture
    {
        [TextString]
        public string? Label { get; set; }
    }

    // Plain abstract C# base class -- no [DocumentType]/[ElementType], used purely to share the
    // ISeoComposition forwarding property across multiple concrete pages.
    private abstract class AbstractSeoBaseFixture : ISeoComposition
    {
        public string? MetaTitle { get; set; }
    }

    [DocumentType(Name: "Page Via Abstract Base Fixture", Guid = "10000000-0000-0000-0000-00000000000e")]
    private sealed class PageViaAbstractBaseFixture : AbstractSeoBaseFixture
    {
        [TextString]
        public string? Body { get; set; }
    }

    [ElementType(Name: "Derived Block Fixture", Guid = "10000000-0000-0000-0000-00000000000d")]
    private sealed class DerivedBlockFixture : BaseBlockFixture
    {
        [TextString]
        public string? ExtraField { get; set; }
    }

    [DocumentType(Name: "Child Fixture", Guid = "10000000-0000-0000-0000-000000000006")]
    private sealed class ChildFixture { }

    [DocumentType(Name: "Parent Fixture", Guid = "10000000-0000-0000-0000-000000000007")]
    [AllowedChildren(typeof(ChildFixture))]
    private sealed class ParentFixture { }

    [MediaType(Name: "Custom Image", Alias: "customImage", AllowedAtRoot: true, Folder: "Media/Custom", Guid = "10000000-0000-0000-0000-000000000008")]
    private sealed class CustomImageMediaTypeFixture
    {
        [TextString(Mandatory = true)]
        public string? AltText { get; set; }
    }

    [MediaType(Name: "External Stub", External: true, Guid = "10000000-0000-0000-0000-000000000009")]
    private sealed class ExternalStubMediaTypeFixture { }

    [DictionaryItem(Guid = "30000000-0000-0000-0000-000000000001")]
    public const string RootGreeting = nameof(RootGreeting);

    [DictionaryItem(Alias = "Button Text", Guid = "30000000-0000-0000-0000-000000000002")]
    public const string ButtonTextKey = nameof(ButtonTextKey);

    private static class Emails
    {
        public static class Welcome
        {
            [DictionaryItem(Guid = "30000000-0000-0000-0000-000000000003")]
            public const string Subject = nameof(Subject);
        }
    }

    [DictionaryItem(Alias = "Button Group", Guid = "30000000-0000-0000-0000-000000000004")]
    private static class AliasedParentFixture
    {
        [DictionaryItem(Guid = "30000000-0000-0000-0000-000000000005")]
        public const string Label = nameof(Label);
    }

    private static IReadOnlyList<Assembly> Assemblies => new[] { typeof(DocumentTypeScannerTests).Assembly };

    private static DocumentTypeDefinition Find<T>() =>
        new DocumentTypeScanner().Scan(Assemblies).Single(d => d.ClrType == typeof(T));

    // --- DocumentType: full round trip ---------------------------------------------------------

    [Test]
    public void Scan_DocumentType_RoundTripsTypeLevelMetadata()
    {
        var def = Find<ArticlePageFixture>();

        Assert.Multiple(() =>
        {
            Assert.That(def.IsElement, Is.False);
            Assert.That(def.Key, Is.EqualTo(Guid.Parse("10000000-0000-0000-0000-000000000001")));
            Assert.That(def.Alias, Is.EqualTo("customArticleAlias"));
            Assert.That(def.Name, Is.EqualTo("Article Page"));
            Assert.That(def.Icon, Is.EqualTo("icon-article"));
            Assert.That(def.Color, Is.EqualTo("red"));
            Assert.That(def.Description, Is.EqualTo("An article"));
            Assert.That(def.AllowedAtRoot, Is.True);
            Assert.That(def.Folder, Is.EqualTo("Pages/Articles"));
            Assert.That(def.DefaultTemplate, Is.EqualTo("articleTemplate"));
            Assert.That(def.VariesByCulture, Is.True);
            Assert.That(def.IsContainer, Is.True);
            Assert.That(def.PreventCleanup, Is.True);
            Assert.That(def.KeepAllVersionsNewerThanDays, Is.EqualTo(30));
            Assert.That(def.KeepLatestVersionPerDayForDays, Is.EqualTo(90));
        });
    }

    [Test]
    public void Scan_DocumentType_WithoutHistoryCleanupParams_DefaultsToUmbracoDefaults()
    {
        var def = Find<LandingPageFixture>();

        Assert.Multiple(() =>
        {
            Assert.That(def.PreventCleanup, Is.False);
            Assert.That(def.KeepAllVersionsNewerThanDays, Is.Null);
            Assert.That(def.KeepLatestVersionPerDayForDays, Is.Null);
        });
    }

    [Test]
    public void Scan_DocumentType_RoundTripsPropertyLevelMetadata()
    {
        var def = Find<ArticlePageFixture>();
        var headline = def.Properties.Single(p => p.Alias == "customHeadlineAlias");

        Assert.Multiple(() =>
        {
            Assert.That(headline.Name, Is.EqualTo("Headline Text"));
            Assert.That(headline.Mandatory, Is.True);
            Assert.That(headline.Description, Is.EqualTo("The headline"));
            Assert.That(headline.VariesByCulture, Is.True);
            Assert.That(headline.GroupName, Is.EqualTo(Groups.Content));
            Assert.That(headline.SortOrder, Is.EqualTo(0));
            Assert.That(headline.DataType, Is.InstanceOf<TextString>());
        });
    }

    [Test]
    public void Scan_Property_WithGroupAttribute_CapturesNameAndSortOrder()
    {
        var def = Find<ArticlePageFixture>();
        var meta = def.Properties.Single(p => p.Alias == "metaKeywords");

        Assert.That(meta.GroupName, Is.EqualTo("SEO"));
        Assert.That(meta.SortOrder, Is.EqualTo(5));
    }

    // --- Alias defaulting -------------------------------------------------------------------

    [Test]
    public void Scan_DocumentType_WithoutExplicitAlias_DefaultsToLowerCamelCaseTypeName()
    {
        var def = Find<LandingPageFixture>();

        Assert.That(def.Alias, Is.EqualTo("landingPageFixture"));
    }

    [Test]
    public void Scan_Property_WithoutExplicitAlias_DefaultsToLowerCamelCasePropertyName()
    {
        var def = Find<LandingPageFixture>();
        var prop = def.Properties.Single();

        Assert.That(prop.Alias, Is.EqualTo("subtitle"));
    }

    // --- ElementType ----------------------------------------------------------------------------

    [Test]
    public void Scan_ElementType_IsMarkedAsElement_AndNeverAllowedAtRootOrContainer()
    {
        var def = Find<SimpleBlockFixture>();

        Assert.Multiple(() =>
        {
            Assert.That(def.IsElement, Is.True);
            Assert.That(def.AllowedAtRoot, Is.False);
            Assert.That(def.Folder, Is.Null);
            Assert.That(def.DefaultTemplate, Is.Null);
            // [ElementType]'s IsContainer is kept for API symmetry but intentionally ignored by the
            // scanner -- element types are Block List/Grid item content, never tree nodes.
            Assert.That(def.IsContainer, Is.False);
        });

        var prop = def.Properties.Single();
        Assert.That(prop.Mandatory, Is.True);
    }

    // --- CompositionType --------------------------------------------------------------------

    [Test]
    public void Scan_CompositionType_DefaultsAliasFromInterfaceName_TrimmingLeadingI()
    {
        var def = Find<ISeoComposition>();

        Assert.Multiple(() =>
        {
            Assert.That(def.Alias, Is.EqualTo("seoComposition"));
            Assert.That(def.IsElement, Is.False);
            Assert.That(def.AllowedAtRoot, Is.False);
            Assert.That(def.Properties, Has.Count.EqualTo(1));
            Assert.That(def.Properties[0].Alias, Is.EqualTo("metaTitle"));
        });
    }

    [Test]
    public void Scan_ClassImplementingComposition_ExcludesCompositionPropertiesFromOwnList()
    {
        var def = Find<LandingPageWithCompositionFixture>();
        var compositionKey = Find<ISeoComposition>().Key;

        Assert.That(def.CompositionKeys, Does.Contain(compositionKey));

        // MetaTitle belongs to ISeoComposition and must not be duplicated onto the implementing
        // class's own property list, even though the class redeclares it (without any data-type
        // attribute) to satisfy the interface.
        Assert.That(def.Properties, Has.Count.EqualTo(1));
        Assert.That(def.Properties[0].Alias, Is.EqualTo("headline"));
    }

    // --- Composition via base-class inheritance -------------------------------------------------

    [Test]
    public void Scan_ClassInheritingDocumentType_AddsBaseKeyToCompositionKeys()
    {
        var author = Find<AuthorFixture>();
        var personKey = Find<PersonFixture>().Key;

        Assert.That(author.CompositionKeys, Does.Contain(personKey));
    }

    [Test]
    public void Scan_ClassInheritingDocumentType_ScansOnlyOwnDeclaredProperties()
    {
        var author = Find<AuthorFixture>();

        // "bio" is declared directly on AuthorFixture. "personName"/"metaTitle" belong to Person and
        // are inherited via plain C# inheritance -- not rescanned onto Author's own property list.
        Assert.That(author.Properties.Select(p => p.Alias), Is.EqualTo(new[] { "bio" }));
    }

    [Test]
    public void Scan_ClassInheritingDocumentType_DoesNotDuplicateBaseClassesOwnInterfaceComposition()
    {
        // AuthorFixture implements ISeoComposition only transitively, by inheriting PersonFixture
        // (which implements it directly). Type.GetInterfaces() returns that interface for both
        // types, so without excluding interfaces already covered by the base type, Author would end
        // up composing ISeoComposition a second time on top of composing Person itself (who already
        // composes it) -- Author's CompositionKeys must contain only Person's key.
        var author = Find<AuthorFixture>();
        var personKey = Find<PersonFixture>().Key;

        Assert.That(author.CompositionKeys, Is.EqualTo(new[] { personKey }));
    }

    [Test]
    public void Scan_ClassInheritingPlainAbstractBase_StillComposesBasesInterfaces()
    {
        // AbstractSeoBaseFixture is a plain C# abstract class (no [DocumentType]/[ElementType])
        // implementing ISeoComposition purely to share the forwarding property. Nothing else
        // composes ISeoComposition for PageViaAbstractBaseFixture, so it must be composed here
        // directly. Regression test for a bug where GetCompositionKeys unconditionally excluded
        // the base type's interfaces, silently dropping compositions inherited through a
        // non-scanned base class.
        var def = Find<PageViaAbstractBaseFixture>();
        var seoKey = Find<ISeoComposition>().Key;

        Assert.That(def.CompositionKeys, Does.Contain(seoKey));
        Assert.That(def.Properties.Select(p => p.Alias), Is.EqualTo(new[] { "body" }));
    }

    [Test]
    public void Scan_ElementTypeInheritingElementType_AddsBaseKeyToCompositionKeys()
    {
        var derived = Find<DerivedBlockFixture>();
        var baseKey = Find<BaseBlockFixture>().Key;

        Assert.That(derived.CompositionKeys, Does.Contain(baseKey));
        Assert.That(derived.Properties.Select(p => p.Alias), Is.EqualTo(new[] { "extraField" }));
    }

    // --- AllowedChildren ----------------------------------------------------------------------

    [Test]
    public void Scan_AllowedChildrenAttribute_FlowsThroughUntouched()
    {
        var def = Find<ParentFixture>();

        Assert.That(def.AllowedChildTypes, Is.EqualTo(new[] { typeof(ChildFixture) }));
    }

    // --- MediaType ------------------------------------------------------------------------------

    [Test]
    public void ScanMediaTypes_FindsMediaTypeAndItsProperties()
    {
        var def = new DocumentTypeScanner().ScanMediaTypes(Assemblies)
            .Single(d => d.ClrType == typeof(CustomImageMediaTypeFixture));

        Assert.Multiple(() =>
        {
            Assert.That(def.Alias, Is.EqualTo("customImage"));
            Assert.That(def.Name, Is.EqualTo("Custom Image"));
            Assert.That(def.AllowedAtRoot, Is.True);
            Assert.That(def.Folder, Is.EqualTo("Media/Custom"));
            Assert.That(def.ParentKey, Is.Null);
            Assert.That(def.Properties, Has.Count.EqualTo(1));
        });

        var prop = def.Properties.Single();
        Assert.That(prop.Alias, Is.EqualTo("altText"));
        Assert.That(prop.Mandatory, Is.True);
    }

    [Test]
    public void ScanMediaTypes_SkipsTypesMarkedExternal()
    {
        var definitions = new DocumentTypeScanner().ScanMediaTypes(Assemblies);

        Assert.That(definitions, Has.None.Matches<MediaTypeDefinition>(d => d.ClrType == typeof(ExternalStubMediaTypeFixture)));
    }

    // --- DictionaryItem -------------------------------------------------------------------------

    [Test]
    public void ScanDictionaryItems_NestedStaticClasses_ResolveParentChain()
    {
        var def = new DocumentTypeScanner().ScanDictionaryItems(Assemblies)
            .Single(d => d.Field.DeclaringType == typeof(Emails.Welcome));

        Assert.That(def.ItemKey, Is.EqualTo("Subject"));
        Assert.That(def.ParentChain.Select(p => p.ItemKey), Is.EqualTo(new[] { "Emails", "Welcome" }));
    }

    [Test]
    public void ScanDictionaryItems_Field_UsesItsGuidAsKey()
    {
        var def = new DocumentTypeScanner().ScanDictionaryItems(Assemblies)
            .Single(d => d.Field.DeclaringType == typeof(Emails.Welcome));

        Assert.That(def.Key, Is.EqualTo(Guid.Parse("30000000-0000-0000-0000-000000000003")));
    }

    [Test]
    public void ScanDictionaryItems_ParentClassWithoutAttribute_GetsKeyDerivedFromItsPath()
    {
        var scan = () => new DocumentTypeScanner().ScanDictionaryItems(Assemblies)
            .Single(d => d.Field.DeclaringType == typeof(Emails.Welcome)).ParentChain;

        var first = scan();
        Assert.Multiple(() =>
        {
            Assert.That(scan().Select(p => p.Key), Is.EqualTo(first.Select(p => p.Key)), "stable across scans");
            Assert.That(first[0].Key, Is.Not.EqualTo(first[1].Key));
            Assert.That(first.Select(p => p.Key), Has.None.EqualTo(Guid.Empty));
        });
    }

    [Test]
    public void ScanDictionaryItems_TopLevelField_HasEmptyParentChain()
    {
        var def = new DocumentTypeScanner().ScanDictionaryItems(Assemblies)
            .Single(d => d.Field.DeclaringType == typeof(DocumentTypeScannerTests) && d.Field.Name == nameof(RootGreeting));

        Assert.That(def.ItemKey, Is.EqualTo("RootGreeting"));
        Assert.That(def.ParentChain, Is.Empty);
    }

    [Test]
    public void ScanDictionaryItems_FieldWithAlias_UsesAliasAsItemKey()
    {
        var def = new DocumentTypeScanner().ScanDictionaryItems(Assemblies)
            .Single(d => d.Field.DeclaringType == typeof(DocumentTypeScannerTests) && d.Field.Name == nameof(ButtonTextKey));

        Assert.That(def.ItemKey, Is.EqualTo("Button Text"));
    }

    [Test]
    public void ScanDictionaryItems_ParentClassWithAttribute_UsesItsAliasAndGuid()
    {
        var def = new DocumentTypeScanner().ScanDictionaryItems(Assemblies)
            .Single(d => d.Field.DeclaringType == typeof(AliasedParentFixture));

        Assert.That(def.ItemKey, Is.EqualTo("Label"));
        Assert.That(def.ParentChain, Is.EqualTo(new[]
        {
            new DictionaryParentDefinition("Button Group", Guid.Parse("30000000-0000-0000-0000-000000000004")),
        }));
    }

    // --- SeedContent ------------------------------------------------------------------------------

    [DocumentType(Name: "Site Settings Page", Guid = "10000000-0000-0000-0000-00000000000a")]
    private sealed class SiteSettingsPageFixture { }

    [SeedContent(DocumentType: typeof(SiteSettingsPageFixture), Name: "Site Settings", Guid = "10000000-0000-0000-0000-00000000000b")]
    private sealed class SiteSettingsSeedFixture { }

    [SeedContent(DocumentType: typeof(SiteSettingsPageFixture), Name: "Nested Child", Parent: typeof(SiteSettingsSeedFixture), Guid = "10000000-0000-0000-0000-00000000000c")]
    private sealed class ChildSeedFixture { }

    [Test]
    public void ScanSeedContent_FindsSeedAndItsMetadata()
    {
        var def = new DocumentTypeScanner().ScanSeedContent(Assemblies)
            .Single(d => d.ClrType == typeof(SiteSettingsSeedFixture));

        Assert.Multiple(() =>
        {
            Assert.That(def.Key, Is.EqualTo(Guid.Parse("10000000-0000-0000-0000-00000000000b")));
            Assert.That(def.DocumentType, Is.EqualTo(typeof(SiteSettingsPageFixture)));
            Assert.That(def.Name, Is.EqualTo("Site Settings"));
            Assert.That(def.Parent, Is.Null);
        });
    }

    [Test]
    public void ScanSeedContent_RoundTripsParentReference()
    {
        var def = new DocumentTypeScanner().ScanSeedContent(Assemblies)
            .Single(d => d.ClrType == typeof(ChildSeedFixture));

        Assert.That(def.Parent, Is.EqualTo(typeof(SiteSettingsSeedFixture)));
    }
    // --- Composition variance, [CompositionOf], nested groups, property settings --------------------

    [CompositionType(Name: "Variant Composition", VariesByCulture: true, IsElement: true, Guid = "10000000-0000-0000-0000-0000000000f1")]
    [PropertyGroup("Meta Tags", Tab = "SEO", Alias = "sEO/metaTags", SortOrder = 3)]
    private interface IVariantCompositionFixture
    {
        [TextString(VariesByCulture = true, LabelOnTop = true, MandatoryMessage = "Fill me", ValidationRegex = "^x", ValidationRegexMessage = "Must start with x")]
        [Group("Meta Tags", SortOrder: 2, Tab = "SEO")]
        string? PageTitle { get; }
    }

    // ModelsBuilder's mixin shape: the class owns the content type, the interface is its composition face.
    [CompositionOf(typeof(PersonFaceOwnerFixture))]
    private interface IPersonFaceFixture
    {
        string? JobTitle { get; }
    }

    [DocumentType(Name: "Person Face Owner", Guid = "10000000-0000-0000-0000-0000000000f2")]
    private sealed class PersonFaceOwnerFixture : IPersonFaceFixture
    {
        [TextString]
        public string? JobTitle { get; set; }
    }

    [DocumentType(Name: "Person Face Implementer", Guid = "10000000-0000-0000-0000-0000000000f3")]
    private sealed class PersonFaceImplementerFixture : IPersonFaceFixture
    {
        public string? JobTitle { get; set; }

        [TextString]
        public string? Bio { get; set; }
    }

    [Test]
    public void Scan_CompositionType_CarriesVariesByCultureAndIsElement()
    {
        var def = Find<IVariantCompositionFixture>();

        Assert.Multiple(() =>
        {
            Assert.That(def.VariesByCulture, Is.True);
            Assert.That(def.IsElement, Is.True);
        });
    }

    [Test]
    public void Scan_GroupWithTabAndPropertyGroupDeclaration_AreCaptured()
    {
        var def = Find<IVariantCompositionFixture>();
        var property = def.Properties.Single();

        Assert.Multiple(() =>
        {
            Assert.That(property.GroupName, Is.EqualTo("Meta Tags"));
            Assert.That(property.TabName, Is.EqualTo("SEO"));
            Assert.That(property.SortOrder, Is.EqualTo(2));
            Assert.That(def.GroupDeclarations, Is.EqualTo(new[] { new PropertyGroupDeclaration("Meta Tags", "SEO", "sEO/metaTags", 3, null) }));
        });
    }

    [Test]
    public void Scan_PropertyValidationSettings_AreCaptured()
    {
        var property = Find<IVariantCompositionFixture>().Properties.Single();

        Assert.Multiple(() =>
        {
            Assert.That(property.LabelOnTop, Is.True);
            Assert.That(property.MandatoryMessage, Is.EqualTo("Fill me"));
            Assert.That(property.ValidationRegex, Is.EqualTo("^x"));
            Assert.That(property.ValidationRegexMessage, Is.EqualTo("Must start with x"));
        });
    }

    [Test]
    public void Scan_CompositionOf_ImplementerComposesTargetAndSkipsFaceProperties()
    {
        var implementer = Find<PersonFaceImplementerFixture>();
        var ownerKey = Find<PersonFaceOwnerFixture>().Key;

        Assert.That(implementer.CompositionKeys, Is.EqualTo(new[] { ownerKey }));
        Assert.That(implementer.Properties.Select(p => p.Alias), Is.EqualTo(new[] { "bio" }));
    }

    [Test]
    public void Scan_CompositionOf_TargetKeepsItsOwnPropertiesAndDoesNotComposeItself()
    {
        var owner = Find<PersonFaceOwnerFixture>();

        Assert.That(owner.CompositionKeys, Is.Empty);
        Assert.That(owner.Properties.Select(p => p.Alias), Is.EqualTo(new[] { "jobTitle" }));
    }
}
