using System.Text.Json;
using System.Text.Json.Nodes;
using uCodeFirst.DataTypes;
using uCodeFirst.Sync;
using Umbraco.Cms.Core.Models;

namespace uCodeFirst.DataTypes.Bases;

/// <summary>
/// Base for a data type backed by <em>any</em> property editor, configured with the editor's raw
/// configuration JSON — for package and custom editors uCodeFirst has no typed base for, or to reproduce an
/// existing data type exactly (e.g. one copied from a uSync <c>.config</c> file).
/// </summary>
/// <example>
/// <code>
/// [DataType("Image DAM Picker", Guid = "b12da38e-0ff2-45f4-8ac0-99a584f326b7")]
/// public sealed class ImageDamPicker : PassThroughDataType
/// {
///     public override string EditorAlias => "Pronomic.PropertyEditorSchema.DAMPickerNew";
///     public override string EditorUiAlias => "Pronomic.PropertyEditorUi.DAMPicker";
///     public override string? Configuration => """{ "multiple": false, "type": "Image" }""";
/// }
/// </code>
/// </example>
/// <remarks>
/// The configuration is stored as given and compared to the database semantically (key order and
/// whitespace don't matter), so it can be pasted straight from a uSync data type's <c>&lt;Config&gt;</c>.
/// Prefer a typed base (<see cref="TextStringDataType"/>, <see cref="BlockListDataType"/>, ...) for Umbraco's
/// built-in editors when writing new data types by hand — the compiler then checks the configuration.
/// </remarks>
public abstract class PassThroughDataType : DataTypeBase
{
    /// <summary>The property editor (schema) alias, e.g. <c>Umbraco.TextBox</c> or a package's own alias.</summary>
    public abstract string EditorAlias { get; }

    /// <summary>The property editor UI alias, e.g. <c>Umb.PropertyEditorUi.TextBox</c>.</summary>
    public abstract string EditorUiAlias { get; }

    /// <summary>The editor's configuration as a JSON object. Null or empty means no configuration.</summary>
    public virtual string? Configuration => null;

    /// <summary>
    /// Storage type for values. Null (the default) lets the property editor decide when the data type is
    /// created, the same as creating it in the backoffice.
    /// </summary>
    public virtual ValueStorageType? DatabaseType => null;

    /// <inheritdoc/>
    public override EditorRecipe BuildRecipe(Guid key, string name) =>
        new(key, name, EditorAlias, EditorUiAlias, ParseConfiguration(), DatabaseType);

    private IDictionary<string, object> ParseConfiguration()
    {
        if (string.IsNullOrWhiteSpace(Configuration))
            return new Dictionary<string, object>();

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(Configuration);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Data type class '{GetType().FullName}' has invalid Configuration JSON: {ex.Message}", ex);
        }

        if (node is not JsonObject configuration)
            throw new InvalidOperationException($"Data type class '{GetType().FullName}' must set Configuration to a JSON object, e.g. {{ \"key\": \"value\" }}.");

        return configuration.ToDictionary(p => p.Key, p => ToClrValue(p.Value)!);
    }

    // Plain CLR values (dictionaries, lists, strings, numbers, bools) rather than JsonNodes, so the
    // configuration looks the same as one Umbraco deserializes from the database. An array of strings becomes a
    // List<string>, not a List<object>: Umbraco's config validators check for IEnumerable<string> (e.g. the
    // Dropdown/RadioButtonList "items" validator rejects anything else, failing the data type's creation).
    private static object? ToClrValue(JsonNode? node) => node switch
    {
        null => null,
        JsonObject obj => obj.ToDictionary(p => p.Key, p => ToClrValue(p.Value)),
        JsonArray array when array.Count > 0 && array.All(i => i is JsonValue v && v.GetValueKind() == JsonValueKind.String) =>
            array.Select(i => i!.GetValue<string>()).ToList(),
        JsonArray array => array.Select(ToClrValue).ToList(),
        JsonValue value => value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when value.TryGetValue<long>(out var integer) => integer,
            JsonValueKind.Number => value.GetValue<decimal>(),
            _ => null
        },
        _ => null
    };
}
