using uCodeFirst.DataTypes.Bases;

namespace uCodeFirst.DataTypes;

/// <summary>
/// Declares one block available to a <see cref="BlockListDataType"/> or <see cref="BlockGridDataType"/>
/// property. <see cref="ContentType"/> must carry <see cref="Attributes.ElementTypeAttribute"/>. The
/// <c>BlockGrid</c>-only properties are ignored when used with <see cref="BlockListDataType"/>.
/// </summary>
/// <remarks>
/// A setting left null isn't written to the configuration, so Umbraco's own default applies — the same as a block
/// created in the backoffice without touching that setting. Set it, even to its default value, and it is written:
/// that is how a configuration stored with explicit defaults (<c>"rowMinSpan": 1</c>) is reproduced exactly.
/// </remarks>
public sealed record BlockDefinition
{
    /// <summary>Element type used as this block's content model. Must carry <see cref="Attributes.ElementTypeAttribute"/>.</summary>
    [ConfigKey("contentElementTypeKey")]
    public required Type ContentType { get; init; }

    // Data models
    /// <summary>Optional element type used as this block's settings model. Must carry <see cref="Attributes.ElementTypeAttribute"/>.</summary>
    [ConfigKey("settingsElementTypeKey")]
    public Type? SettingsType { get; init; }

    // Block appearance
    /// <summary>Label template shown for block instances in the editor, e.g. <c>"{umbValue: title}"</c>.</summary>
    [ConfigKey("label")]
    public string? Label { get; init; }
    /// <summary>Size of the content-editing overlay.</summary>
    [ConfigKey("editorSize")]
    public OverlaySize? OverlayEditorSize { get; init; }

    // Catalogue appearance
    /// <summary>Background color for the block in the block catalogue.</summary>
    [ConfigKey("backgroundColor")]
    public string? BackgroundColor { get; init; }
    /// <summary>Icon color for the block in the block catalogue.</summary>
    [ConfigKey("iconColor")]
    public string? IconColor { get; init; }
    /// <summary>Thumbnail image path shown for the block in the block catalogue.</summary>
    [ConfigKey("thumbnail")]
    public string? Thumbnail { get; init; }

    // Advanced
    /// <summary>When true, hides the content editor and forces the block straight into the settings overlay.</summary>
    [ConfigKey("forceHideContentEditorInOverlay")]
    public bool? HideContentEditor { get; init; }

    // BlockGrid-only
    /// <summary>BlockGrid only. Group the block is listed under in the block catalogue; must be one of <see cref="BlockGridDataType.BlockGroups"/>.</summary>
    [ConfigKey("groupKey", GridOnly = true)]
    public BlockGroup? Group { get; init; }
    /// <summary>
    /// BlockGrid only. Whether the block may be placed directly at the grid root, outside any area. Written by
    /// default: the grid treats a missing value as false.
    /// </summary>
    [ConfigKey("allowAtRoot", GridOnly = true)]
    public bool? AllowAtRoot { get; init; } = true;
    /// <summary>BlockGrid only. Whether the block may be placed inside a nested area of another block. Written by default.</summary>
    [ConfigKey("allowInAreas", GridOnly = true)]
    public bool? AllowInAreas { get; init; } = false;
    /// <summary>BlockGrid only. Column-span choices offered to editors, out of <see cref="BlockGridDataType.GridColumns"/>.</summary>
    [ConfigKey("columnSpanOptions", GridOnly = true, ItemKey = "columnSpan")]
    public int[]? ColumnSpanOptions { get; init; }
    /// <summary>BlockGrid only. Minimum number of rows the block may span.</summary>
    [ConfigKey("rowMinSpan", GridOnly = true)]
    public int? RowMinSpan { get; init; }
    /// <summary>BlockGrid only. Maximum number of rows the block may span.</summary>
    [ConfigKey("rowMaxSpan", GridOnly = true)]
    public int? RowMaxSpan { get; init; }
    /// <summary>BlockGrid only. Whether the block's content is edited inline in the grid rather than in an overlay.</summary>
    [ConfigKey("inlineEditing", GridOnly = true)]
    public bool? InlineEditing { get; init; }
    /// <summary>BlockGrid only. Number of columns the block's <see cref="Areas"/> are laid out in. Null uses <see cref="BlockGridDataType.GridColumns"/>.</summary>
    [ConfigKey("areaGridColumns", GridOnly = true)]
    public int? AreaGridColumns { get; init; }
    /// <summary>BlockGrid only. Areas inside the block that other blocks can be placed in. Written by default (empty).</summary>
    [ConfigKey("areas", GridOnly = true)]
    public BlockGridArea[]? Areas { get; init; } = [];
}

/// <summary>
/// A named group of blocks in a <see cref="BlockGridDataType"/>'s block catalogue. Declare each group once (a
/// <c>static readonly</c> field works well), list it in <see cref="BlockGridDataType.BlockGroups"/> and point
/// <see cref="BlockDefinition.Group"/> (or <see cref="BlockAreaAllowance.Group"/>) at it.
/// </summary>
public sealed record BlockGroup
{
    /// <summary>Group name shown in the block catalogue.</summary>
    [ConfigKey("name")]
    public required string Name { get; init; }
    /// <summary>Stable GUID identifying the group within the data type, e.g. <c>"45087975-819e-4af5-805b-ae0b38374dc9"</c>.</summary>
    [ConfigKey("key")]
    public required string Key { get; init; }
}

/// <summary>The number of blocks a Block List/Grid property must hold (Umbraco's "Amount" setting).</summary>
public sealed record BlockAmount
{
    /// <summary>Minimum number of blocks. Null means no minimum.</summary>
    [ConfigKey("min")]
    public int? Min { get; init; }
    /// <summary>Maximum number of blocks. Null means no maximum.</summary>
    [ConfigKey("max")]
    public int? Max { get; init; }
}

/// <summary>Size of a backoffice overlay (sidebar), as Umbraco stores it (<c>"small"</c>, <c>"medium"</c>, ...).</summary>
public enum OverlaySize
{
    /// <summary><c>"small"</c></summary>
    Small,
    /// <summary><c>"medium"</c></summary>
    Medium,
    /// <summary><c>"large"</c></summary>
    Large,
    /// <summary><c>"full"</c></summary>
    Full
}
