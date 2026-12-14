using Umbraco.Cms.Core.Models;

namespace uCodeFirst.Sync;

/// <summary>
/// What a data-type class resolves to in Umbraco: the editor, its UI, its configuration, and optionally the
/// database column type values are stored in.
/// </summary>
/// <param name="Key">Deterministic GUID for the shared Umbraco data type.</param>
/// <param name="Name">Display name for the shared Umbraco data type.</param>
/// <param name="EditorAlias">Property editor (schema) alias, e.g. <c>Umbraco.TextBox</c>.</param>
/// <param name="EditorUiAlias">Property editor UI alias, e.g. <c>Umb.PropertyEditorUi.TextBox</c>.</param>
/// <param name="ConfigData">The data type's configuration.</param>
/// <param name="DatabaseType">
/// Storage type for values of this data type. Null (the default) derives it from the property editor when
/// the data type is created — the same thing Umbraco's backoffice does.
/// </param>
public sealed record EditorRecipe(
    Guid Key,
    string Name,
    string EditorAlias,
    string EditorUiAlias,
    IDictionary<string, object> ConfigData,
    ValueStorageType? DatabaseType = null);
