using uCodeFirst.DataTypes.Bases;

namespace uCodeFirst.DataTypes;

/// <summary>
/// An area inside a <see cref="BlockGridDataType"/> block (<see cref="BlockDefinition.Areas"/>) that other blocks
/// can be placed in. As with <see cref="BlockDefinition"/>, a setting left null isn't written.
/// </summary>
public sealed record BlockGridArea
{
    /// <summary>
    /// Stable GUID identifying the area. Content stores which area a block sits in by this key, so it must not
    /// change once content exists.
    /// </summary>
    [ConfigKey("key")]
    public required string Key { get; init; }
    /// <summary>Area alias, used to render the area in views.</summary>
    [ConfigKey("alias")]
    public required string Alias { get; init; }
    /// <summary>Number of columns the area spans, out of the block's <see cref="BlockDefinition.AreaGridColumns"/>.</summary>
    [ConfigKey("columnSpan")]
    public int? ColumnSpan { get; init; }
    /// <summary>Number of rows the area spans.</summary>
    [ConfigKey("rowSpan")]
    public int? RowSpan { get; init; }
    /// <summary>Minimum number of blocks the area must hold.</summary>
    [ConfigKey("minAllowed")]
    public int? MinAllowed { get; init; }
    /// <summary>Maximum number of blocks the area may hold.</summary>
    [ConfigKey("maxAllowed")]
    public int? MaxAllowed { get; init; }
    /// <summary>Label of the area's create button, e.g. "Add content".</summary>
    [ConfigKey("createLabel")]
    public string? CreateLabel { get; init; }
    /// <summary>Which blocks the area accepts. Null or empty accepts every block allowed in areas.</summary>
    [ConfigKey("specifiedAllowance")]
    public BlockAreaAllowance[]? SpecifiedAllowance { get; init; }
}

/// <summary>
/// One entry of a <see cref="BlockGridArea.SpecifiedAllowance"/>: a block (<see cref="ContentType"/>) or a whole
/// <see cref="Group"/> the area accepts, optionally with how many of them it must or may hold.
/// </summary>
public sealed record BlockAreaAllowance
{
    /// <summary>Element type of the allowed block. Must carry <see cref="Attributes.ElementTypeAttribute"/>.</summary>
    [ConfigKey("elementTypeKey")]
    public Type? ContentType { get; init; }
    /// <summary>Group of allowed blocks; must be one of <see cref="BlockGridDataType.BlockGroups"/>.</summary>
    [ConfigKey("groupKey")]
    public BlockGroup? Group { get; init; }
    /// <summary>Minimum number of these blocks the area must hold.</summary>
    [ConfigKey("minAllowed")]
    public int? MinAllowed { get; init; }
    /// <summary>Maximum number of these blocks the area may hold.</summary>
    [ConfigKey("maxAllowed")]
    public int? MaxAllowed { get; init; }
}
