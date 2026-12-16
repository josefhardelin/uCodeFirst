using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using uCodeFirst.DataTypes;
using uCodeFirst.DataTypes.Bases;
using uCodeFirst.Importer.USync;
using Umbraco.Cms.Core.Serialization;

namespace uCodeFirst.Importer.Generation;

/// <param name="Base">The typed base the class derives from; null when the data type can't be typed.</param>
/// <param name="Members">The class's members, when it can.</param>
/// <param name="Gaps">When it can't, why: one line per part of the configuration the typed base can't express.</param>
internal sealed record TypedBlockEditor(Type? Base, string? Members, IReadOnlyList<string> Gaps);

/// <summary>
/// Writes a uSync Block List/Grid data type as a subclass of <see cref="BlockListDataType"/> /
/// <see cref="BlockGridDataType"/> — element types as <c>typeof(Model)</c>, block groups as fields — when the typed
/// base reproduces its configuration exactly. Otherwise it says what the typed base can't express (a setting it has
/// no property for, a value its property can't hold, an element type with no model), so the data type stays
/// pass-through and the gap can be closed in the typed base. The configuration is read through the same
/// <see cref="ConfigKeyAttribute"/> settings <see cref="BlockConfiguration"/> writes it from, and written back with
/// them to check.
/// </summary>
internal sealed class BlockDataTypeGenerator
{
    private readonly IConfigurationEditorJsonSerializer _serializer;
    private readonly string _newLine;
    private readonly IReadOnlyDictionary<Guid, Type> _elementTypes;
    private readonly IReadOnlyDictionary<Type, Guid> _elementKeys;

    /// <param name="elementClasses">Element type key → the full name of its model class, for every imported element type.</param>
    /// <param name="serializer">The serializer sync compares configurations with.</param>
    /// <param name="newLine">Line ending for the generated code.</param>
    public BlockDataTypeGenerator(IReadOnlyDictionary<Guid, string> elementClasses, IConfigurationEditorJsonSerializer serializer, string newLine)
    {
        _serializer = serializer;
        _newLine = newLine;
        _elementTypes = StandIns(elementClasses);
        _elementKeys = _elementTypes.ToDictionary(e => e.Value, e => e.Key);
    }

    /// <returns>Null when the data type isn't a Block List or Block Grid.</returns>
    public TypedBlockEditor? Generate(USyncDataType dataType)
    {
        var (editor, typedBase, editorUi) = dataType.EditorAlias switch
        {
            "Umbraco.BlockList" => (BlockEditor.List, typeof(BlockListDataType), "Umb.PropertyEditorUi.BlockList"),
            "Umbraco.BlockGrid" => (BlockEditor.Grid, typeof(BlockGridDataType), "Umb.PropertyEditorUi.BlockGrid"),
            _ => (default, null, null)
        };
        if (typedBase is null)
            return null;

        if (dataType.EditorUiAlias != editorUi)
            return Untyped($"editor UI '{dataType.EditorUiAlias}': the typed base uses '{editorUi}'");

        JsonObject? json;
        try
        {
            json = JsonNode.Parse(dataType.ConfigJson) as JsonObject;
        }
        catch (JsonException)
        {
            json = null;
        }

        if (json is null)
            return Untyped("the configuration isn't a JSON object");

        var reader = new Reader(editor, _elementTypes);
        var values = reader.ReadSettings(json, typedBase, path: "");
        if (values is null)
            return Untyped([.. reader.Gaps]);

        if (editor == BlockEditor.Grid)
        {
            var problems = BlockConfiguration.Problems(
                (BlockDefinition[])values[typedBase.GetProperty(nameof(BlockGridDataType.Blocks))!]!,
                (BlockGroup[]?)values[typedBase.GetProperty(nameof(BlockGridDataType.BlockGroups))!] ?? []).ToList();
            if (problems.Count > 0)
                return Untyped([.. problems]);
        }

        // Written back by the typed base's own writer, it has to be the configuration uSync has.
        var written = JsonNode.Parse(_serializer.Serialize(BlockConfiguration.Write(typedBase, p => values[p], editor, t => _elementKeys[t])));
        var differences = Differences(written, json, path: "").ToList();
        if (differences.Count > 0)
            return Untyped([.. differences]);

        var defaults = editor == BlockEditor.List ? (object)new ListDefaults() : new GridDefaults();
        return new TypedBlockEditor(typedBase, new Renderer(editor, _newLine).Members(typedBase, values, defaults), []);
    }

    private static TypedBlockEditor Untyped(params string[] gaps) => new(null, null, gaps);

    private sealed class ListDefaults : BlockListDataType;

    private sealed class GridDefaults : BlockGridDataType;

    // An empty type per element type, named after its model: what typeof(Model) becomes in the generated code, and
    // what the typed base resolves to the element type's key when writing the configuration back.
    private static Dictionary<Guid, Type> StandIns(IReadOnlyDictionary<Guid, string> elementClasses)
    {
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("uCodeFirst.ImportElementTypes"), AssemblyBuilderAccess.RunAndCollect)
            .DefineDynamicModule("uCodeFirst.ImportElementTypes");
        return elementClasses
            .GroupBy(e => e.Value, StringComparer.Ordinal)
            .Where(g => g.Count() == 1)
            .Select(g => g.Single())
            .ToDictionary(e => e.Key, e => module.DefineType(e.Value, TypeAttributes.Public | TypeAttributes.Sealed).CreateType());
    }

    private static string At(string path, string key) => path.Length == 0 ? key : $"{path}.{key}";

    private static IEnumerable<string> Differences(JsonNode? written, JsonNode? expected, string path)
    {
        switch (written, expected)
        {
            case (JsonObject w, JsonObject e):
                foreach (var key in w.Select(p => p.Key).Union(e.Select(p => p.Key)))
                {
                    var at = At(path, key);
                    if (!e.ContainsKey(key))
                        yield return $"{at}: the typed base would write it, uSync doesn't have it";
                    else if (!w.ContainsKey(key))
                        yield return $"{at}: in uSync, the typed base wouldn't write it";
                    else
                        foreach (var difference in Differences(w[key], e[key], at))
                            yield return difference;
                }
                break;
            case (JsonArray w, JsonArray e) when w.Count == e.Count:
                for (var i = 0; i < w.Count; i++)
                    foreach (var difference in Differences(w[i], e[i], $"{path}[{i}]"))
                        yield return difference;
                break;
            default:
                if (!JsonNode.DeepEquals(written, expected))
                    yield return $"{path}: the typed base would write {written?.ToJsonString() ?? "null"}, uSync has {expected?.ToJsonString() ?? "null"}";
                break;
        }
    }

    /// <summary>Reads configuration JSON into the values of the <see cref="ConfigKeyAttribute"/> settings it was written from.</summary>
    private sealed class Reader(BlockEditor editor, IReadOnlyDictionary<Guid, Type> elementTypes)
    {
        private readonly Dictionary<Guid, BlockGroup> _groups = [];

        public List<string> Gaps { get; } = [];

        /// <summary>
        /// Every setting <paramref name="type"/> declares, with its value from <paramref name="json"/> — null where
        /// the JSON leaves it out, so it isn't written either. Null when some of the JSON can't be read into them.
        /// </summary>
        public Dictionary<PropertyInfo, object?>? ReadSettings(JsonObject json, Type type, string path)
        {
            var settings = BlockConfiguration.Settings(type, editor);
            var values = settings.ToDictionary(s => s.Property, _ => (object?)null);
            var gaps = Gaps.Count;

            // The group declarations first, so blocks and areas can refer to them.
            foreach (var (key, node) in json.OrderBy(p => p.Key == "blockGroups" ? 0 : 1))
            {
                var at = At(path, key);
                var (property, configKey) = settings.FirstOrDefault(s => s.Key.Key == key);
                if (property is null)
                    Gaps.Add($"{at}: no typed setting for it");
                else if (TryRead(node, property.PropertyType, configKey, at, out var value))
                    values[property] = value;
            }

            foreach (var (_, configKey) in settings.Where(s => !json.ContainsKey(s.Key.Key) && !IsNullable(s.Property)))
                Gaps.Add($"{At(path, configKey.Key)}: missing, but the typed base always writes it");

            return Gaps.Count == gaps ? values : null;
        }

        private bool TryRead(JsonNode? node, Type type, ConfigKeyAttribute key, string at, out object? value)
        {
            value = null;
            var target = Nullable.GetUnderlyingType(type) ?? type;
            switch (node)
            {
                case null:
                    return Gap(at, "null, which the typed base can't write (a null setting is left out)");

                case JsonValue v when target == typeof(string) && v.GetValueKind() == JsonValueKind.String:
                    value = v.GetValue<string>();
                    return true;

                case JsonValue v when target == typeof(bool) && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False:
                    value = v.GetValue<bool>();
                    return true;

                case JsonValue v when target == typeof(int) && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<int>(out var number):
                    value = number;
                    return true;

                case JsonValue v when target == typeof(OverlaySize) && v.GetValueKind() == JsonValueKind.String:
                {
                    var name = v.GetValue<string>();
                    var sizes = Enum.GetValues<OverlaySize>().Where(s => s.ToString().ToLowerInvariant() == name).ToList();
                    if (sizes.Count == 0)
                        return Gap(at, $"'{name}' isn't one of the sizes the typed base writes ({string.Join(", ", Enum.GetValues<OverlaySize>().Select(s => s.ToString().ToLowerInvariant()))})");
                    value = sizes[0];
                    return true;
                }

                case JsonValue v when target == typeof(Type) && v.GetValueKind() == JsonValueKind.String:
                {
                    if (!Guid.TryParse(v.GetValue<string>(), out var elementKey) || !elementTypes.TryGetValue(elementKey, out var elementType))
                        return Gap(at, $"element type {v.GetValue<string>()} isn't an imported element type with a model");
                    value = elementType;
                    return true;
                }

                case JsonValue v when target == typeof(BlockGroup) && v.GetValueKind() == JsonValueKind.String:
                {
                    if (!Guid.TryParse(v.GetValue<string>(), out var groupKey) || !_groups.TryGetValue(groupKey, out var group))
                        return Gap(at, $"no block group has key {v.GetValue<string>()}");
                    value = group;
                    return true;
                }

                case JsonArray array when target == typeof(int[]) && key.ItemKey is { } itemKey:
                {
                    var numbers = new int[array.Count];
                    for (var i = 0; i < array.Count; i++)
                    {
                        if (array[i] is not JsonObject { Count: 1 } item || item[itemKey] is not JsonValue n || n.GetValueKind() != JsonValueKind.Number || !n.TryGetValue(out numbers[i]))
                            return Gap($"{at}[{i}]", $"{array[i]?.ToJsonString() ?? "null"} isn't {{ \"{itemKey}\": <number> }}");
                    }

                    value = numbers;
                    return true;
                }

                case JsonArray array when target.IsArray && IsRecord(target.GetElementType()!):
                {
                    var recordType = target.GetElementType()!;
                    var records = Array.CreateInstance(recordType, array.Count);
                    var ok = true;
                    for (var i = 0; i < array.Count; i++)
                    {
                        if (array[i] is not JsonObject item)
                            ok = Gap($"{at}[{i}]", "isn't a JSON object");
                        else if (TryReadRecord(item, recordType, $"{at}[{i}]", out var record))
                            records.SetValue(record, i);
                        else
                            ok = false;
                    }

                    if (ok && records is BlockGroup[] groups)
                    {
                        foreach (var group in groups)
                        {
                            if (Guid.TryParse(group.Key, out var groupKey))
                                _groups[groupKey] = group;
                        }
                    }

                    value = records;
                    return ok;
                }

                case JsonObject obj when IsRecord(target):
                    return TryReadRecord(obj, target, at, out value);

                default:
                    return Gap(at, $"{node.ToJsonString()} doesn't fit the typed setting ({target.Name})");
            }
        }

        private bool TryReadRecord(JsonObject json, Type type, string at, out object? record)
        {
            record = null;
            if (ReadSettings(json, type, at) is not { } values)
                return false;

            record = Activator.CreateInstance(type)!;
            foreach (var (property, value) in values)
                property.SetValue(record, value);
            return true;
        }

        private bool Gap(string at, string why)
        {
            Gaps.Add($"{at}: {why}");
            return false;
        }

        private static bool IsRecord(Type type) => type.IsClass && type != typeof(string) && BlockConfiguration.Settings(type, BlockEditor.Grid).Count > 0;

        private static bool IsNullable(PropertyInfo property) =>
            Nullable.GetUnderlyingType(property.PropertyType) is not null
            || (!property.PropertyType.IsValueType && new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable);
    }

    /// <summary>
    /// Writes the settings as C#: an override per base setting that differs from the base's default, and a
    /// <c>new() { ... }</c> per record, setting what differs from the record's defaults. Names are fully qualified;
    /// <see cref="TypeNameSimplifier"/> shortens them with the rest of the output.
    /// </summary>
    private sealed class Renderer(BlockEditor editor, string nl)
    {
        private const string Indent = "    ";
        private readonly Dictionary<BlockGroup, string> _groupFields = [];

        public string Members(Type typedBase, IReadOnlyDictionary<PropertyInfo, object?> values, object defaults)
        {
            var code = new StringBuilder();
            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in values.Values.OfType<BlockGroup[]>().SelectMany(g => g).Distinct())
            {
                var stem = CSharp.ToPascalIdentifier(group.Name) + "Group";
                var name = stem;
                for (var i = 2; !usedNames.Add(name); i++)
                    name = $"{stem}{i}";

                code.Append(Indent).Append("private static readonly global::").Append(typeof(BlockGroup).FullName).Append(' ').Append(name)
                    .Append(" = ").Append(Record(group, Indent)).Append(';').Append(nl);
                _groupFields[group] = name;
            }

            var members = new List<string>();
            foreach (var (property, _) in BlockConfiguration.Settings(typedBase, editor))
            {
                var value = values[property];
                if (Same(value, property.GetValue(defaults)))
                    continue;

                var literal = Literal(value, Indent);
                var declaration = $"{Indent}public override {TypeName(property)} {property.Name} =>";
                members.Add(literal.Contains('\n') ? $"{declaration}{nl}{Indent}{literal};" : $"{declaration} {literal};");
            }

            // Multi-line members get a blank line around them; one-liners stay together.
            for (var i = 0; i < members.Count; i++)
            {
                if (code.Length > 0 && (i == 0 || members[i].Contains('\n') || members[i - 1].Contains('\n')))
                    code.Append(nl);
                code.Append(members[i]).Append(nl);
            }

            return code.ToString();
        }

        private string Literal(object? value, string indent) => value switch
        {
            null => "null",
            string s => CSharp.Literal(s),
            bool b => CSharp.Literal(b),
            int n => n.ToString(CultureInfo.InvariantCulture),
            OverlaySize size => $"global::{typeof(OverlaySize).FullName}.{size}",
            Type type => $"typeof(global::{type.FullName})",
            BlockGroup group when _groupFields.TryGetValue(group, out var field) => field,
            int[] numbers => $"[{string.Join(", ", numbers.Select(n => n.ToString(CultureInfo.InvariantCulture)))}]",
            BlockGroup[] groups => $"[{string.Join(", ", groups.Select(g => _groupFields[g]))}]",
            Array { Length: 0 } => "[]",
            Array records => MultiLineArray(records, indent),
            _ => Record(value, indent)
        };

        private string MultiLineArray(Array records, string indent)
        {
            var inner = indent + Indent;
            var code = new StringBuilder("[").Append(nl);
            foreach (var record in records)
                code.Append(inner).Append(Literal(record, inner)).Append(',').Append(nl);
            return code.Append(indent).Append(']').ToString();
        }

        // new() { A = 1 } for up to two settings, otherwise one per line.
        private string Record(object record, string indent)
        {
            var type = record.GetType();
            var defaults = Activator.CreateInstance(type);
            var inner = indent + Indent;
            var settings = BlockConfiguration.Settings(type, editor)
                .Select(s => (s.Property.Name, Value: s.Property.GetValue(record), Default: s.Property.GetValue(defaults)))
                .Where(s => !Same(s.Value, s.Default))
                .Select(s => (s.Name, Literal: Literal(s.Value, inner)))
                .ToList();

            if (settings.Count == 0)
                return "new()";
            if (settings.Count <= 2 && settings.All(s => !s.Literal.Contains('\n')))
                return $"new() {{ {string.Join(", ", settings.Select(s => $"{s.Name} = {s.Literal}"))} }}";

            var code = new StringBuilder("new()").Append(nl).Append(indent).Append('{').Append(nl);
            foreach (var (name, literal) in settings)
            {
                code.Append(inner).Append(name).Append(" =");
                code.Append(literal.Contains('\n') ? nl + inner : " ").Append(literal).Append(',').Append(nl);
            }

            return code.Append(indent).Append('}').ToString();
        }

        private static bool Same(object? value, object? @default) => (value, @default) switch
        {
            (null, null) => true,
            (Array a, Array b) => a.Length == 0 && b.Length == 0,
            _ => Equals(value, @default)
        };

        private static string TypeName(PropertyInfo property) =>
            TypeName(property.PropertyType, new NullabilityInfoContext().Create(property));

        private static string TypeName(Type type, NullabilityInfo nullability)
        {
            if (Nullable.GetUnderlyingType(type) is { } underlying)
                return Keyword(underlying) + "?";

            var name = type.IsArray ? TypeName(type.GetElementType()!, nullability.ElementType!) + "[]" : Keyword(type);
            return nullability.ReadState == NullabilityState.Nullable ? name + "?" : name;
        }

        private static string Keyword(Type type) =>
            type == typeof(string) ? "string" : type == typeof(bool) ? "bool" : type == typeof(int) ? "int" : $"global::{type.FullName}";
    }
}
