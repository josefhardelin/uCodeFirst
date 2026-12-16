using uCodeFirst.DataTypes.Bases;
using uCodeFirst.Importer;
using uCodeFirst.Importer.Generation;
using uCodeFirst.Importer.USync;
using uCodeFirst.Importer.Verification;

namespace uCodeFirst.Tests.Importer;

// End to end over a small site in ModelsBuilder + uSync v17 shape: a page composing an element-type mixin (the
// ModelsBuilder "ISeoMixin" + "SeoMixin" pair), nested and top-level groups, an ungrouped property, allowed
// children, a ready-made and a package data type, a media model, dictionary items and uSync delete markers.
[TestFixture]
public class ImporterTests
{
    private const string HomeKey = "11111111-0000-0000-0000-000000000001";
    private const string SeoKey = "11111111-0000-0000-0000-000000000002";
    private const string NewsKey = "11111111-0000-0000-0000-000000000003";
    private const string TextstringKey = "22222222-0000-0000-0000-000000000001";
    private const string PickerKey = "22222222-0000-0000-0000-000000000002";
    private const string IntroPropertyKey = "7d1e0c52-5a8b-4f3e-9c41-2b6f8a0d93e7";

    private string _root = null!;
    private ImportResult _result = null!;

    private string Output => Path.Combine(_root, "out");

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "ucodefirst-importer-" + Guid.NewGuid().ToString("N"));
        var contentTypes = Directory.CreateDirectory(Path.Combine(_root, "uSync", "v17", "ContentTypes")).FullName;
        var dataTypes = Directory.CreateDirectory(Path.Combine(_root, "uSync", "v17", "DataTypes")).FullName;
        var models = Directory.CreateDirectory(Path.Combine(_root, "models")).FullName;
        var dictionary = Directory.CreateDirectory(Path.Combine(_root, "uSync", "v17", "Dictionary")).FullName;
        var mediaTypes = Directory.CreateDirectory(Path.Combine(_root, "uSync", "v17", "MediaTypes")).FullName;
        var templates = Directory.CreateDirectory(Path.Combine(_root, "uSync", "v17", "Templates")).FullName;

        File.WriteAllText(Path.Combine(contentTypes, "home.config"), HomeConfig);
        File.WriteAllText(Path.Combine(contentTypes, "seomixin.config"), SeoMixinConfig);
        File.WriteAllText(Path.Combine(contentTypes, "newsitem.config"), NewsItemConfig);
        File.WriteAllText(Path.Combine(contentTypes, "old.config"), """<?xml version="1.0" encoding="utf-8"?><Empty Key="11111111-0000-0000-0000-0000000000ff" Alias="old" Change="Delete" />""");
        File.WriteAllText(Path.Combine(dataTypes, "textstring.config"), DataTypeConfig(TextstringKey, "Textstring", "Umbraco.TextBox", "Umb.PropertyEditorUi.TextBox", "{}"));
        File.WriteAllText(Path.Combine(dataTypes, "picker.config"), DataTypeConfig(PickerKey, "Intro Picker", "Acme.Picker", "Acme.PropertyEditorUi.Picker", """{ "multiple": false, "types": [ "image", "document" ], "limit": 1.5 }"""));
        File.WriteAllText(Path.Combine(dataTypes, "unused.config"), DataTypeConfig("22222222-0000-0000-0000-000000000009", "Unused", "Umbraco.TextBox", "Umb.PropertyEditorUi.TextBox", "{}"));

        File.WriteAllText(Path.Combine(dictionary, "readmore.config"), DictionaryConfig(ReadMoreKey, "Read more", parent: null));
        File.WriteAllText(Path.Combine(dictionary, "buttons.config"), DictionaryConfig(ButtonsKey, "Buttons", parent: null));
        File.WriteAllText(Path.Combine(dictionary, "submit.config"), DictionaryConfig(SubmitKey, "Submit", parent: "Buttons"));
        // Spells the same C# name as its parent class — which a member can't have (CS0542).
        File.WriteAllText(Path.Combine(dictionary, "buttonsbang.config"), DictionaryConfig("33333333-0000-0000-0000-000000000004", "Buttons!", parent: "Buttons"));
        File.WriteAllText(Path.Combine(dictionary, "gone.config"), """<?xml version="1.0" encoding="utf-8"?><Empty Key="33333333-0000-0000-0000-0000000000ff" Alias="Gone" Change="Delete" />""");

        File.WriteAllText(Path.Combine(templates, "master.config"), TemplateConfig(MasterTemplateKey, "master", "Master", parent: null));
        File.WriteAllText(Path.Combine(templates, "home.config"), TemplateConfig(HomeTemplateKey, "Home", "Home", parent: "master"));
        File.WriteAllText(Path.Combine(templates, "old.config"), """<?xml version="1.0" encoding="utf-8"?><Empty Key="55555555-0000-0000-0000-0000000000ff" Alias="old" Change="Delete" />""");

        File.WriteAllText(Path.Combine(mediaTypes, "image.config"), """<?xml version="1.0" encoding="utf-8"?><MediaType Key="44444444-0000-0000-0000-000000000001" Alias="Image" Level="1" />""");

        File.WriteAllText(Path.Combine(models, "Home.generated.cs"), HomeModel);
        File.WriteAllText(Path.Combine(models, "SeoMixin.generated.cs"), SeoMixinModel);
        File.WriteAllText(Path.Combine(models, "NewsItem.generated.cs"), NewsItemModel);
        File.WriteAllText(Path.Combine(models, "Image.generated.cs"), ImageModel);

        // Pointed at uSync/ rather than uSync/v17 on purpose: the importer finds the versioned folder itself.
        _result = uCodeFirst.Importer.Importer.Run(new ImportOptions(Path.Combine(_root, "uSync"), models, Output));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private VerificationResult Verify() => RoundTripVerifier.Verify(
        Output,
        _result.USyncContentTypes.Where(c => !_result.ContentTypesWithoutModel.Contains(c.Alias)).ToList(),
        _result.USyncDataTypes,
        _result.USyncDictionaryItems,
        _result.USyncTemplates);

    private string Read(string relativePath) => File.ReadAllText(Path.Combine(Output, relativePath));

    [Test]
    public void Run_ImportsContentTypesAndUsedDataTypes_AndCleansUpOtherModels()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_result.DocumentTypes, Is.EqualTo(2));
            Assert.That(_result.ElementTypes, Is.EqualTo(1));
            Assert.That(_result.ModelFilesWritten, Is.EquivalentTo(new[] { "Pages/Home.cs", "Compositions/SeoMixin.cs", "Pages/NewsItem.cs" }));
            Assert.That(_result.OtherModels, Is.EqualTo(new[] { "Media/Image.cs" }));
            Assert.That(Read("Models/Media/Image.cs"), Is.EqualTo(ExpectedImage));
            Assert.That(_result.DataTypes.Select(d => d.Source.Name), Is.EquivalentTo(new[] { "Textstring", "Intro Picker" }), "Unused data types aren't generated.");
            Assert.That(_result.Warnings, Is.Empty);
        });
    }

    [Test]
    public void Run_Output_CompilesScansAndMatchesUSync()
    {
        var verification = Verify();

        Assert.That(verification.Findings, Is.Empty, () => string.Join("\n", verification.Findings));
        Assert.That(verification.ContentTypes, Is.EqualTo(3));
        Assert.That(verification.Properties, Is.EqualTo(6));
        Assert.That(verification.DictionaryItems, Is.EqualTo(4));
        Assert.That(verification.Templates, Is.EqualTo(2));
    }

    [Test]
    public void Run_WithBaseNamespace_PutsModelsDataTypesAndDictionaryUnderIt()
    {
        Directory.Delete(Output, recursive: true);
        _result = uCodeFirst.Importer.Importer.Run(new ImportOptions(Path.Combine(_root, "uSync"), Path.Combine(_root, "models"), Output, BaseNamespace: "Acme.CodeFirst"));

        Assert.Multiple(() =>
        {
            Assert.That(Read("Models/Pages/Home.cs"), Does.Contain("namespace Acme.CodeFirst.Models\n"));
            Assert.That(Read("Models/Pages/Home.cs"), Does.Contain("public string? MetaTitle => this.PropertyValue<string>(_publishedValueFallback);"), "The mixin's static getter is inlined.");
            Assert.That(Read("Models/Pages/Home.cs"), Does.Contain("using Acme.CodeFirst.DataTypes;"));
            Assert.That(Read("Models/Media/Image.cs"), Is.EqualTo(ExpectedImage.Replace("Umbraco.Cms.Web.Common.PublishedModels", "Acme.CodeFirst.Models")));
            Assert.That(Directory.EnumerateFiles(Path.Combine(Output, "DataTypes")).Select(File.ReadAllText),
                Has.All.Contains("namespace Acme.CodeFirst.DataTypes;"));
            Assert.That(Read("Dictionary/DictionaryKeys.cs"), Does.Contain("namespace Acme.CodeFirst.Dictionary;"));
            Assert.That(Directory.EnumerateFiles(Output, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText),
                Has.None.Contains("PublishedModels"));
        });
        Assert.That(Verify().Findings, Is.Empty, () => string.Join("\n", Verify().Findings));
    }

    [Test]
    public void Run_WithModelsNamespace_OverridesTheBase()
    {
        Directory.Delete(Output, recursive: true);
        uCodeFirst.Importer.Importer.Run(new ImportOptions(Path.Combine(_root, "uSync"), Path.Combine(_root, "models"), Output,
            BaseNamespace: "Acme.CodeFirst", ModelsNamespace: "Acme.Models"));

        Assert.That(Read("Models/Pages/Home.cs"), Does.Contain("namespace Acme.Models\n"));
        Assert.That(Read("Models/Pages/Home.cs"), Does.Contain("using Acme.CodeFirst.DataTypes;"));
    }

    [Test]
    public void Run_Dictionary_DeclaresKeysAndHierarchyWithRealKeysAsValues()
    {
        var keys = Read("Dictionary/DictionaryKeys.cs");

        Assert.Multiple(() =>
        {
            Assert.That(keys, Does.Contain($"[DictionaryItem(Guid = \"{ReadMoreKey}\")]\n    public const string ReadMore = \"Read more\";"));
            Assert.That(keys, Does.Contain($"[DictionaryItem(Guid = \"{ButtonsKey}\")]\n    public static class Buttons\n    {{"), "A parent item is a nested class carrying its uSync key; no Alias needed when its name is its key.");
            Assert.That(keys, Does.Contain("public const string Key = \"Buttons\";"));
            Assert.That(keys, Does.Contain($"[DictionaryItem(Guid = \"{SubmitKey}\")]\n        public const string Submit = nameof(Submit);"));
            Assert.That(keys, Does.Contain("public const string Buttons2 = \"Buttons!\";"));
            Assert.That(keys, Does.Not.Contain("Gone"));
        });
    }

    [Test]
    public void Verify_DictionaryItemMissingFromOutput_IsReported()
    {
        var keys = Path.Combine(Output, "Dictionary", "DictionaryKeys.cs");
        File.WriteAllText(keys, File.ReadAllText(keys).Replace("\"Read more\"", "\"Read less\""));

        var findings = Verify().Findings;

        Assert.That(findings, Has.Some.Contains("dictionary: 'Read more' isn't declared in code"));
        Assert.That(findings, Has.Some.Contains("dictionary: 'Read less' is declared in code but isn't in uSync"));
    }

    [Test]
    public void Verify_DictionaryItemWithDifferentKey_IsReported()
    {
        var keys = Path.Combine(Output, "Dictionary", "DictionaryKeys.cs");
        File.WriteAllText(keys, File.ReadAllText(keys).Replace(SubmitKey, "33333333-0000-0000-0000-0000000000aa"));

        Assert.That(Verify().Findings, Has.Some.Contains($"dictionary: 'Submit' has key 33333333-0000-0000-0000-0000000000aa in code, {SubmitKey} in uSync."));
    }

    [Test]
    public void Run_Templates_DeclaresAliasesMastersAndKeys_AndModelsReferenceThem()
    {
        var templates = Read("Models/Templates.cs");

        Assert.Multiple(() =>
        {
            Assert.That(templates, Does.Contain("namespace Umbraco.Cms.Web.Common.PublishedModels;"), "Next to the models, in their namespace.");
            Assert.That(templates, Does.Contain($"[Template(Guid = \"{MasterTemplateKey}\")]\n    public const string Master = \"master\";"));
            Assert.That(templates, Does.Contain($"[Template(Master = Master, Guid = \"{HomeTemplateKey}\")]\n    public const string Home = nameof(Home);"));
            Assert.That(templates, Does.Not.Contain("\"old\""), "uSync delete markers are skipped.");
            Assert.That(Read("Models/Pages/Home.cs"), Does.Contain("DefaultTemplate: Templates.Home"));
        });
    }

    [Test]
    public void Verify_TemplateWithDifferentKeyOrMaster_IsReported()
    {
        var templates = Path.Combine(Output, "Models", "Templates.cs");
        File.WriteAllText(templates, File.ReadAllText(templates)
            .Replace(MasterTemplateKey, "55555555-0000-0000-0000-0000000000aa")
            .Replace("[Template(Master = Master, ", "[Template("));

        var findings = Verify().Findings;

        Assert.That(findings, Has.Some.Contains($"template: 'master' has key 55555555-0000-0000-0000-0000000000aa in code, {MasterTemplateKey} in uSync."));
        Assert.That(findings, Has.Some.Contains("template: 'Home' has master '(none)' in code, 'master' in uSync."));
    }

    [Test]
    public void Verify_EditedOutput_ReportsTheDifference()
    {
        var home = Path.Combine(Output, "Models", "Pages", "Home.cs");
        File.WriteAllText(home, File.ReadAllText(home).Replace("Name = \"Intro text\"", "Name = \"Intro\""));

        Assert.That(Verify().Findings, Has.Some.Contains("home.intro: name is 'Intro' in code, 'Intro text' in uSync"));
    }

    [Test]
    public void Run_ModelFile_KeepsModelsBuilderCodeAndAddsAttributes()
    {
        var home = Read("Models/Pages/Home.cs");

        Assert.Multiple(() =>
        {
            Assert.That(home, Does.Not.Contain("<auto-generated"), "Analyzers skip generated code.");
            Assert.That(home, Does.Contain("using uCodeFirst.Attributes;"));
            Assert.That(home, Does.Contain("[AllowedChildren(typeof(NewsItem))]"));
            Assert.That(home, Does.Contain("\t\t[Group(\"Hero Text\", SortOrder: 1, Tab = \"Hero\")]\n\t\t[IntroPickerDataType(Name = \"Intro text\", ValidationRegex = \"^.{0,200}$\", LabelOnTop = true, Guid = \"7d1e0c52-5a8b-4f3e-9c41-2b6f8a0d93e7\")]\n\t\tpublic string? Intro => this.PropertyValue<string>(_publishedValueFallback);"));
            Assert.That(home, Does.Contain("[Group(Groups.None, SortOrder: 2)]"));
            Assert.That(home, Does.Contain("using uCodeFirst;"));
            Assert.That(home, Does.Contain("[PropertyGroup(\"Meta\", SortOrder = 3, IsGroup = true)]"));
            Assert.That(home, Does.Contain("public string? Heading => this.PropertyValue<string>(_publishedValueFallback);"));
            Assert.That(Read("Models/Compositions/SeoMixin.cs"), Does.Contain("[CompositionOf(typeof(SeoMixin))]\n\tpublic interface ISeoMixin"));
        });
    }

    [Test]
    public void Run_ModelFile_DropsModelsBuilderToolingNoise()
    {
        var home = Read("Models/Pages/Home.cs");
        var seo = Read("Models/Compositions/SeoMixin.cs");

        Assert.Multiple(() =>
        {
            foreach (var file in new[] { home, seo })
            {
                Assert.That(file, Does.Not.Contain("GeneratedCode"));
                Assert.That(file, Does.Not.Contain("MaybeNull"));
                Assert.That(file, Does.Not.Contain("///"));
                Assert.That(file, Does.Not.Contain("#pragma"));
                Assert.That(file, Does.Not.Contain("#nullable"));
                Assert.That(file, Does.Not.Contain("// helpers").And.Not.Contain("// ctor").And.Not.Contain("// properties"));
                Assert.That(file, Does.Not.Contain("ModelItemType").And.Not.Contain("GetModelContentType").And.Not.Contain("GetModelPropertyType"));
                Assert.That(file, Does.Not.Match(@"\n[ \t]*\n[ \t]*\n"), "No runs of blank lines left behind.");
                Assert.That(file, Does.Not.Contain("using System.Linq.Expressions;").And.Not.Contain("using Umbraco.Cms.Core.PublishedCache;"));
                Assert.That(file, Does.Contain("using Umbraco.Cms.Core.Models.PublishedContent;"));
                Assert.That(file, Does.Not.Contain("partial ").And.Not.Contain("virtual "));
                Assert.That(file, Does.Not.Contain("global::"));
                Assert.That(file, Does.Not.Contain("ImplementPropertyType").And.Not.Contain("GetMetaTitle").And.Not.Contain("\"metaTitle\""));
                Assert.That(file, Does.Not.Contain("using Umbraco.Cms.Infrastructure.ModelsBuilder;"), "Unused once [ImplementPropertyType] is gone.");
            }

            Assert.That(home, Does.Contain("\t\tpublic const string ModelTypeAlias = \"home\";\n\n\t\tprivate IPublishedValueFallback _publishedValueFallback;"));
            Assert.That(home, Does.Contain("\t{\n\t\tpublic const string ModelTypeAlias"), "No blank line left at the top of the class.");
            Assert.That(seo, Does.Contain("\t\tstring? MetaTitle { get; }"));
            Assert.That(seo, Does.Contain("public string? MetaTitle => this.PropertyValue<string>(_publishedValueFallback);"));
            Assert.That(seo, Does.Contain("\t[CompositionOf(typeof(SeoMixin))]\n\tpublic interface ISeoMixin"));
        });
    }

    [Test]
    public void Run_DataTypes_UseTypedBaseOnlyWhenItsDefaultsMatchExactly()
    {
        var textstring = _result.DataTypes.Single(d => d.Source.Name == "Textstring");
        var picker = _result.DataTypes.Single(d => d.Source.Name == "Intro Picker");

        Assert.Multiple(() =>
        {
            Assert.That(textstring.TypedBase, Is.EqualTo(typeof(TextStringDataType)));
            Assert.That(textstring.ClassName, Is.EqualTo("TextstringDataType"));
            Assert.That(picker.TypedBase, Is.Null);
            Assert.That(Read("DataTypes/IntroPickerDataType.cs"), Does.Contain("public override string EditorAlias => \"Acme.Picker\";"));
        });
    }

    [Test]
    public void Run_NonEmptyOutputWithoutOverwrite_Throws()
    {
        var models = Path.Combine(_root, "models");

        Assert.Throws<InvalidOperationException>(() => uCodeFirst.Importer.Importer.Run(new ImportOptions(Path.Combine(_root, "uSync"), models, Output)));
        Assert.DoesNotThrow(() => uCodeFirst.Importer.Importer.Run(new ImportOptions(Path.Combine(_root, "uSync"), models, Output, Overwrite: true)));
    }

    [TestCase("Image DAM Picker", "ImageDAMPicker")]
    [TestCase("True/false", "TrueFalse")]
    [TestCase("Label (bigint)", "LabelBigint")]
    [TestCase("1 column", "_1Column")]
    public void ToPascalIdentifier_KeepsLettersAndStartsEachWordUpperCase(string name, string expected) =>
        Assert.That(CSharp.ToPascalIdentifier(name), Is.EqualTo(expected));

    [Test]
    public void DataTypeGenerator_SameNameTwice_GetsDistinctClassNames()
    {
        var generated = new DataTypeGenerator("Site.DataTypes").Generate(
        [
            new USyncDataType(Guid.NewGuid(), "Tags", "Umbraco.Tags", "Umb.PropertyEditorUi.Tags", "{}", "a.config"),
            new USyncDataType(Guid.NewGuid(), "tags", "Umbraco.Tags", "Umb.PropertyEditorUi.Tags", "{}", "b.config"),
        ]);

        Assert.That(generated.Select(g => g.ClassName), Is.EquivalentTo(new[] { "TagsDataType", "TagsDataType2" }));
    }

    // ---- Fixtures ---------------------------------------------------------------------------------------------

    private const string ReadMoreKey = "33333333-0000-0000-0000-000000000001";
    private const string ButtonsKey = "33333333-0000-0000-0000-000000000002";
    private const string SubmitKey = "33333333-0000-0000-0000-000000000003";

    private const string MasterTemplateKey = "55555555-0000-0000-0000-000000000001";
    private const string HomeTemplateKey = "55555555-0000-0000-0000-000000000002";

    private static string TemplateConfig(string key, string alias, string name, string? parent) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <Template Key="{key}" Alias="{alias}" Level="{(parent is null ? 1 : 2)}">
          <Name>{name}</Name>
          <Parent>{parent}</Parent>
        </Template>
        """;

    private static string DictionaryConfig(string key, string itemKey, string? parent) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <Dictionary Key="{key}" Alias="{itemKey}" Level="{(parent is null ? 1 : 2)}">
          <Info>{(parent is null ? "" : $"<Parent>{parent}</Parent>")}</Info>
          <Translations>
            <Translation Language="en-US">{itemKey} (en)</Translation>
          </Translations>
        </Dictionary>
        """;

    internal static string DataTypeConfig(string key, string name, string editor, string ui, string config) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <DataType Key="{key}" Alias="{name}" Level="1">
          <Info>
            <Name>{name}</Name>
            <EditorAlias>{editor}</EditorAlias>
            <EditorUIAlias>{ui}</EditorUIAlias>
          </Info>
          <Config><![CDATA[{config}]]></Config>
        </DataType>
        """;

    internal static string Property(string alias, string name, string dataType, string? tab, int sortOrder, string variations = "Nothing",
        bool mandatory = false, string validation = "", string mandatoryMessage = "", bool labelOnTop = false, string? key = null) => $"""
            <GenericProperty>
              <Key>{key ?? Guid.NewGuid().ToString()}</Key>
              <Name>{name}</Name>
              <Alias>{alias}</Alias>
              <Definition>{dataType}</Definition>
              <Type>Whatever</Type>
              <Mandatory>{mandatory.ToString().ToLowerInvariant()}</Mandatory>
              <Validation>{validation}</Validation>
              <Description><![CDATA[]]></Description>
              <SortOrder>{sortOrder}</SortOrder>
              {(tab is null ? "<Tab></Tab>" : $"<Tab Alias=\"{tab}\">x</Tab>")}
              <Variations>{variations}</Variations>
              <MandatoryMessage>{mandatoryMessage}</MandatoryMessage>
              <ValidationRegExpMessage></ValidationRegExpMessage>
              <LabelOnTop>{labelOnTop.ToString().ToLowerInvariant()}</LabelOnTop>
            </GenericProperty>
        """;

    internal static string Tab(string alias, string caption, string type, int sortOrder) => $"""
            <Tab>
              <Key>{Guid.NewGuid()}</Key>
              <Caption>{caption}</Caption>
              <Alias>{alias}</Alias>
              <Type>{type}</Type>
              <SortOrder>{sortOrder}</SortOrder>
            </Tab>
        """;

    private static readonly string HomeConfig = $"""
        <?xml version="1.0" encoding="utf-8"?>
        <ContentType Key="{HomeKey}" Alias="home" Level="1">
          <Info>
            <Name>Home Page</Name>
            <Icon>icon-home color-blue</Icon>
            <Description></Description>
            <AllowAtRoot>True</AllowAtRoot>
            <ListView>00000000-0000-0000-0000-000000000000</ListView>
            <Variations>Culture</Variations>
            <IsElement>false</IsElement>
            <HistoryCleanup>
              <PreventCleanup>True</PreventCleanup>
              <KeepAllVersionsNewerThanDays>7</KeepAllVersionsNewerThanDays>
              <KeepLatestVersionPerDayForDays></KeepLatestVersionPerDayForDays>
            </HistoryCleanup>
            <Folder>Pages</Folder>
            <Compositions>
              <Composition Key="{SeoKey}">seoMixin</Composition>
            </Compositions>
            <DefaultTemplate>Home</DefaultTemplate>
            <AllowedTemplates>
              <Template Key="{Guid.NewGuid()}">Home</Template>
            </AllowedTemplates>
          </Info>
          <Structure>
            <ContentType Key="{NewsKey}" SortOrder="0">newsItem</ContentType>
          </Structure>
          <GenericProperties>
        {Property("heading", "Heading", TextstringKey, "content", 0, "Culture", mandatory: true, mandatoryMessage: "Required")}
        {Property("intro", "Intro text", PickerKey, "hero/heroText", 1, validation: "^.{0,200}$", labelOnTop: true, key: IntroPropertyKey)}
        {Property("legacyNote", "Legacy note", TextstringKey, tab: null, 2)}
        {Property("noIndex", "No index", TextstringKey, "meta", 0)}
          </GenericProperties>
          <Tabs>
        {Tab("content", "Content", "Tab", 0)}
        {Tab("hero", "Hero", "Tab", 5)}
        {Tab("hero/heroText", "Hero Text", "Group", 0)}
        {Tab("meta", "Meta", "Group", 3)}
          </Tabs>
        </ContentType>
        """;

    private static readonly string SeoMixinConfig = $"""
        <?xml version="1.0" encoding="utf-8"?>
        <ContentType Key="{SeoKey}" Alias="seoMixin" Level="1">
          <Info>
            <Name>SEO</Name>
            <Icon>icon-search</Icon>
            <AllowAtRoot>False</AllowAtRoot>
            <ListView>00000000-0000-0000-0000-000000000000</ListView>
            <Variations>Culture</Variations>
            <IsElement>true</IsElement>
            <Folder>Compositions</Folder>
            <Compositions />
            <AllowedTemplates />
          </Info>
          <Structure />
          <GenericProperties>
        {Property("metaTitle", "Meta Title", TextstringKey, "sEO", 0, "Culture")}
          </GenericProperties>
          <Tabs>
        {Tab("sEO", "SEO", "Tab", 0)}
          </Tabs>
        </ContentType>
        """;

    private static readonly string NewsItemConfig = $"""
        <?xml version="1.0" encoding="utf-8"?>
        <ContentType Key="{NewsKey}" Alias="newsItem" Level="1">
          <Info>
            <Name>News Item</Name>
            <Icon>icon-newspaper</Icon>
            <AllowAtRoot>False</AllowAtRoot>
            <ListView>00000000-0000-0000-0000-000000000000</ListView>
            <Variations>Nothing</Variations>
            <IsElement>false</IsElement>
            <Folder>Pages/News</Folder>
            <Compositions />
            <AllowedTemplates />
          </Info>
          <Structure />
          <GenericProperties>
        {Property("body", "Body", TextstringKey, "content", 0)}
          </GenericProperties>
          <Tabs>
        {Tab("content", "Content", "Tab", 0)}
          </Tabs>
        </ContentType>
        """;

    internal const string Header = """
        //------------------------------------------------------------------------------
        // <auto-generated>
        //   This code was generated by a tool.
        //
        //   Changes to this file will be lost if the code is regenerated.
        // </auto-generated>
        //------------------------------------------------------------------------------

        using System;
        using System.Linq.Expressions;
        using Umbraco.Cms.Core.Models.PublishedContent;
        using Umbraco.Cms.Core.PublishedCache;
        using Umbraco.Cms.Infrastructure.ModelsBuilder;
        using Umbraco.Cms.Core;
        using Umbraco.Extensions;


        """;

    private static readonly string HomeModel = (Header + """
        namespace Umbraco.Cms.Web.Common.PublishedModels
        {
        	/// <summary>Home Page</summary>
        	[PublishedModel("home")]
        	public partial class Home : PublishedContentModel, ISeoMixin
        	{
        		// helpers
        #pragma warning disable 0109 // new is redundant
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		public new const string ModelTypeAlias = "home";
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		public new const PublishedItemType ModelItemType = PublishedItemType.Content;
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[return: global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		public new static IPublishedContentType GetModelContentType(IPublishedContentTypeCache contentTypeCache)
        			=> PublishedModelUtility.GetModelContentType(contentTypeCache, ModelItemType, ModelTypeAlias);
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[return: global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		public static IPublishedPropertyType GetModelPropertyType<TValue>(IPublishedContentTypeCache contentTypeCache, Expression<Func<Home, TValue>> selector)
        			=> PublishedModelUtility.GetModelPropertyType(GetModelContentType(contentTypeCache), selector);
        #pragma warning restore 0109

        		private IPublishedValueFallback _publishedValueFallback;

        		// ctor
        		public Home(IPublishedContent content, IPublishedValueFallback publishedValueFallback)
        			: base(content, publishedValueFallback)
        		{
        			_publishedValueFallback = publishedValueFallback;
        		}

        		// properties

        		///<summary>
        		/// Heading
        		///</summary>
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("heading")]
        		public virtual string Heading => this.Value<string>(_publishedValueFallback, "heading");

        		///<summary>
        		/// Intro text: Shown under the heading
        		///</summary>
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("intro")]
        		public virtual string Intro => this.Value<string>(_publishedValueFallback, "intro");

        		///<summary>
        		/// Legacy note
        		///</summary>
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("legacyNote")]
        		public virtual string LegacyNote => this.Value<string>(_publishedValueFallback, "legacyNote");

        		///<summary>
        		/// Meta Title
        		///</summary>
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("metaTitle")]
        		public virtual string MetaTitle => global::Umbraco.Cms.Web.Common.PublishedModels.SeoMixin.GetMetaTitle(this, _publishedValueFallback);

        		///<summary>
        		/// No index
        		///</summary>
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("noIndex")]
        		public virtual string NoIndex => this.Value<string>(_publishedValueFallback, "noIndex");
        	}
        }

        """).ReplaceLineEndings("\n");

    private static readonly string SeoMixinModel = (Header + """
        namespace Umbraco.Cms.Web.Common.PublishedModels
        {
        	// Mixin Content Type with alias "seoMixin"
        	public partial interface ISeoMixin : IPublishedElement
        	{
        		/// <summary>Meta Title</summary>
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		string MetaTitle { get; }
        	}

        	/// <summary>SEO Mixin</summary>
        	[PublishedModel("seoMixin")]
        	public partial class SeoMixin : PublishedElementModel, ISeoMixin
        	{
        		// helpers
        #pragma warning disable 0109 // new is redundant
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		public new const string ModelTypeAlias = "seoMixin";
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		public new const PublishedItemType ModelItemType = PublishedItemType.Content;
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[return: global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		public new static IPublishedContentType GetModelContentType(IPublishedContentTypeCache contentTypeCache)
        			=> PublishedModelUtility.GetModelContentType(contentTypeCache, ModelItemType, ModelTypeAlias);
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[return: global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		public static IPublishedPropertyType GetModelPropertyType<TValue>(IPublishedContentTypeCache contentTypeCache, Expression<Func<SeoMixin, TValue>> selector)
        			=> PublishedModelUtility.GetModelPropertyType(GetModelContentType(contentTypeCache), selector);
        #pragma warning restore 0109

        		private IPublishedValueFallback _publishedValueFallback;

        		// ctor
        		public SeoMixin(IPublishedElement content, IPublishedValueFallback publishedValueFallback)
        			: base(content, publishedValueFallback)
        		{
        			_publishedValueFallback = publishedValueFallback;
        		}

        		// properties

        		///<summary>
        		/// Meta Title
        		///</summary>
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("metaTitle")]
        		public virtual string MetaTitle => GetMetaTitle(this, _publishedValueFallback);

        		/// <summary>Static getter for Meta Title</summary>
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[return: global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		public static string GetMetaTitle(ISeoMixin that, IPublishedValueFallback publishedValueFallback) => that.Value<string>(publishedValueFallback, "metaTitle");
        	}
        }

        """).ReplaceLineEndings("\n");

    private static readonly string NewsItemModel = (Header + """
        namespace Umbraco.Cms.Web.Common.PublishedModels
        {
        	[PublishedModel("newsItem")]
        	public partial class NewsItem : PublishedContentModel
        	{
        		private IPublishedValueFallback _publishedValueFallback;

        		public NewsItem(IPublishedContent content, IPublishedValueFallback publishedValueFallback)
        			: base(content, publishedValueFallback)
        		{
        			_publishedValueFallback = publishedValueFallback;
        		}

        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("body")]
        		public virtual string Body => this.Value<string>(_publishedValueFallback, "body");
        	}
        }

        """).ReplaceLineEndings("\n");

    private static readonly string ImageModel = (Header + """
        namespace Umbraco.Cms.Web.Common.PublishedModels
        {
        	/// <summary>Image</summary>
        	[PublishedModel("Image")]
        	public partial class Image : PublishedContentModel
        	{
        		// helpers
        #pragma warning disable 0109 // new is redundant
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		public new const string ModelTypeAlias = "Image";
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		public new const PublishedItemType ModelItemType = PublishedItemType.Media;
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[return: global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		public new static IPublishedContentType GetModelContentType(IPublishedContentTypeCache contentTypeCache)
        			=> PublishedModelUtility.GetModelContentType(contentTypeCache, ModelItemType, ModelTypeAlias);
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[return: global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		public static IPublishedPropertyType GetModelPropertyType<TValue>(IPublishedContentTypeCache contentTypeCache, Expression<Func<Image, TValue>> selector)
        			=> PublishedModelUtility.GetModelPropertyType(GetModelContentType(contentTypeCache), selector);
        #pragma warning restore 0109

        		private IPublishedValueFallback _publishedValueFallback;

        		// ctor
        		public Image(IPublishedContent content, IPublishedValueFallback publishedValueFallback)
        			: base(content, publishedValueFallback)
        		{
        			_publishedValueFallback = publishedValueFallback;
        		}

        		// properties

        		///<summary>
        		/// Size: in bytes
        		///</summary>
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[ImplementPropertyType("umbracoBytes")]
        		public virtual long UmbracoBytes => this.Value<long>(_publishedValueFallback, "umbracoBytes");

        		///<summary>
        		/// Image
        		///</summary>
        		[global::System.CodeDom.Compiler.GeneratedCodeAttribute("Umbraco.ModelsBuilder.Embedded", "17.8.1+89c87c2")]
        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("umbracoFile")]
        		public virtual global::Umbraco.Cms.Core.PropertyEditors.ValueConverters.ImageCropperValue UmbracoFile => this.Value<global::Umbraco.Cms.Core.PropertyEditors.ValueConverters.ImageCropperValue>(_publishedValueFallback, "umbracoFile");
        	}
        }

        """).ReplaceLineEndings("\n");

    // ImageModel after the importer: no ModelsBuilder tooling output, no uCodeFirst attributes (no uSync content type).
    private static readonly string ExpectedImage = """
        // Imported by uCodeFirst.Importer from ModelsBuilder output (Image.generated.cs).
        // No uSync content type behind it (media/member type), so it has no uCodeFirst attributes. Edit it by hand.

        using Umbraco.Cms.Core.Models.PublishedContent;
        using Umbraco.Cms.Infrastructure.ModelsBuilder;
        using Umbraco.Extensions;
        using Umbraco.Cms.Core.PropertyEditors.ValueConverters;

        namespace Umbraco.Cms.Web.Common.PublishedModels
        {
        	[PublishedModel("Image")]
        	public class Image : PublishedContentModel
        	{
        		public const string ModelTypeAlias = "Image";

        		private IPublishedValueFallback _publishedValueFallback;

        		public Image(IPublishedContent content, IPublishedValueFallback publishedValueFallback)
        			: base(content, publishedValueFallback)
        		{
        			_publishedValueFallback = publishedValueFallback;
        		}

        		[ImplementPropertyType("umbracoBytes")]
        		public long UmbracoBytes => this.Value<long>(_publishedValueFallback, "umbracoBytes");

        		[ImplementPropertyType("umbracoFile")]
        		public ImageCropperValue? UmbracoFile => this.Value<ImageCropperValue>(_publishedValueFallback, "umbracoFile");
        	}
        }

        """.ReplaceLineEndings("\n");
}
