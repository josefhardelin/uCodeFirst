using uCodeFirst.Importer;
using uCodeFirst.Importer.Uda;

namespace uCodeFirst.Tests.Importer;

// Umbraco Deploy artifacts in the shape Deploy writes them (taken from a real umbraco/Deploy/Revision export):
// UDI references, folders as container artifacts, defaults left out, and a language keyed by a string UDI.
[TestFixture]
public class UdaReaderTests
{
    private const string HomeKey = "11111111000000000000000000000001";
    private const string SeoKey = "11111111000000000000000000000002";
    private const string NewsKey = "11111111000000000000000000000003";
    private const string TextstringKey = "22222222000000000000000000000001";
    private const string PagesFolderKey = "66666666000000000000000000000001";
    private const string NewsFolderKey = "66666666000000000000000000000002";
    private const string MasterTemplateKey = "55555555000000000000000000000001";
    private const string HomeTemplateKey = "55555555000000000000000000000002";
    private const string ButtonsKey = "33333333-0000-0000-0000-000000000002";

    private string _root = null!;
    private ImportSource _source = null!;

    private string Revision => Path.Combine(_root, "umbraco", "Deploy", "Revision");

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "ucodefirst-uda-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Revision);

        Write($"document-type-container__{PagesFolderKey}", $$"""
            { "Name": "Pages", "Alias": "", "Udi": "umb://document-type-container/{{PagesFolderKey}}", "__version": "13.4.5" }
            """);
        Write($"document-type-container__{NewsFolderKey}", $$"""
            { "Name": "News", "Alias": "", "Parent": "umb://document-type-container/{{PagesFolderKey}}", "Udi": "umb://document-type-container/{{NewsFolderKey}}", "__version": "13.4.5" }
            """);
        Write($"document-type__{HomeKey}", $$"""
            {
              "Name": "Home Page",
              "Alias": "home",
              "AllowedTemplates": [ "umb://template/{{HomeTemplateKey}}" ],
              "DefaultTemplate": "umb://template/{{HomeTemplateKey}}",
              "HistoryCleanup": { "PreventCleanup": true, "KeepAllVersionsNewerThanDays": 7 },
              "Icon": "icon-home color-blue",
              "Description": "",
              "Variations": "Culture",
              "Permissions": {
                "AllowedAtRoot": true,
                "AllowedChildContentTypes": [ "umb://document-type/{{NewsKey}}" ]
              },
              "Parent": "umb://document-type-container/{{PagesFolderKey}}",
              "CompositionContentTypes": [ "umb://document-type/{{SeoKey}}" ],
              "PropertyGroups": [
                {
                  "Key": "292b3f43-cb3e-4106-81d1-a63207be9880",
                  "Name": "Content",
                  "SortOrder": 1,
                  "Alias": "content",
                  "Type": "Tab",
                  "PropertyTypes": [
                    {
                      "Key": "80dd05ba-e0cb-444a-863c-836a2f30a610",
                      "Alias": "heading",
                      "DataType": "umb://data-type/{{TextstringKey}}",
                      "Description": "",
                      "Mandatory": true,
                      "MandatoryMessage": "Required",
                      "Name": "Heading",
                      "SortOrder": 4,
                      "Validation": "^.{0,200}$",
                      "ValidationMessage": "",
                      "Variations": 1,
                      "LabelOnTop": true
                    }
                  ]
                },
                { "Key": "4e461c15-2a16-4ed3-afac-7b45096a9a3c", "Name": "Meta", "Alias": "meta", "PropertyTypes": [] }
              ],
              "PropertyTypes": [
                { "Key": "4211cadd-cf1c-44ed-beff-5e556f902776", "Alias": "legacyNote", "DataType": "umb://data-type/{{TextstringKey}}", "Name": "Legacy note" }
              ],
              "Udi": "umb://document-type/{{HomeKey}}",
              "__version": "13.4.5"
            }
            """);
        Write($"document-type__{SeoKey}", $$"""
            {
              "Name": "SEO", "Alias": "seoMixin", "HistoryCleanup": {}, "Icon": "icon-search",
              "Permissions": { "AllowedChildContentTypes": [], "IsElementType": true },
              "CompositionContentTypes": [], "PropertyGroups": [], "PropertyTypes": [], "IsContainer": null,
              "Udi": "umb://document-type/{{SeoKey}}", "__version": "13.4.5"
            }
            """);
        Write($"document-type__{NewsKey}", $$"""
            {
              "Name": "News Item", "Alias": "newsItem", "HistoryCleanup": {}, "Icon": "icon-newspaper",
              "Permissions": { "AllowedChildContentTypes": [] }, "Parent": "umb://document-type-container/{{NewsFolderKey}}",
              "CompositionContentTypes": [], "PropertyGroups": [], "PropertyTypes": [], "IsContainer": true,
              "Udi": "umb://document-type/{{NewsKey}}", "__version": "13.4.5"
            }
            """);
        Write($"data-type__{TextstringKey}", $$"""
            { "Name": "Textstring", "Alias": "", "EditorAlias": "Umbraco.TextBox", "DatabaseType": "Nvarchar", "Configuration": { "maxChars": 50 }, "Udi": "umb://data-type/{{TextstringKey}}", "__version": "13.4.5" }
            """);
        Write($"template__{MasterTemplateKey}", $$"""
            { "Name": "Master", "Alias": "master", "File": "umb://template-file/master.cshtml", "Udi": "umb://template/{{MasterTemplateKey}}", "__version": "13.4.5" }
            """);
        Write($"template__{HomeTemplateKey}", $$"""
            { "Name": "Home", "Alias": "Home", "MasterTemplate": "umb://template/{{MasterTemplateKey}}", "Udi": "umb://template/{{HomeTemplateKey}}", "__version": "13.4.5" }
            """);
        Write("dictionary-item__33333333000000000000000000000002", """
            { "ItemKey": "Buttons", "Alias": "", "Name": "umb://dictionary-item/33333333000000000000000000000002", "Udi": "umb://dictionary-item/33333333000000000000000000000002", "__version": "13.4.5" }
            """);
        Write("dictionary-item__33333333000000000000000000000003", $$"""
            { "ItemKey": "Submit", "ParentId": "{{ButtonsKey}}", "Alias": "", "Udi": "umb://dictionary-item/33333333000000000000000000000003", "__version": "13.4.5" }
            """);
        Write("media-type__44444444000000000000000000000001", """
            { "Name": "Image", "Alias": "Image", "Udi": "umb://media-type/44444444000000000000000000000001", "__version": "13.4.5" }
            """);
        Write("language__en-US", """
            { "IsoCode": "en-US", "Udi": "umb://language/en-US", "__version": "13.4.5" }
            """);

        // Pointed at the site root on purpose: the reader finds umbraco/Deploy/Revision itself.
        _source = ImportSource.Read(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private void Write(string name, string json) => File.WriteAllText(Path.Combine(Revision, name + ".uda"), json);

    private static Guid Key(string key) => Guid.Parse(key);

    [Test]
    public void Read_ContentType_ResolvesReferencesFoldersAndSettings()
    {
        var home = _source.ContentTypes.Single(c => c.Alias == "home");

        Assert.Multiple(() =>
        {
            Assert.That(home.Key, Is.EqualTo(Key(HomeKey)));
            Assert.That(home.Name, Is.EqualTo("Home Page"));
            Assert.That(home.Icon, Is.EqualTo("icon-home color-blue"));
            Assert.That(home.Description, Is.Null, "Deploy writes \"\" for not set.");
            Assert.That(home.AllowAtRoot, Is.True);
            Assert.That(home.VariesByCulture, Is.True);
            Assert.That(home.IsElement, Is.False);
            Assert.That(home.PreventCleanup, Is.True);
            Assert.That(home.KeepAllVersionsNewerThanDays, Is.EqualTo(7));
            Assert.That(home.KeepLatestVersionPerDayForDays, Is.Null);
            Assert.That(home.Folder, Is.EqualTo("Pages"));
            Assert.That(home.Compositions.Single(), Is.EqualTo(new uCodeFirst.Importer.USync.USyncReference(Key(SeoKey), "seoMixin")));
            Assert.That(home.AllowedChildren.Single().Alias, Is.EqualTo("newsItem"));
            Assert.That(home.DefaultTemplate, Is.EqualTo("Home"));
            Assert.That(home.AllowedTemplates, Is.EqualTo(new[] { "Home" }));
        });

        var news = _source.ContentTypes.Single(c => c.Alias == "newsItem");
        Assert.That(news.Folder, Is.EqualTo("Pages/News"), "Nested containers are walked up to the root.");
        Assert.That(_source.ContentTypes.Single(c => c.Alias == "seoMixin").IsElement, Is.True);
    }

    [Test]
    public void Read_Properties_MapGroupsAndUngroupedProperties()
    {
        var home = _source.ContentTypes.Single(c => c.Alias == "home");
        var heading = home.Properties.Single(p => p.Alias == "heading");
        var legacy = home.Properties.Single(p => p.Alias == "legacyNote");

        Assert.Multiple(() =>
        {
            Assert.That(heading.Key, Is.EqualTo(Guid.Parse("80dd05ba-e0cb-444a-863c-836a2f30a610")));
            Assert.That(heading.DataTypeKey, Is.EqualTo(Key(TextstringKey)));
            Assert.That(heading.EditorAlias, Is.EqualTo("Umbraco.TextBox"), "Looked up from the data type artifact.");
            Assert.That(heading.Mandatory, Is.True);
            Assert.That(heading.MandatoryMessage, Is.EqualTo("Required"));
            Assert.That(heading.ValidationRegex, Is.EqualTo("^.{0,200}$"));
            Assert.That(heading.ValidationRegexMessage, Is.Null);
            Assert.That(heading.SortOrder, Is.EqualTo(4));
            Assert.That(heading.ContainerAlias, Is.EqualTo("content"));
            Assert.That(heading.VariesByCulture, Is.True, "Variations written as a number (1 = Culture).");
            Assert.That(heading.LabelOnTop, Is.True);

            Assert.That(legacy.ContainerAlias, Is.Null);
            Assert.That(legacy.SortOrder, Is.Zero, "Left out by Deploy when 0.");
            Assert.That(legacy.Mandatory, Is.False);

            Assert.That(home.Containers.Select(c => (c.Alias, c.IsTab, c.SortOrder)),
                Is.EqualTo(new[] { ("content", true, 1), ("meta", false, 0) }));
        });
    }

    [Test]
    public void Read_DataTypesTemplatesDictionaryAndOtherTypes()
    {
        var textstring = _source.DataTypes.Single();
        Assert.Multiple(() =>
        {
            Assert.That(textstring.Key, Is.EqualTo(Key(TextstringKey)));
            Assert.That(textstring.Name, Is.EqualTo("Textstring"));
            Assert.That(textstring.EditorUiAlias, Is.Null);
            Assert.That(textstring.ConfigJson, Does.Contain("\"maxChars\": 50"));

            Assert.That(_source.Templates.Select(t => (t.Alias, t.ParentAlias)),
                Is.EquivalentTo(new[] { ("master", (string?)null), ("Home", "master") }));

            Assert.That(_source.DictionaryItems.Select(d => (d.ItemKey, d.ParentItemKey)),
                Is.EquivalentTo(new[] { ("Buttons", (string?)null), ("Submit", "Buttons") }));
            Assert.That(_source.DictionaryItems.Single(d => d.ItemKey == "Buttons").Key, Is.EqualTo(Guid.Parse(ButtonsKey)));

            Assert.That(_source.MediaTypeAliases, Is.EquivalentTo(new[] { "Image" }));
            Assert.That(_source.MemberTypeAliases, Is.Empty);
        });
    }

    [Test]
    public void Read_WarnsAboutOlderDeployVersionsAndListViews()
    {
        Assert.That(_source.Warnings, Has.Some.Contains("Umbraco Deploy 13.4.5, not 17"));
        Assert.That(_source.Warnings, Has.Some.StartsWith("newsItem: is a list view"));
        Assert.That(_source.Warnings, Has.None.StartsWith("seoMixin"), "IsContainer: null isn't a list view.");
    }

    [Test]
    public void FindRevisionFolder_AcceptsTheRevisionFolderOrAnyParentUpToTheSite()
    {
        Assert.Multiple(() =>
        {
            Assert.That(UdaReader.FindRevisionFolder(Revision), Is.EqualTo(Revision));
            Assert.That(UdaReader.FindRevisionFolder(Path.Combine(_root, "umbraco", "Deploy")), Is.EqualTo(Path.Combine(_root, "umbraco", "Deploy", "Revision")));
            Assert.That(UdaReader.FindRevisionFolder(Path.Combine(_root, "umbraco")), Is.EqualTo(Path.Combine(_root, "umbraco", "Deploy", "Revision")));
            Assert.That(UdaReader.FindRevisionFolder(Path.GetTempPath() + Guid.NewGuid().ToString("N")), Is.Null);
        });
    }

    [Test]
    public void Read_FolderWithNeitherExport_Throws()
    {
        var empty = Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName;
        Assert.That(() => ImportSource.Read(empty), Throws.TypeOf<DirectoryNotFoundException>().With.Message.Contains("neither a uSync export"));
    }
}
