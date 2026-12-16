using System.Reflection;
using uCodeFirst.Attributes;
using uCodeFirst.DataTypes.Bases;

namespace uCodeFirst.DataTypes;

/// <summary>
/// The key a Block List/Grid setting is stored under in the data type's configuration JSON. Every setting of the
/// block bases and their records (<see cref="BlockDefinition"/>, <see cref="BlockGridArea"/>, ...) is declared this
/// way, so <see cref="BlockConfiguration"/> writes them all with one set of rules — and the importer reads uSync
/// configuration back into the same settings — rather than each keeping its own mapping that could drift.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class ConfigKeyAttribute(string key) : Attribute
{
    public string Key { get; } = key;

    /// <summary>Only the Block Grid has this setting; a Block List neither writes nor reads it.</summary>
    public bool GridOnly { get; set; }

    /// <summary>For an <c>int[]</c> setting: each number is stored as an object with this one key (<c>[{ "columnSpan": 6 }]</c>).</summary>
    public string? ItemKey { get; set; }
}

internal enum BlockEditor { List, Grid }

/// <summary>
/// Turns the <see cref="ConfigKeyAttribute"/> settings of a block base or record into Umbraco configuration: a null
/// setting is left out, an element type becomes its key, a <see cref="BlockGroup"/> reference becomes the group's
/// key (a <see cref="BlockGroup"/> array declares the groups themselves), an <see cref="OverlaySize"/> its lowercase
/// name, and a record or array of records a nested object or array.
/// </summary>
internal static class BlockConfiguration
{
    /// <summary>The settings <paramref name="type"/> declares for <paramref name="editor"/>, in declaration order.</summary>
    public static IReadOnlyList<(PropertyInfo Property, ConfigKeyAttribute Key)> Settings(Type type, BlockEditor editor) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => (Property: p, Key: p.GetCustomAttribute<ConfigKeyAttribute>()!))
            .Where(s => s.Key is not null && (editor == BlockEditor.Grid || !s.Key.GridOnly))
            .OrderBy(s => s.Property.MetadataToken)
            .ToList();

    /// <param name="type">The base or record declaring the settings.</param>
    /// <param name="valueOf">Reads one setting's value.</param>
    /// <param name="editor">The editor being configured.</param>
    /// <param name="elementKey">Resolves an element type to its key; the type's <see cref="ElementTypeAttribute"/> when null.</param>
    public static IDictionary<string, object> Write(Type type, Func<PropertyInfo, object?> valueOf, BlockEditor editor, Func<Type, Guid>? elementKey = null)
    {
        elementKey ??= ElementKey;
        var config = new Dictionary<string, object>();
        foreach (var (property, key) in Settings(type, editor))
        {
            if (Value(valueOf(property), key, editor, elementKey) is { } value)
                config[key.Key] = value;
        }

        return config;
    }

    private static object? Value(object? value, ConfigKeyAttribute key, BlockEditor editor, Func<Type, Guid> elementKey) => value switch
    {
        null => null,
        string or bool or int => value,
        Type elementType => elementKey(elementType),
        BlockGroup group => group.Key,
        OverlaySize size => size.ToString().ToLowerInvariant(),
        int[] numbers when key.ItemKey is { } itemKey => numbers.Select(n => (object)new Dictionary<string, object> { [itemKey] = n }).ToList(),
        Array records => records.Cast<object>().Select(r => (object)Write(r.GetType(), p => p.GetValue(r), editor, elementKey)).ToList(),
        _ => Write(value.GetType(), p => p.GetValue(value), editor, elementKey)
    };

    private static Guid ElementKey(Type type) =>
        (type.GetCustomAttribute<ElementTypeAttribute>()
            ?? throw new InvalidOperationException($"Block type '{type.FullName}' has no [ElementType] attribute.")).Key;

    /// <summary>Every element type the blocks reference: content and settings models, and area allowances.</summary>
    public static IEnumerable<Type> ElementTypes(IEnumerable<BlockDefinition> blocks) =>
        blocks.SelectMany(b => new[] { b.ContentType, b.SettingsType }
            .Concat((b.Areas ?? []).SelectMany(a => (a.SpecifiedAllowance ?? []).Select(s => s.ContentType))))
            .OfType<Type>();

    /// <summary>
    /// What sync can't write as configured: keys that aren't GUIDs, and group references to a group
    /// <paramref name="groups"/> doesn't declare. Element types are checked by the pre-flight validator.
    /// </summary>
    public static IEnumerable<string> Problems(IReadOnlyList<BlockDefinition> blocks, IReadOnlyList<BlockGroup> groups)
    {
        foreach (var group in groups.Where(g => !Guid.TryParse(g.Key, out _)))
            yield return $"block group '{group.Name}' has Key '{group.Key}', which isn't a GUID.";

        var declared = groups.Select(g => Guid.TryParse(g.Key, out var key) ? key : Guid.Empty).ToHashSet();
        IEnumerable<string> Undeclared(BlockGroup? group, string where) =>
            group is not null && !(Guid.TryParse(group.Key, out var key) && declared.Contains(key))
                ? [$"{where} references group '{group.Name}', which isn't one of BlockGroups."]
                : [];

        foreach (var block in blocks)
        {
            var name = block.ContentType.Name;
            foreach (var problem in Undeclared(block.Group, $"block '{name}'"))
                yield return problem;

            foreach (var area in block.Areas ?? [])
            {
                if (!Guid.TryParse(area.Key, out _))
                    yield return $"area '{area.Alias}' of block '{name}' has Key '{area.Key}', which isn't a GUID.";
                foreach (var allowance in area.SpecifiedAllowance ?? [])
                {
                    foreach (var problem in Undeclared(allowance.Group, $"an allowance of area '{area.Alias}' of block '{name}'"))
                        yield return problem;
                }
            }
        }
    }
}
