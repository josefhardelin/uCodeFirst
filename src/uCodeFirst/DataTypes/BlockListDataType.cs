using uCodeFirst.DataTypes;
using uCodeFirst.Sync;
using Umbraco.Cms.Core.Models;

namespace uCodeFirst.DataTypes.Bases;

/// <summary>
/// Base for property editors backed by Umbraco's "Block List" (<c>Umbraco.BlockList</c>) editor.
/// Unlike most other data types, subclass this directly on a per-property basis (no shared concrete
/// wrapper) since <see cref="Blocks"/> is specific to each property's content model — see
/// <see cref="BlockDefinition"/>. A setting left null isn't written to the configuration, so Umbraco's default
/// applies.
/// </summary>
public abstract class BlockListDataType : DataTypeBase
{
    /// <summary>The block types available to editors, each pointing at an element type via <see cref="BlockDefinition.ContentType"/>.</summary>
    [ConfigKey("blocks")]
    public virtual BlockDefinition[] Blocks { get; } = [];

    /// <summary>How many blocks the property must or may hold. <c>new()</c> is written as an empty range (no limit).</summary>
    [ConfigKey("validationLimit")]
    public virtual BlockAmount? Amount { get; } = null;

    // Editing modes
    /// <summary>Whether block content updates live as the editor types, without an explicit save step.</summary>
    [ConfigKey("useLiveEditing")]
    public virtual bool? LiveEditingMode { get; } = null;
    /// <summary>Whether blocks are edited inline in the list rather than in an overlay.</summary>
    [ConfigKey("useInlineEditingAsDefault")]
    public virtual bool? InlineEditingMode { get; } = null;
    /// <summary>When exactly one block type is configured, whether to skip the block-type picker and go straight to editing.</summary>
    [ConfigKey("useSingleBlockMode")]
    public virtual bool? UseSingleBlockMode { get; } = null;

    // Editor appearance
    /// <summary>Maximum width of the property editor, e.g. "800px". Null uses Umbraco's default.</summary>
    [ConfigKey("maxPropertyWidth")]
    public virtual string? EditorWidth { get; } = null;
    /// <summary>Size of the overlay blocks are created in. Null lets Umbraco pick.</summary>
    [ConfigKey("createModalSize")]
    public virtual OverlaySize? CreateModalSize { get; } = null;

    /// <inheritdoc/>
    public override EditorRecipe BuildRecipe(Guid key, string name)
    {
        var config = BlockConfiguration.Write(typeof(BlockListDataType), p => p.GetValue(this), BlockEditor.List);
        return new EditorRecipe(key, name, "Umbraco.BlockList", "Umb.PropertyEditorUi.BlockList", config, ValueStorageType.Ntext);
    }
}
