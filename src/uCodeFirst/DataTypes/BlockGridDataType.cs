using uCodeFirst.DataTypes;
using uCodeFirst.Sync;
using Umbraco.Cms.Core.Models;

namespace uCodeFirst.DataTypes.Bases;

/// <summary>
/// Base for property editors backed by Umbraco's "Block Grid" (<c>Umbraco.BlockGrid</c>) editor.
/// Unlike most other data types, subclass this directly on a per-property basis (no shared concrete
/// wrapper) since <see cref="Blocks"/> is specific to each property's content model — see
/// <see cref="BlockDefinition"/>. A setting left null isn't written to the configuration, so Umbraco's default
/// applies.
/// </summary>
public abstract class BlockGridDataType : DataTypeBase
{
    /// <summary>The groups blocks are listed under in the block catalogue, in order; see <see cref="BlockDefinition.Group"/>.</summary>
    [ConfigKey("blockGroups")]
    public virtual BlockGroup[]? BlockGroups { get; } = null;
    /// <summary>The block types available to editors, each pointing at an element type via <see cref="BlockDefinition.ContentType"/>.</summary>
    [ConfigKey("blocks")]
    public virtual BlockDefinition[] Blocks { get; } = [];

    /// <summary>Total number of columns in the grid's layout. Null uses Umbraco's default, 12.</summary>
    [ConfigKey("gridColumns")]
    public virtual int? GridColumns { get; } = null;
    /// <summary>Path to a stylesheet defining custom layout classes for the grid. Null uses Umbraco's default layout.</summary>
    [ConfigKey("layoutStylesheet")]
    public virtual string? LayoutStylesheet { get; } = null;

    /// <summary>How many blocks the property must or may hold. <c>new()</c> is written as an empty range (no limit).</summary>
    [ConfigKey("validationLimit")]
    public virtual BlockAmount? Amount { get; } = null;
    /// <summary>Whether block content updates live as the editor types, without an explicit save step.</summary>
    [ConfigKey("useLiveEditing")]
    public virtual bool? LiveEditingMode { get; } = null;

    // Editor appearance
    /// <summary>Maximum width of the property editor, e.g. "1200px". Null uses Umbraco's default.</summary>
    [ConfigKey("maxPropertyWidth")]
    public virtual string? EditorWidth { get; } = null;
    /// <summary>Label of the button that adds a block, e.g. "Add widget". Null uses Umbraco's default.</summary>
    [ConfigKey("createLabel")]
    public virtual string? CreateLabel { get; } = null;
    /// <summary>Size of the overlay blocks are created in. Null lets Umbraco pick.</summary>
    [ConfigKey("createModalSize")]
    public virtual OverlaySize? CreateModalSize { get; } = null;

    /// <inheritdoc/>
    public override EditorRecipe BuildRecipe(Guid key, string name)
    {
        if (BlockConfiguration.Problems(Blocks, BlockGroups ?? []).FirstOrDefault() is { } problem)
            throw new InvalidOperationException($"Block Grid data type '{GetType().FullName}': {problem}");

        var config = BlockConfiguration.Write(typeof(BlockGridDataType), p => p.GetValue(this), BlockEditor.Grid);
        return new EditorRecipe(key, name, "Umbraco.BlockGrid", "Umb.PropertyEditorUi.BlockGrid", config, ValueStorageType.Ntext);
    }
}
