using uCodeFirst.Attributes;
using uCodeFirst.DataTypes;
using uCodeFirst.DataTypes.Bases;
using uCodeFirst.Discovery;
using uCodeFirst.Validation;

namespace uCodeFirst.Tests.Validation;

[TestFixture]
public class PreFlightValidatorTests
{
    // --- Fixtures used for AllowedChildren / composition-key reflection checks ---------------
    // These need to be *real* attributed CLR types because PreFlightValidator inspects
    // childType.GetCustomAttribute<...>() directly via reflection; hand-built DocumentTypeDefinition
    // records alone aren't enough for those specific checks.

    [DocumentType(Name: "Valid Child", Guid = "20000000-0000-0000-0000-000000000001")]
    private sealed class ValidChildFixture { }

    private sealed class NotADocumentTypeFixture { }

    [CompositionType(Name: "Seo Composition", Guid = "20000000-0000-0000-0000-000000000002")]
    private interface ISeoCompositionFixture
    {
        [TextString(Alias = "metaTitle")]
        string? MetaTitle { get; set; }
    }

    [DocumentType(Name: "Person Fixture", Guid = "20000000-0000-0000-0000-000000000005")]
    private class PersonFixture { }

    [DocumentType(Name: "Author Fixture", Guid = "20000000-0000-0000-0000-000000000006")]
    private sealed class AuthorFixture : PersonFixture { }

    [DocumentType(Name: "Base Person Fixture", Guid = "20000000-0000-0000-0000-000000000003")]
    private class BasePersonFixture { }

    [ElementType(Name: "Mismatched Element Fixture", Guid = "20000000-0000-0000-0000-000000000004")]
    private sealed class MismatchedElementFixture : BasePersonFixture { }

    [ElementType(Name: "Block Fixture", Guid = "20000000-0000-0000-0000-000000000007")]
    private sealed class BlockFixture { }

    [ElementType(Name: "Undiscovered Block Fixture", Guid = "20000000-0000-0000-0000-000000000008")]
    private sealed class UndiscoveredBlockFixture { }

    private sealed class GridWithAreaAllowance : BlockGridDataType
    {
        public override BlockDefinition[] Blocks =>
        [
            new()
            {
                ContentType = typeof(BlockFixture),
                Areas = [new() { Key = "21000000-0000-0000-0000-000000000001", Alias = "main", SpecifiedAllowance = [new() { ContentType = typeof(UndiscoveredBlockFixture) }] }]
            }
        ];
    }

    private sealed class GridWithUndeclaredGroup : BlockGridDataType
    {
        public override BlockDefinition[] Blocks =>
            [new() { ContentType = typeof(BlockFixture), Group = new() { Name = "Layout", Key = "21000000-0000-0000-0000-000000000002" } }];
    }

    private static PropertyDefinition Property(string alias, string group = "Content") =>
        new(Alias: alias, Name: alias, GroupName: group, SortOrder: 0, Mandatory: false, Description: null, DataType: new TextString(), VariesByCulture: false);

    private static PropertyDefinition Property(string alias, DataTypeBase dataType) =>
        new(Alias: alias, Name: alias, GroupName: "Content", SortOrder: 0, Mandatory: false, Description: null, DataType: dataType, VariesByCulture: false);

    private static DocumentTypeDefinition Definition(
        Type clrType,
        string alias,
        Guid key,
        IReadOnlyList<PropertyDefinition>? properties = null,
        IReadOnlyList<Type>? allowedChildTypes = null,
        IReadOnlyList<Guid>? compositionKeys = null,
        bool isElement = false) =>
        new(
            ClrType: clrType,
            IsElement: isElement,
            Key: key,
            Alias: alias,
            Name: alias,
            Icon: null,
            Color: null,
            Description: null,
            AllowedAtRoot: false,
            Folder: null,
            DefaultTemplate: null,
            AllowedChildTypes: allowedChildTypes ?? Array.Empty<Type>(),
            Properties: properties ?? Array.Empty<PropertyDefinition>(),
            CompositionKeys: compositionKeys ?? Array.Empty<Guid>(),
            VariesByCulture: false,
            IsContainer: false);

    // --- Duplicate alias / GUID across document types ------------------------------------------

    [Test]
    public void DuplicateAlias_AcrossTwoDocumentTypes_ProducesError()
    {
        var a = Definition(typeof(ValidChildFixture), alias: "shared", key: Guid.NewGuid());
        var b = Definition(typeof(NotADocumentTypeFixture), alias: "shared", key: Guid.NewGuid());

        var errors = new PreFlightValidator().Validate(new[] { a, b });

        Assert.That(errors, Has.Some.Contains("Duplicate alias"));
    }

    [Test]
    public void DuplicateGuid_AcrossTwoDocumentTypes_ProducesError()
    {
        var sharedKey = Guid.NewGuid();
        var a = Definition(typeof(ValidChildFixture), alias: "articleA", key: sharedKey);
        var b = Definition(typeof(NotADocumentTypeFixture), alias: "articleB", key: sharedKey);

        var errors = new PreFlightValidator().Validate(new[] { a, b });

        Assert.That(errors, Has.Some.Contains("Duplicate GUID"));
    }

    [Test]
    public void DuplicatePropertyGuid_AcrossTwoDocumentTypes_ProducesError()
    {
        var sharedKey = Guid.NewGuid();
        var a = Definition(typeof(ValidChildFixture), alias: "articleA", key: Guid.NewGuid(),
            properties: new[] { Property("headline") with { Key = sharedKey }, Property("teaser") });
        var b = Definition(typeof(NotADocumentTypeFixture), alias: "articleB", key: Guid.NewGuid(),
            properties: new[] { Property("title") with { Key = sharedKey } });

        var errors = new PreFlightValidator().Validate(new[] { a, b });

        Assert.That(errors, Has.Some.Contains("Duplicate property GUID"));
    }

    // --- Duplicate property alias within one type ----------------------------------------------

    [Test]
    public void DuplicatePropertyAlias_WithinOneType_ProducesError()
    {
        var def = Definition(
            typeof(ValidChildFixture),
            alias: "article",
            key: Guid.NewGuid(),
            properties: new[] { Property("headline"), Property("headline") });

        var errors = new PreFlightValidator().Validate(new[] { def });

        Assert.That(errors, Has.Some.Contains("Duplicate property alias"));
    }

    // --- Duplicate property alias across a class and a composition it implements ---------------

    [Test]
    public void DuplicatePropertyAlias_AcrossCompositionAndImplementingClass_IsNotCurrentlyDetected()
    {
        // NOTE: This documents a real gap found while writing these tests, not desired behavior.
        // PreFlightValidator's duplicate-property-alias check (see PreFlightValidator.cs, the loop
        // building `propAliases` per definition) only looks within a single DocumentTypeDefinition's
        // own Properties list. Composition properties live on a *separate* DocumentTypeDefinition
        // (the one scanned for the [CompositionType] interface) and are never merged with the
        // implementing class's own definition for this check. So two properties that only collide
        // via a shared explicit Alias across a class and a composition it implements (different C#
        // member names, so the scanner's name-based exclusion doesn't apply either) currently slip
        // through PreFlightValidator with no error, only to fail later at the Umbraco API level when
        // ContentTypeSyncEngine wires up the composition. Not fixed here per instructions to report
        // rather than silently patch production code -- flagging this as a candidate follow-up.
        var composition = Definition(
            typeof(ISeoCompositionFixture),
            alias: "seoComposition",
            key: Guid.Parse("20000000-0000-0000-0000-000000000002"),
            properties: new[] { Property("metaTitle") });

        var implementingClass = Definition(
            typeof(ValidChildFixture),
            alias: "articleWithComposition",
            key: Guid.NewGuid(),
            properties: new[] { Property("metaTitle") }, // same alias, unrelated to the composition's own property by name
            compositionKeys: new[] { composition.Key });

        var errors = new PreFlightValidator().Validate(new[] { composition, implementingClass });

        Assert.That(errors, Is.Empty);
    }

    // --- AllowedChildren -------------------------------------------------------------------------

    [Test]
    public void AllowedChildren_ReferencingTypeWithoutDocumentTypeAttribute_ProducesError()
    {
        var def = Definition(
            typeof(ValidChildFixture),
            alias: "parent",
            key: Guid.NewGuid(),
            allowedChildTypes: new[] { typeof(NotADocumentTypeFixture) });

        var errors = new PreFlightValidator().Validate(new[] { def });

        Assert.That(errors, Has.Some.Contains("has no [DocumentType] attribute"));
    }

    [Test]
    public void AllowedChildren_ReferencingValidDiscoveredType_ProducesNoError()
    {
        var childKey = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var child = Definition(typeof(ValidChildFixture), alias: "validChild", key: childKey);
        var parent = Definition(
            typeof(NotADocumentTypeFixture),
            alias: "parent",
            key: Guid.NewGuid(),
            allowedChildTypes: new[] { typeof(ValidChildFixture) });

        var errors = new PreFlightValidator().Validate(new[] { child, parent });

        Assert.That(errors, Is.Empty);
    }

    // --- Composition via base-class inheritance -------------------------------------------------

    [Test]
    public void BaseClassComposition_MatchingKind_ProducesNoError()
    {
        var person = Definition(typeof(PersonFixture), alias: "person", key: Guid.Parse("20000000-0000-0000-0000-000000000005"));
        var author = Definition(
            typeof(AuthorFixture),
            alias: "author",
            key: Guid.Parse("20000000-0000-0000-0000-000000000006"),
            compositionKeys: new[] { person.Key });

        var errors = new PreFlightValidator().Validate(new[] { person, author });

        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void BaseClassComposition_DocumentTypeComposingElementTypeBase_ProducesError()
    {
        var basePerson = Definition(typeof(BasePersonFixture), alias: "basePerson", key: Guid.Parse("20000000-0000-0000-0000-000000000003"));
        var mismatched = Definition(
            typeof(MismatchedElementFixture),
            alias: "mismatchedElement",
            key: Guid.Parse("20000000-0000-0000-0000-000000000004"),
            compositionKeys: new[] { basePerson.Key },
            isElement: true);

        var errors = new PreFlightValidator().Validate(new[] { basePerson, mismatched });

        Assert.That(errors, Has.Some.Contains("composition requires both to be the same kind"));
    }

    // --- ContentPicker / MultiNodeTreePicker document-type references ----------------------------

    private sealed class ContentPickerFixture : ContentPickerDataType
    {
        public ContentPickerFixture(params Type[] allowedContentTypes) => AllowedContentTypes = allowedContentTypes;
        public override Type[] AllowedContentTypes { get; }
    }

    private sealed class MultiNodeTreePickerFixture : MultiNodeTreePickerDataType
    {
        public MultiNodeTreePickerFixture(Type[]? allowedContentTypes = null, DynamicRootConfig? dynamicRoot = null)
        {
            AllowedContentTypes = allowedContentTypes ?? Array.Empty<Type>();
            DynamicRoot = dynamicRoot;
        }

        public override Type[] AllowedContentTypes { get; }
        public override DynamicRootConfig? DynamicRoot { get; }
    }

    [Test]
    public void ContentPickerAllowedContentTypes_ReferencingTypeWithoutDocumentTypeAttribute_ProducesError()
    {
        var def = Definition(
            typeof(ValidChildFixture),
            alias: "hasPicker",
            key: Guid.NewGuid(),
            properties: new[] { Property("related", new ContentPickerFixture(typeof(NotADocumentTypeFixture))) });

        var errors = new PreFlightValidator().Validate(new[] { def });

        Assert.That(errors, Has.Some.Contains("has no [DocumentType] attribute"));
    }

    [Test]
    public void ContentPickerAllowedContentTypes_ReferencingValidDiscoveredType_ProducesNoError()
    {
        var childKey = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var child = Definition(typeof(ValidChildFixture), alias: "validChild", key: childKey);
        var parent = Definition(
            typeof(NotADocumentTypeFixture),
            alias: "hasPicker",
            key: Guid.NewGuid(),
            properties: new[] { Property("related", new ContentPickerFixture(typeof(ValidChildFixture))) });

        var errors = new PreFlightValidator().Validate(new[] { child, parent });

        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void MultiNodeTreePickerAllowedContentTypes_ReferencingTypeWithoutDocumentTypeAttribute_ProducesError()
    {
        var def = Definition(
            typeof(ValidChildFixture),
            alias: "hasMultiPicker",
            key: Guid.NewGuid(),
            properties: new[] { Property("related", new MultiNodeTreePickerFixture(allowedContentTypes: new[] { typeof(NotADocumentTypeFixture) })) });

        var errors = new PreFlightValidator().Validate(new[] { def });

        Assert.That(errors, Has.Some.Contains("has no [DocumentType] attribute"));
    }

    [Test]
    public void MultiNodeTreePickerDynamicRootQueryStep_ReferencingTypeWithoutDocumentTypeAttribute_ProducesError()
    {
        var dynamicRoot = new DynamicRootConfig
        {
            Origin = DynamicRootOrigin.Site,
            QuerySteps = new[]
            {
                new DynamicRootQueryStep
                {
                    Direction = DynamicRootQueryStepDirection.NearestDescendantOrSelf,
                    DocumentTypes = new[] { typeof(NotADocumentTypeFixture) }
                }
            }
        };

        var def = Definition(
            typeof(ValidChildFixture),
            alias: "hasDynamicRoot",
            key: Guid.NewGuid(),
            properties: new[] { Property("related", new MultiNodeTreePickerFixture(dynamicRoot: dynamicRoot)) });

        var errors = new PreFlightValidator().Validate(new[] { def });

        Assert.That(errors, Has.Some.Contains("has no [DocumentType] attribute"));
    }

    [Test]
    public void MultiNodeTreePickerDynamicRootQueryStep_ReferencingValidDiscoveredType_ProducesNoError()
    {
        var childKey = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var child = Definition(typeof(ValidChildFixture), alias: "validChild", key: childKey);

        var dynamicRoot = new DynamicRootConfig
        {
            Origin = DynamicRootOrigin.Site,
            QuerySteps = new[]
            {
                new DynamicRootQueryStep
                {
                    Direction = DynamicRootQueryStepDirection.NearestDescendantOrSelf,
                    DocumentTypes = new[] { typeof(ValidChildFixture) }
                }
            }
        };

        var parent = Definition(
            typeof(NotADocumentTypeFixture),
            alias: "hasDynamicRoot",
            key: Guid.NewGuid(),
            properties: new[] { Property("related", new MultiNodeTreePickerFixture(dynamicRoot: dynamicRoot)) });

        var errors = new PreFlightValidator().Validate(new[] { child, parent });

        Assert.That(errors, Is.Empty);
    }

    // --- Dictionary item key collisions ----------------------------------------------------------

    [Test]
    public void DictionaryItems_TwoLeavesWithSameKey_ProducesError()
    {
        var fieldA = typeof(DictionaryFixtureA).GetField(nameof(DictionaryFixtureA.Greeting))!;
        var fieldB = typeof(DictionaryFixtureB).GetField(nameof(DictionaryFixtureB.Greeting))!;

        var definitions = new[]
        {
            new DictionaryItemDefinition(fieldA, "Greeting", Guid.NewGuid(), []),
            new DictionaryItemDefinition(fieldB, "Greeting", Guid.NewGuid(), []),
        };

        var errors = new PreFlightValidator().Validate(Array.Empty<DocumentTypeDefinition>(), dictionaryDefinitions: definitions);

        Assert.That(errors, Has.Some.Contains("Duplicate dictionary item key"));
    }

    [Test]
    public void DictionaryItems_LeafKeyCollidingWithAutoCreatedParentContainerName_ProducesError()
    {
        // Parent chain ["DictionaryContainerFixture"] means a parent DictionaryItem with that key
        // (ValidateDictionaryItems claims it) is auto-created. A leaf item literally keyed with
        // that same class name collides with the auto-created parent.
        var field = typeof(DictionaryFixtureA).GetField(nameof(DictionaryFixtureA.Greeting))!;

        var definitions = new[]
        {
            new DictionaryItemDefinition(field, nameof(DictionaryContainerFixture), Guid.NewGuid(), [new DictionaryParentDefinition(nameof(DictionaryContainerFixture), Guid.NewGuid())]),
        };

        var errors = new PreFlightValidator().Validate(Array.Empty<DocumentTypeDefinition>(), dictionaryDefinitions: definitions);

        Assert.That(errors, Has.Some.Contains("Duplicate dictionary item key"));
    }

    [Test]
    public void DictionaryItems_TwoItemsWithSameGuid_ProducesError()
    {
        var key = Guid.NewGuid();
        var fieldA = typeof(DictionaryFixtureA).GetField(nameof(DictionaryFixtureA.Greeting))!;
        var fieldB = typeof(DictionaryFixtureB).GetField(nameof(DictionaryFixtureB.Greeting))!;

        var definitions = new[]
        {
            new DictionaryItemDefinition(fieldA, "Hello", key, []),
            new DictionaryItemDefinition(fieldB, "Goodbye", key, []),
        };

        var errors = new PreFlightValidator().Validate(Array.Empty<DocumentTypeDefinition>(), dictionaryDefinitions: definitions);

        Assert.That(errors, Has.Some.Contains("Duplicate dictionary item GUID"));
    }

    [Test]
    public void DictionaryItems_SameContainerWithDifferentGuids_ProducesError()
    {
        var fieldA = typeof(DictionaryFixtureA).GetField(nameof(DictionaryFixtureA.Greeting))!;
        var fieldB = typeof(DictionaryFixtureB).GetField(nameof(DictionaryFixtureB.Greeting))!;

        var definitions = new[]
        {
            new DictionaryItemDefinition(fieldA, "Hello", Guid.NewGuid(), [new DictionaryParentDefinition("Buttons", Guid.NewGuid())]),
            new DictionaryItemDefinition(fieldB, "Goodbye", Guid.NewGuid(), [new DictionaryParentDefinition("Buttons", Guid.NewGuid())]),
        };

        var errors = new PreFlightValidator().Validate(Array.Empty<DocumentTypeDefinition>(), dictionaryDefinitions: definitions);

        Assert.That(errors, Has.Some.Contains("Dictionary container 'Buttons' is declared with different GUIDs"));
    }

    private static class DictionaryContainerFixture { }

    private static class DictionaryFixtureA
    {
        public const string Greeting = nameof(Greeting);
    }

    private static class DictionaryFixtureB
    {
        public const string Greeting = nameof(Greeting);
    }

    // --- Negative-space: a fully valid, non-colliding set of definitions --------------------------

    [Test]
    public void FullyValidDefinitions_ProduceNoErrors()
    {
        var childKey = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var child = Definition(typeof(ValidChildFixture), alias: "validChild", key: childKey, properties: new[] { Property("headline") });
        var parent = Definition(
            typeof(NotADocumentTypeFixture),
            alias: "parent",
            key: Guid.NewGuid(),
            properties: new[] { Property("summary") },
            allowedChildTypes: new[] { typeof(ValidChildFixture) });

        var dictionaryField = typeof(DictionaryFixtureA).GetField(nameof(DictionaryFixtureA.Greeting))!;
        var dictionaryDefinitions = new[] { new DictionaryItemDefinition(dictionaryField, "Greeting", Guid.NewGuid(), []) };

        var errors = new PreFlightValidator().Validate(new[] { child, parent }, dictionaryDefinitions: dictionaryDefinitions);

        Assert.That(errors, Is.Empty);
    }

    // --- SeedContent ------------------------------------------------------------------------------

    private sealed class SeedFixtureA { }
    private sealed class SeedFixtureB { }
    private sealed class SeedFixtureC { }

    private static SeedContentDefinition Seed(Type clrType, Guid key, Type documentType, Type? parent = null) =>
        new(ClrType: clrType, Key: key, DocumentType: documentType, Name: clrType.Name, Parent: parent);

    [Test]
    public void SeedContent_DuplicateKey_ProducesError()
    {
        var sharedKey = Guid.NewGuid();
        var a = Seed(typeof(SeedFixtureA), sharedKey, typeof(ValidChildFixture));
        var b = Seed(typeof(SeedFixtureB), sharedKey, typeof(ValidChildFixture));

        var errors = new PreFlightValidator().Validate(
            new[] { Definition(typeof(ValidChildFixture), alias: "validChild", key: Guid.Parse("20000000-0000-0000-0000-000000000001")) },
            seedContentDefinitions: new[] { a, b });

        Assert.That(errors, Has.Some.Contains("Duplicate seed content GUID"));
    }

    [Test]
    public void SeedContent_DocumentTypeWithoutDocumentTypeAttribute_ProducesError()
    {
        var seed = Seed(typeof(SeedFixtureA), Guid.NewGuid(), typeof(NotADocumentTypeFixture));

        var errors = new PreFlightValidator().Validate(
            Array.Empty<DocumentTypeDefinition>(),
            seedContentDefinitions: new[] { seed });

        Assert.That(errors, Has.Some.Contains("has no [DocumentType] attribute"));
    }

    [Test]
    public void SeedContent_DocumentTypeNotInScannedSet_ProducesError()
    {
        var seed = Seed(typeof(SeedFixtureA), Guid.NewGuid(), typeof(ValidChildFixture));

        // ValidChildFixture carries a real [DocumentType] attribute, but it's deliberately not passed
        // in the `definitions` list here, so its key never lands in the scanned-keys set.
        var errors = new PreFlightValidator().Validate(
            Array.Empty<DocumentTypeDefinition>(),
            seedContentDefinitions: new[] { seed });

        Assert.That(errors, Has.Some.Contains("was not discovered in the scanned assembly set"));
    }

    [Test]
    public void SeedContent_ParentNotDeclaredAsSeed_ProducesError()
    {
        var seed = Seed(typeof(SeedFixtureA), Guid.NewGuid(), typeof(ValidChildFixture), parent: typeof(SeedFixtureB));

        var errors = new PreFlightValidator().Validate(
            new[] { Definition(typeof(ValidChildFixture), alias: "validChild", key: Guid.Parse("20000000-0000-0000-0000-000000000001")) },
            seedContentDefinitions: new[] { seed });

        Assert.That(errors, Has.Some.Contains("has no [SeedContent] attribute"));
    }

    [Test]
    public void SeedContent_ParentCycle_ProducesError()
    {
        var a = Seed(typeof(SeedFixtureA), Guid.NewGuid(), typeof(ValidChildFixture), parent: typeof(SeedFixtureB));
        var b = Seed(typeof(SeedFixtureB), Guid.NewGuid(), typeof(ValidChildFixture), parent: typeof(SeedFixtureA));

        var errors = new PreFlightValidator().Validate(
            new[] { Definition(typeof(ValidChildFixture), alias: "validChild", key: Guid.Parse("20000000-0000-0000-0000-000000000001")) },
            seedContentDefinitions: new[] { a, b });

        Assert.That(errors, Has.Some.Contains("cycle"));
    }

    [Test]
    public void SeedContent_SelfReferencingParent_ProducesCycleError()
    {
        var seed = Seed(typeof(SeedFixtureA), Guid.NewGuid(), typeof(ValidChildFixture), parent: typeof(SeedFixtureA));

        var errors = new PreFlightValidator().Validate(
            new[] { Definition(typeof(ValidChildFixture), alias: "validChild", key: Guid.Parse("20000000-0000-0000-0000-000000000001")) },
            seedContentDefinitions: new[] { seed });

        Assert.That(errors, Has.Some.Contains("cycle"));
    }

    [Test]
    public void SeedContent_ValidChainOfThreeLevels_ProducesNoError()
    {
        var docTypeKey = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var a = Seed(typeof(SeedFixtureA), Guid.NewGuid(), typeof(ValidChildFixture));
        var b = Seed(typeof(SeedFixtureB), Guid.NewGuid(), typeof(ValidChildFixture), parent: typeof(SeedFixtureA));
        var c = Seed(typeof(SeedFixtureC), Guid.NewGuid(), typeof(ValidChildFixture), parent: typeof(SeedFixtureB));

        var errors = new PreFlightValidator().Validate(
            new[] { Definition(typeof(ValidChildFixture), alias: "validChild", key: docTypeKey) },
            seedContentDefinitions: new[] { a, b, c });

        Assert.That(errors, Is.Empty);
    }
    // --- [CompositionOf] and [PropertyGroup] ---------------------------------------------------------

    [CompositionOf(typeof(NotADocumentTypeFixture))]
    private interface IDanglingFaceFixture { }

    [DocumentType(Name: "Dangling Face Implementer", Guid = "20000000-0000-0000-0000-0000000000f1")]
    private sealed class DanglingFaceImplementerFixture : IDanglingFaceFixture { }

    [Test]
    public void CompositionOf_TargetWithoutDocumentOrElementTypeAttribute_ProducesError()
    {
        var def = Definition(typeof(DanglingFaceImplementerFixture), "danglingFace", Guid.Parse("20000000-0000-0000-0000-0000000000f1"));

        var errors = new PreFlightValidator().Validate([def]);

        Assert.That(errors, Has.Some.Contains("[CompositionOf]").And.Contains(nameof(NotADocumentTypeFixture)));
    }

    private static PropertyDefinition Nested(string alias, string group, string tab) =>
        Property(alias, group) with { TabName = tab };

    [Test]
    public void PropertyGroup_MatchingAUsedTabOrGroup_IsValid()
    {
        var def = Definition(typeof(ValidChildFixture), "page", Guid.NewGuid(), [Property("a", "Content"), Nested("b", "Meta Tags", "SEO")]) with
        {
            GroupDeclarations = [new("Content", null, "main", -1, null), new("SEO", null, null, 2, null), new("Meta Tags", "SEO", null, 0, null)]
        };

        Assert.That(new PreFlightValidator().Validate([def]), Is.Empty);
    }

    [Test]
    public void PropertyGroup_NotUsedByAnyProperty_ProducesError()
    {
        var def = Definition(typeof(ValidChildFixture), "page", Guid.NewGuid(), [Property("a", "Content")]) with
        {
            GroupDeclarations = [new("Meta Tags", null, null, 1, null)]
        };

        Assert.That(new PreFlightValidator().Validate([def]), Has.Some.Contains("[PropertyGroup] 'Meta Tags'").And.Contains("doesn't match"));
    }

    [Test]
    public void PropertyGroup_DeclaredTwice_ProducesError()
    {
        var def = Definition(typeof(ValidChildFixture), "page", Guid.NewGuid(), [Property("a", "Content")]) with
        {
            GroupDeclarations = [new("Content", null, null, 1, null), new("Content", null, "other", 2, null)]
        };

        Assert.That(new PreFlightValidator().Validate([def]), Has.Some.Contains("declared more than once"));
    }

    [Test]
    public void PropertyGroup_IsGroupOnATabContainingNestedGroups_ProducesError()
    {
        var def = Definition(typeof(ValidChildFixture), "page", Guid.NewGuid(), [Nested("b", "Meta Tags", "SEO")]) with
        {
            GroupDeclarations = [new("SEO", null, null, null, true)]
        };

        Assert.That(new PreFlightValidator().Validate([def]), Has.Some.Contains("IsGroup = true"));
    }

    // --- Block List/Grid references ----------------------------------------------------------------

    [Test]
    public void BlockGrid_AreaAllowanceForAnUndiscoveredElementType_ProducesError()
    {
        var block = Definition(typeof(BlockFixture), "blockFixture", Guid.Parse("20000000-0000-0000-0000-000000000007"), isElement: true);
        var page = Definition(typeof(ValidChildFixture), "page", Guid.NewGuid(), [Property("grid", new GridWithAreaAllowance())]);

        Assert.That(new PreFlightValidator().Validate([block, page]),
            Has.One.Contains(nameof(UndiscoveredBlockFixture)).And.Contains("not discovered"));
    }

    [Test]
    public void BlockGrid_BlockInAnUndeclaredGroup_ProducesError()
    {
        var block = Definition(typeof(BlockFixture), "blockFixture", Guid.Parse("20000000-0000-0000-0000-000000000007"), isElement: true);
        var page = Definition(typeof(ValidChildFixture), "page", Guid.NewGuid(), [Property("grid", new GridWithUndeclaredGroup())]);

        Assert.That(new PreFlightValidator().Validate([block, page]),
            Has.One.Contains("group 'Layout'").And.Contains("isn't one of BlockGroups"));
    }
}
