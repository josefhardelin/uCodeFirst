using System.Text.Json.Nodes;
using uCodeFirst.Attributes;
using uCodeFirst.DataTypes;
using uCodeFirst.DataTypes.Bases;
using Umbraco.Cms.Core.Serialization;
using Umbraco.Cms.Infrastructure.Serialization;

namespace uCodeFirst.Tests.DataTypes;

// What each typed block setting writes, compared as JSON the way sync compares a data type with the database.
[TestFixture]
public class BlockDataTypeTests
{
    private const string HeroKey = "40000000-0000-0000-0000-000000000001";
    private const string TextKey = "40000000-0000-0000-0000-000000000002";
    private const string SettingsKey = "40000000-0000-0000-0000-000000000003";

    [ElementType(Name: "Hero", Guid = HeroKey)]
    private sealed class HeroFixture { }

    [ElementType(Name: "Text", Guid = TextKey)]
    private sealed class TextFixture { }

    [ElementType(Name: "Block Settings", Guid = SettingsKey)]
    private sealed class SettingsFixture { }

    private static readonly IConfigurationEditorJsonSerializer Serializer =
        new SystemTextConfigurationEditorJsonSerializer(new DefaultJsonSerializerEncoderFactory());

    private static void AssertConfiguration(DataTypeBase dataType, string expectedJson)
    {
        var actual = JsonNode.Parse(Serializer.Serialize(dataType.BuildRecipe(Guid.NewGuid(), "Blocks").ConfigData));
        var expected = JsonNode.Parse(expectedJson);
        Assert.That(JsonNode.DeepEquals(actual, expected), Is.True, () => $"Expected {expected!.ToJsonString()}\n but was {actual!.ToJsonString()}");
    }

    private sealed class MinimalList : BlockListDataType
    {
        public override BlockDefinition[] Blocks => [new() { ContentType = typeof(HeroFixture) }];
    }

    [Test]
    public void BlockList_LeavesUnsetSettingsOut()
    {
        AssertConfiguration(new MinimalList(), $$"""{ "blocks": [ { "contentElementTypeKey": "{{HeroKey}}" } ] }""");
    }

    private sealed class ConfiguredList : BlockListDataType
    {
        public override BlockDefinition[] Blocks =>
        [
            new()
            {
                ContentType = typeof(HeroFixture),
                SettingsType = typeof(SettingsFixture),
                Label = "{umbValue: title}",
                OverlayEditorSize = OverlaySize.Medium,
                HideContentEditor = false,
                Thumbnail = "/img/hero.png",
                // Grid-only: a Block List never writes them.
                AllowInAreas = true,
                RowMinSpan = 2,
            }
        ];

        public override BlockAmount? Amount => new() { Min = 1 };
        public override bool? LiveEditingMode => false;
        public override bool? InlineEditingMode => true;
        public override bool? UseSingleBlockMode => false;
        public override string? EditorWidth => "800px";
        public override OverlaySize? CreateModalSize => OverlaySize.Large;
    }

    [Test]
    public void BlockList_WritesEverySetSetting_UnderUmbracosKeys_ExplicitDefaultsIncluded()
    {
        AssertConfiguration(new ConfiguredList(), $$"""
            {
              "blocks": [
                {
                  "contentElementTypeKey": "{{HeroKey}}",
                  "settingsElementTypeKey": "{{SettingsKey}}",
                  "label": "{umbValue: title}",
                  "editorSize": "medium",
                  "forceHideContentEditorInOverlay": false,
                  "thumbnail": "/img/hero.png"
                }
              ],
              "validationLimit": { "min": 1 },
              "useLiveEditing": false,
              "useInlineEditingAsDefault": true,
              "useSingleBlockMode": false,
              "maxPropertyWidth": "800px",
              "createModalSize": "large"
            }
            """);
    }

    private sealed class EmptyAmountList : BlockListDataType
    {
        public override BlockAmount? Amount => new();
    }

    [Test]
    public void BlockList_EmptyAmount_IsWrittenAsAnEmptyRange()
    {
        AssertConfiguration(new EmptyAmountList(), """{ "blocks": [], "validationLimit": {} }""");
    }

    private sealed class MinimalGrid : BlockGridDataType
    {
        public override BlockDefinition[] Blocks => [new() { ContentType = typeof(HeroFixture) }];
    }

    [Test]
    public void BlockGrid_WritesAllowAtRootAllowInAreasAndAreas_ByDefault()
    {
        AssertConfiguration(new MinimalGrid(), $$"""
            { "blocks": [ { "contentElementTypeKey": "{{HeroKey}}", "allowAtRoot": true, "allowInAreas": false, "areas": [] } ] }
            """);
    }

    private sealed class GridWithoutDefaults : BlockGridDataType
    {
        public override BlockDefinition[] Blocks => [new() { ContentType = typeof(HeroFixture), AllowAtRoot = null, AllowInAreas = null, Areas = null }];
    }

    [Test]
    public void BlockGrid_NullDefaults_AreLeftOut()
    {
        AssertConfiguration(new GridWithoutDefaults(), $$"""{ "blocks": [ { "contentElementTypeKey": "{{HeroKey}}" } ] }""");
    }

    private static readonly BlockGroup Layout = new() { Name = "Layout", Key = "50000000-0000-0000-0000-000000000001" };
    private static readonly BlockGroup Content = new() { Name = "Content", Key = "50000000-0000-0000-0000-000000000002" };

    private sealed class ConfiguredGrid : BlockGridDataType
    {
        public override BlockGroup[]? BlockGroups => [Layout, Content];

        public override BlockDefinition[] Blocks =>
        [
            new()
            {
                ContentType = typeof(HeroFixture),
                Group = Layout,
                ColumnSpanOptions = [6, 12],
                RowMinSpan = 1,
                RowMaxSpan = 1,
                InlineEditing = false,
                AreaGridColumns = 12,
                Areas =
                [
                    new()
                    {
                        Key = "60000000-0000-0000-0000-000000000001",
                        Alias = "col1",
                        ColumnSpan = 6,
                        RowSpan = 1,
                        MinAllowed = 0,
                        CreateLabel = "Add",
                        SpecifiedAllowance = [new() { ContentType = typeof(TextFixture), MinAllowed = 0 }, new() { Group = Content, MaxAllowed = 2 }]
                    }
                ]
            },
            new() { ContentType = typeof(TextFixture), Group = Content, ColumnSpanOptions = [], AllowInAreas = true }
        ];

        public override int? GridColumns => 12;
        public override string? LayoutStylesheet => "/css/grid.css";
        public override BlockAmount? Amount => new();
        public override bool? LiveEditingMode => false;
        public override string? EditorWidth => "1200px";
        public override string? CreateLabel => "Add block";
        public override OverlaySize? CreateModalSize => OverlaySize.Full;
    }

    [Test]
    public void BlockGrid_WritesGroupsAreasAndAllowances()
    {
        AssertConfiguration(new ConfiguredGrid(), $$"""
            {
              "blockGroups": [
                { "name": "Layout", "key": "{{Layout.Key}}" },
                { "name": "Content", "key": "{{Content.Key}}" }
              ],
              "blocks": [
                {
                  "contentElementTypeKey": "{{HeroKey}}",
                  "groupKey": "{{Layout.Key}}",
                  "allowAtRoot": true,
                  "allowInAreas": false,
                  "columnSpanOptions": [ { "columnSpan": 6 }, { "columnSpan": 12 } ],
                  "rowMinSpan": 1,
                  "rowMaxSpan": 1,
                  "inlineEditing": false,
                  "areaGridColumns": 12,
                  "areas": [
                    {
                      "key": "60000000-0000-0000-0000-000000000001",
                      "alias": "col1",
                      "columnSpan": 6,
                      "rowSpan": 1,
                      "minAllowed": 0,
                      "createLabel": "Add",
                      "specifiedAllowance": [
                        { "elementTypeKey": "{{TextKey}}", "minAllowed": 0 },
                        { "groupKey": "{{Content.Key}}", "maxAllowed": 2 }
                      ]
                    }
                  ]
                },
                {
                  "contentElementTypeKey": "{{TextKey}}",
                  "groupKey": "{{Content.Key}}",
                  "allowAtRoot": true,
                  "allowInAreas": true,
                  "columnSpanOptions": [],
                  "areas": []
                }
              ],
              "gridColumns": 12,
              "layoutStylesheet": "/css/grid.css",
              "validationLimit": {},
              "useLiveEditing": false,
              "maxPropertyWidth": "1200px",
              "createLabel": "Add block",
              "createModalSize": "full"
            }
            """);
    }

    private sealed class UndeclaredGroupGrid : BlockGridDataType
    {
        public override BlockGroup[]? BlockGroups => [Layout];
        public override BlockDefinition[] Blocks => [new() { ContentType = typeof(HeroFixture), Group = Content }];
    }

    [Test]
    public void BlockGrid_BlockInAGroupNotInBlockGroups_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new UndeclaredGroupGrid().BuildRecipe(Guid.NewGuid(), "Grid"));
        Assert.That(ex!.Message, Does.Contain("group 'Content'").And.Contain("isn't one of BlockGroups"));
    }

    private sealed class BadAreaKeyGrid : BlockGridDataType
    {
        public override BlockDefinition[] Blocks => [new() { ContentType = typeof(HeroFixture), Areas = [new() { Key = "col1", Alias = "col1" }] }];
    }

    [Test]
    public void BlockGrid_AreaKeyThatIsntAGuid_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new BadAreaKeyGrid().BuildRecipe(Guid.NewGuid(), "Grid"));
        Assert.That(ex!.Message, Does.Contain("area 'col1'").And.Contain("isn't a GUID"));
    }
}
