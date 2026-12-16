using uCodeFirst.DataTypes.Bases;
using uCodeFirst.Importer;
using uCodeFirst.Importer.Verification;
using static uCodeFirst.Tests.Importer.ImporterTests;

namespace uCodeFirst.Tests.Importer;

// Block List/Grid data types in the shapes a real v17 site has them: blocks created before v14 store every setting
// with explicit defaults, blocks created since store only what was touched, plus groups, areas and allowances. The
// importer should type every one the typed base can reproduce exactly, and say what stops it for the rest.
[TestFixture]
public class BlockImportTests
{
    private const string PageKey = "71000000-0000-0000-0000-000000000001";
    private const string HeroKey = "71000000-0000-0000-0000-000000000002";
    private const string TextKey = "71000000-0000-0000-0000-000000000003";
    private const string QuoteKey = "71000000-0000-0000-0000-000000000004";
    private const string OrphanKey = "71000000-0000-0000-0000-000000000005";

    private const string TextstringKey = "72000000-0000-0000-0000-000000000001";
    private const string GridKey = "72000000-0000-0000-0000-000000000002";
    private const string ListKey = "72000000-0000-0000-0000-000000000003";
    private const string UntypedKey = "72000000-0000-0000-0000-000000000004";

    private const string LayoutGroupKey = "73000000-0000-0000-0000-000000000001";
    private const string ContentGroupKey = "73000000-0000-0000-0000-000000000002";
    private const string AreaKey = "73000000-0000-0000-0000-000000000003";

    private string _root = null!;
    private ImportResult _result = null!;

    private string Output => Path.Combine(_root, "out");

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "ucodefirst-blocks-" + Guid.NewGuid().ToString("N"));
        var contentTypes = Directory.CreateDirectory(Path.Combine(_root, "uSync", "v17", "ContentTypes")).FullName;
        var dataTypes = Directory.CreateDirectory(Path.Combine(_root, "uSync", "v17", "DataTypes")).FullName;
        var models = Directory.CreateDirectory(Path.Combine(_root, "models")).FullName;

        File.WriteAllText(Path.Combine(contentTypes, "landingpage.config"), ContentTypeConfig(PageKey, "landingPage", "Landing Page", isElement: false,
            Property("grid", "Grid", GridKey, "content", 0),
            Property("list", "List", ListKey, "content", 1),
            Property("legacy", "Legacy", UntypedKey, "content", 2)));
        File.WriteAllText(Path.Combine(contentTypes, "heroblock.config"), ContentTypeConfig(HeroKey, "heroBlock", "Hero Block", isElement: true,
            Property("title", "Title", TextstringKey, "content", 0)));
        File.WriteAllText(Path.Combine(contentTypes, "textblock.config"), ContentTypeConfig(TextKey, "textBlock", "Text Block", isElement: true,
            Property("text", "Text", TextstringKey, "content", 0)));
        File.WriteAllText(Path.Combine(contentTypes, "quoteblock.config"), ContentTypeConfig(QuoteKey, "quoteBlock", "Quote Block", isElement: true,
            Property("quote", "Quote", TextstringKey, "content", 0)));
        File.WriteAllText(Path.Combine(contentTypes, "orphanblock.config"), ContentTypeConfig(OrphanKey, "orphanBlock", "Orphan Block", isElement: true));

        File.WriteAllText(Path.Combine(dataTypes, "textstring.config"), DataTypeConfig(TextstringKey, "Textstring", "Umbraco.TextBox", "Umb.PropertyEditorUi.TextBox", "{}"));
        File.WriteAllText(Path.Combine(dataTypes, "grid.config"), DataTypeConfig(GridKey, "Landing Page - Block Grid", "Umbraco.BlockGrid", "Umb.PropertyEditorUi.BlockGrid", GridConfig));
        File.WriteAllText(Path.Combine(dataTypes, "list.config"), DataTypeConfig(ListKey, "Landing Page - Block List", "Umbraco.BlockList", "Umb.PropertyEditorUi.BlockList", ListConfig));
        File.WriteAllText(Path.Combine(dataTypes, "untyped.config"), DataTypeConfig(UntypedKey, "Legacy Grid", "Umbraco.BlockGrid", "Umb.PropertyEditorUi.BlockGrid", UntypedConfig));

        File.WriteAllText(Path.Combine(models, "LandingPage.generated.cs"), LandingPageModel);
        File.WriteAllText(Path.Combine(models, "HeroBlock.generated.cs"), ElementModel("HeroBlock", "heroBlock", "Title", "title"));
        File.WriteAllText(Path.Combine(models, "TextBlock.generated.cs"), ElementModel("TextBlock", "textBlock", "Text", "text"));
        File.WriteAllText(Path.Combine(models, "QuoteBlock.generated.cs"), ElementModel("QuoteBlock", "quoteBlock", "Quote", "quote"));

        _result = uCodeFirst.Importer.Importer.Run(new ImportOptions(Path.Combine(_root, "uSync"), models, Output, BaseNamespace: "Site.CodeFirst"));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Read(string relativePath) => File.ReadAllText(Path.Combine(Output, relativePath));

    [Test]
    public void Run_BlockEditorsTheTypedBaseCanExpress_AreTyped()
    {
        var grid = _result.DataTypes.Single(d => d.Source.Key == Guid.Parse(GridKey));
        var list = _result.DataTypes.Single(d => d.Source.Key == Guid.Parse(ListKey));

        Assert.Multiple(() =>
        {
            Assert.That(grid.TypedBase, Is.EqualTo(typeof(BlockGridDataType)));
            Assert.That(grid.Gaps, Is.Empty);
            Assert.That(list.TypedBase, Is.EqualTo(typeof(BlockListDataType)));
            Assert.That(list.Gaps, Is.Empty);
        });
    }

    [Test]
    public void Run_TypedBlockGrid_ReferencesModelsAndGroups()
    {
        Assert.That(Read("DataTypes/LandingPageBlockGridDataType.cs"), Is.EqualTo(ExpectedGrid));
    }

    [Test]
    public void Run_TypedBlockList_WritesEverySettingUSyncHas()
    {
        Assert.That(Read("DataTypes/LandingPageBlockListDataType.cs"), Is.EqualTo(ExpectedList));
    }

    [Test]
    public void Run_BlockEditorTheTypedBaseCantExpress_StaysPassThrough_AndSaysWhy()
    {
        var untyped = _result.DataTypes.Single(d => d.Source.Key == Guid.Parse(UntypedKey));
        var expectedGaps = new[]
        {
            "blocks[0].hideContentEditor: no typed setting for it",
            "blocks[0].editorSize: 'Medium' isn't one of the sizes the typed base writes (small, medium, large, full)",
            $"blocks[1].contentElementTypeKey: element type {OrphanKey} isn't an imported element type with a model",
        };

        Assert.Multiple(() =>
        {
            Assert.That(untyped.TypedBase, Is.Null);
            Assert.That(untyped.Gaps, Is.EquivalentTo(expectedGaps));
            Assert.That(Read("DataTypes/LegacyGridDataType.cs"), Does.Contain("// Raw configuration, not a typed BlockGridDataType: the typed base can't express all of it yet —\n"
                + string.Concat(expectedGaps.Select(g => $"//   {g}\n"))));
            Assert.That(Read("DataTypes/LegacyGridDataType.cs"), Does.Contain(": PassThroughDataType"));
        });
    }

    [Test]
    public void Run_Output_CompilesScansAndMatchesUSync()
    {
        var verification = RoundTripVerifier.Verify(
            Output,
            _result.USyncContentTypes.Where(c => !_result.ContentTypesWithoutModel.Contains(c.Alias)).ToList(),
            _result.USyncDataTypes);

        Assert.That(verification.Findings, Is.Empty, () => string.Join("\n", verification.Findings));
        Assert.That(verification.DataTypes, Is.EqualTo(4));
    }

    // ---- Fixtures ---------------------------------------------------------------------------------------------

    private static string ContentTypeConfig(string key, string alias, string name, bool isElement, params string[] properties) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <ContentType Key="{key}" Alias="{alias}" Level="1">
          <Info>
            <Name>{name}</Name>
            <Icon>icon-document</Icon>
            <AllowAtRoot>{(isElement ? "False" : "True")}</AllowAtRoot>
            <ListView>00000000-0000-0000-0000-000000000000</ListView>
            <Variations>Nothing</Variations>
            <IsElement>{isElement.ToString().ToLowerInvariant()}</IsElement>
            <Compositions />
            <AllowedTemplates />
          </Info>
          <Structure />
          <GenericProperties>
        {string.Join("\n", properties)}
          </GenericProperties>
          <Tabs>
        {(properties.Length > 0 ? Tab("content", "Content", "Tab", 0) : "")}
          </Tabs>
        </ContentType>
        """;

    // A block stored with every setting (created before v14), one with areas and allowances, and one created in v17
    // (only what was touched — no "areas").
    private const string GridConfig = $$"""
        {
          "blockGroups": [
            { "key": "{{LayoutGroupKey}}", "name": "Layout" },
            { "name": "Content", "key": "{{ContentGroupKey}}" }
          ],
          "blocks": [
            {
              "columnSpanOptions": [],
              "rowMinSpan": 1,
              "rowMaxSpan": 1,
              "allowAtRoot": true,
              "allowInAreas": true,
              "areas": [],
              "thumbnail": "~/img/hero.png",
              "contentElementTypeKey": "{{HeroKey}}",
              "label": "{umbValue: title }",
              "editorSize": "medium",
              "inlineEditing": false,
              "forceHideContentEditorInOverlay": false,
              "groupKey": "{{ContentGroupKey}}"
            },
            {
              "contentElementTypeKey": "{{TextKey}}",
              "allowAtRoot": true,
              "allowInAreas": false,
              "areas": [
                {
                  "key": "{{AreaKey}}",
                  "alias": "col1",
                  "columnSpan": 6,
                  "rowSpan": 1,
                  "minAllowed": 0,
                  "specifiedAllowance": [
                    { "minAllowed": 0, "elementTypeKey": "{{HeroKey}}" },
                    { "groupKey": "{{ContentGroupKey}}", "maxAllowed": 2 }
                  ]
                }
              ],
              "areaGridColumns": 12,
              "columnSpanOptions": [ { "columnSpan": 6 }, { "columnSpan": 12 } ],
              "groupKey": "{{LayoutGroupKey}}"
            },
            {
              "contentElementTypeKey": "{{QuoteKey}}",
              "allowAtRoot": true,
              "allowInAreas": true,
              "groupKey": "{{ContentGroupKey}}"
            }
          ],
          "gridColumns": 12,
          "createLabel": "Add Block",
          "useLiveEditing": false,
          "validationLimit": {}
        }
        """;

    private const string ListConfig = $$"""
        {
          "blocks": [
            { "contentElementTypeKey": "{{HeroKey}}", "label": "", "editorSize": "large", "forceHideContentEditorInOverlay": false },
            { "contentElementTypeKey": "{{TextKey}}" }
          ],
          "useInlineEditingAsDefault": true,
          "useLiveEditing": false,
          "useSingleBlockMode": false,
          "validationLimit": { "min": 1 }
        }
        """;

    // A key the typed base has no setting for, a value its setting can't hold and an element type with no model.
    private const string UntypedConfig = $$"""
        {
          "blocks": [
            { "contentElementTypeKey": "{{HeroKey}}", "allowAtRoot": true, "allowInAreas": true, "hideContentEditor": true, "editorSize": "Medium" },
            { "contentElementTypeKey": "{{OrphanKey}}", "allowAtRoot": true, "allowInAreas": true }
          ]
        }
        """;

    private static readonly string LandingPageModel = (Header + """
        namespace Umbraco.Cms.Web.Common.PublishedModels
        {
        	[PublishedModel("landingPage")]
        	public partial class LandingPage : PublishedContentModel
        	{
        		private IPublishedValueFallback _publishedValueFallback;

        		public LandingPage(IPublishedContent content, IPublishedValueFallback publishedValueFallback)
        			: base(content, publishedValueFallback)
        		{
        			_publishedValueFallback = publishedValueFallback;
        		}

        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("grid")]
        		public virtual global::Umbraco.Cms.Core.Models.Blocks.BlockGridModel Grid => this.Value<global::Umbraco.Cms.Core.Models.Blocks.BlockGridModel>(_publishedValueFallback, "grid");

        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("list")]
        		public virtual global::Umbraco.Cms.Core.Models.Blocks.BlockListModel List => this.Value<global::Umbraco.Cms.Core.Models.Blocks.BlockListModel>(_publishedValueFallback, "list");

        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("legacy")]
        		public virtual global::Umbraco.Cms.Core.Models.Blocks.BlockGridModel Legacy => this.Value<global::Umbraco.Cms.Core.Models.Blocks.BlockGridModel>(_publishedValueFallback, "legacy");
        	}
        }

        """).ReplaceLineEndings("\n");

    private static string ElementModel(string className, string alias, string propertyName, string propertyAlias) => (Header + $$"""
        namespace Umbraco.Cms.Web.Common.PublishedModels
        {
        	[PublishedModel("{{alias}}")]
        	public partial class {{className}} : PublishedElementModel
        	{
        		private IPublishedValueFallback _publishedValueFallback;

        		public {{className}}(IPublishedElement content, IPublishedValueFallback publishedValueFallback)
        			: base(content, publishedValueFallback)
        		{
        			_publishedValueFallback = publishedValueFallback;
        		}

        		[global::System.Diagnostics.CodeAnalysis.MaybeNull]
        		[ImplementPropertyType("{{propertyAlias}}")]
        		public virtual string {{propertyName}} => this.Value<string>(_publishedValueFallback, "{{propertyAlias}}");
        	}
        }

        """).ReplaceLineEndings("\n");

    private static readonly string ExpectedGrid = """"
        // Imported by uCodeFirst.Importer from grid.config
        // This file is now the data type's source of truth. Re-running the importer overwrites it.
        #nullable enable
        using uCodeFirst.Attributes;
        using Site.CodeFirst.Models;
        using uCodeFirst.DataTypes;
        using uCodeFirst.DataTypes.Bases;

        namespace Site.CodeFirst.DataTypes;

        [DataType("Landing Page - Block Grid", Guid = "72000000-0000-0000-0000-000000000002")]
        public sealed class LandingPageBlockGridDataType : BlockGridDataType
        {
            private static readonly BlockGroup LayoutGroup = new() { Name = "Layout", Key = "73000000-0000-0000-0000-000000000001" };
            private static readonly BlockGroup ContentGroup = new() { Name = "Content", Key = "73000000-0000-0000-0000-000000000002" };

            public override BlockGroup[]? BlockGroups => [LayoutGroup, ContentGroup];

            public override BlockDefinition[] Blocks =>
            [
                new()
                {
                    ContentType = typeof(HeroBlock),
                    Label = "{umbValue: title }",
                    OverlayEditorSize = OverlaySize.Medium,
                    Thumbnail = "~/img/hero.png",
                    HideContentEditor = false,
                    Group = ContentGroup,
                    AllowInAreas = true,
                    ColumnSpanOptions = [],
                    RowMinSpan = 1,
                    RowMaxSpan = 1,
                    InlineEditing = false,
                },
                new()
                {
                    ContentType = typeof(TextBlock),
                    Group = LayoutGroup,
                    ColumnSpanOptions = [6, 12],
                    AreaGridColumns = 12,
                    Areas =
                    [
                        new()
                        {
                            Key = "73000000-0000-0000-0000-000000000003",
                            Alias = "col1",
                            ColumnSpan = 6,
                            RowSpan = 1,
                            MinAllowed = 0,
                            SpecifiedAllowance =
                            [
                                new() { ContentType = typeof(HeroBlock), MinAllowed = 0 },
                                new() { Group = ContentGroup, MaxAllowed = 2 },
                            ],
                        },
                    ],
                },
                new()
                {
                    ContentType = typeof(QuoteBlock),
                    Group = ContentGroup,
                    AllowInAreas = true,
                    Areas = null,
                },
            ];

            public override int? GridColumns => 12;
            public override BlockAmount? Amount => new();
            public override bool? LiveEditingMode => false;
            public override string? CreateLabel => "Add Block";
        }

        """".ReplaceLineEndings("\n");

    private static readonly string ExpectedList = """"
        // Imported by uCodeFirst.Importer from list.config
        // This file is now the data type's source of truth. Re-running the importer overwrites it.
        #nullable enable
        using uCodeFirst.Attributes;
        using Site.CodeFirst.Models;
        using uCodeFirst.DataTypes;
        using uCodeFirst.DataTypes.Bases;

        namespace Site.CodeFirst.DataTypes;

        [DataType("Landing Page - Block List", Guid = "72000000-0000-0000-0000-000000000003")]
        public sealed class LandingPageBlockListDataType : BlockListDataType
        {
            public override BlockDefinition[] Blocks =>
            [
                new()
                {
                    ContentType = typeof(HeroBlock),
                    Label = "",
                    OverlayEditorSize = OverlaySize.Large,
                    HideContentEditor = false,
                },
                new() { ContentType = typeof(TextBlock) },
            ];

            public override BlockAmount? Amount => new() { Min = 1 };
            public override bool? LiveEditingMode => false;
            public override bool? InlineEditingMode => true;
            public override bool? UseSingleBlockMode => false;
        }

        """".ReplaceLineEndings("\n");
}
