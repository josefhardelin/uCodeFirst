using uCodeFirst.Attributes;
using uCodeFirst.DataTypes;
using uCodeFirst.DataTypes.Bases;
using Basicv17.Models.Blocks;

namespace Basicv17.Models.DataTypes;

[DataType("Content Blocks Grid", Guid = "bba636f3-3ab0-4343-bc5e-39a780b18547")]
public sealed class ContentBlocksGrid : BlockGridDataType
{
    // Groups are declared once, listed in BlockGroups and referenced by the blocks (and area allowances) in them.
    private static readonly BlockGroup Layout = new() { Name = "Layout", Key = "5f0c1a3e-8d2b-4c6a-9e71-3b4d2f8a6c10" };
    private static readonly BlockGroup Content = new() { Name = "Content", Key = "a2e47b91-6c3d-4f58-b0a9-7d1e5c2f9b34" };

    public override BlockGroup[]? BlockGroups => [Layout, Content];

    public override BlockDefinition[] Blocks =>
    [
        new()
        {
            ContentType = typeof(CallToActionBlock),
            Group = Layout,
            Label = "{umbValue: title}",
            ColumnSpanOptions = [6, 12],
            Areas =
            [
                new()
                {
                    Key = "c7d81f2a-4b6e-4e93-a5c0-8f2d1b7e6a49",
                    Alias = "aside",
                    ColumnSpan = 12,
                    SpecifiedAllowance = [new() { ContentType = typeof(TextBlock), MaxAllowed = 2 }]
                }
            ]
        },
        new()
        {
            ContentType = typeof(TextBlock),
            Group = Content,
            AllowInAreas = true,
            ColumnSpanOptions = [4, 8, 12],
            RowMaxSpan = 2
        }
    ];

    public override string? CreateLabel => "Add block";
}
