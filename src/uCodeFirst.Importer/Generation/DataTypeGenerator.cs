using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using uCodeFirst.DataTypes;
using uCodeFirst.DataTypes.Bases;
using uCodeFirst.Importer.USync;
using Umbraco.Cms.Core.Serialization;
using Umbraco.Cms.Infrastructure.Serialization;

namespace uCodeFirst.Importer.Generation;

/// <param name="Source">The uSync data type.</param>
/// <param name="ClassName">The generated attribute class, e.g. <c>ImageDAMPickerDataType</c>.</param>
/// <param name="TypedBase">The uCodeFirst base it derives from, when it reproduces the uSync configuration exactly; null for <see cref="PassThroughDataType"/>.</param>
/// <param name="Code">The generated file's contents.</param>
/// <param name="Gaps">For a Block List/Grid left pass-through: what in its configuration the typed base can't express, one line each.</param>
internal sealed record GeneratedDataType(USyncDataType Source, string ClassName, Type? TypedBase, string Code, IReadOnlyList<string> Gaps);

/// <summary>
/// Turns uSync data types into <c>[DataType]</c> attribute classes keyed by the same GUID. A data type whose
/// editor, UI and configuration are exactly what one of uCodeFirst's ready-made editors produces by default
/// derives from that editor's typed base (<c>TextStringDataType</c>, ...), and a Block List/Grid whose configuration
/// the typed block base can express becomes a subclass of it (<see cref="BlockDataTypeGenerator"/>); everything
/// else — package editors, any other non-default configuration — becomes a <see cref="PassThroughDataType"/>
/// carrying the uSync configuration verbatim. Either way, sync finds nothing to change in the data type afterwards.
/// </summary>
internal sealed class DataTypeGenerator
{
    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // The serializer DataTypeSyncEngine compares configurations with, so "matches" means what sync means by it.
    private readonly IConfigurationEditorJsonSerializer _serializer =
        new SystemTextConfigurationEditorJsonSerializer(new DefaultJsonSerializerEncoderFactory());

    private readonly IReadOnlyList<DataTypeBase> _readyMadeEditors = typeof(DataTypeBase).Assembly.GetTypes()
        .Where(t => t.Namespace == "uCodeFirst.DataTypes"
            && t is { IsAbstract: false, BaseType: { IsAbstract: true, Namespace: "uCodeFirst.DataTypes.Bases" } }
            && t.BaseType != typeof(PassThroughDataType)
            && typeof(DataTypeBase).IsAssignableFrom(t)
            && t.GetConstructor(Type.EmptyTypes) is not null)
        .OrderBy(t => t.Name, StringComparer.Ordinal)
        .Select(t => (DataTypeBase)Activator.CreateInstance(t)!)
        .ToList();

    private readonly string _namespace;
    private readonly string _newLine;
    private readonly BlockDataTypeGenerator _blocks;

    /// <param name="namespace">Namespace of the generated classes.</param>
    /// <param name="newLine">Line ending for the generated code.</param>
    /// <param name="elementClasses">Element type key → the full name of its model class, for the blocks of a typed Block List/Grid.</param>
    public DataTypeGenerator(string @namespace, string newLine = "\n", IReadOnlyDictionary<Guid, string>? elementClasses = null)
    {
        _namespace = @namespace;
        _newLine = newLine;
        _blocks = new BlockDataTypeGenerator(elementClasses ?? new Dictionary<Guid, string>(), _serializer, newLine);
    }

    public IReadOnlyList<GeneratedDataType> Generate(IEnumerable<USyncDataType> dataTypes)
    {
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<GeneratedDataType>();

        foreach (var dataType in dataTypes.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Key))
        {
            var className = UniqueClassName(dataType.Name, usedNames);
            var block = _blocks.Generate(dataType);
            var typedBase = block is not null ? block.Base : FindTypedBase(dataType);
            result.Add(new GeneratedDataType(dataType, className, typedBase, Render(dataType, className, typedBase, block), block?.Gaps ?? []));
        }

        return result;
    }

    private static string UniqueClassName(string dataTypeName, HashSet<string> usedNames)
    {
        var stem = CSharp.ToPascalIdentifier(dataTypeName);
        if (!stem.EndsWith("DataType", StringComparison.Ordinal))
            stem += "DataType";

        // Case-insensitive: the class name is also the file name, and file systems often ignore case.
        var name = stem;
        for (var i = 2; !usedNames.Add(name); i++)
            name = $"{stem}{i}";
        return name;
    }

    internal Type? FindTypedBase(USyncDataType dataType)
    {
        JsonNode? expected;
        try
        {
            expected = JsonNode.Parse(dataType.ConfigJson);
        }
        catch (JsonException)
        {
            return null;
        }

        foreach (var editor in _readyMadeEditors)
        {
            Sync.EditorRecipe recipe;
            try
            {
                recipe = editor.BuildRecipe(dataType.Key, dataType.Name);
            }
            catch (Exception)
            {
                continue;
            }

            if (recipe.EditorAlias != dataType.EditorAlias || (recipe.EditorUiAlias ?? "") != (dataType.EditorUiAlias ?? ""))
                continue;

            var produced = JsonNode.Parse(_serializer.Serialize(recipe.ConfigData));
            if (JsonNode.DeepEquals(produced, expected))
                return editor.GetType().BaseType;
        }

        return null;
    }

    private string Render(USyncDataType dataType, string className, Type? typedBase, TypedBlockEditor? block)
    {
        var nl = _newLine;
        var code = new StringBuilder();
        code.Append("// Imported by uCodeFirst.Importer from ").Append(Path.GetFileName(dataType.SourceFile)).Append(nl);
        code.Append("// This file is now the data type's source of truth. Re-running the importer overwrites it.").Append(nl);
        if (block is { Gaps.Count: > 0 })
        {
            code.Append("// Raw configuration, not a typed ").Append(dataType.EditorAlias == "Umbraco.BlockGrid" ? nameof(BlockGridDataType) : nameof(BlockListDataType))
                .Append(": the typed base can't express all of it yet —").Append(nl);
            foreach (var gap in block.Gaps)
                code.Append("//   ").Append(gap).Append(nl);
        }

        code.Append("#nullable enable").Append(nl);
        code.Append("using uCodeFirst.Attributes;").Append(nl).Append(nl);
        code.Append("namespace ").Append(_namespace).Append(';').Append(nl).Append(nl);

        code.Append("[DataType(").Append(CSharp.Literal(dataType.Name)).Append(", Guid = \"").Append(dataType.Key.ToString("D")).Append("\")]").Append(nl);

        if (typedBase is not null)
        {
            code.Append("public sealed class ").Append(className).Append(" : global::").Append(typedBase.FullName).Append(nl);
            code.Append('{').Append(nl).Append(block?.Members ?? "").Append('}').Append(nl);
            return code.ToString();
        }

        code.Append("public sealed class ").Append(className).Append(" : global::").Append(typeof(PassThroughDataType).FullName).Append(nl);
        code.Append('{').Append(nl);
        code.Append("    public override string EditorAlias => ").Append(CSharp.Literal(dataType.EditorAlias)).Append(';').Append(nl);
        code.Append("    public override string EditorUiAlias => ").Append(CSharp.Literal(dataType.EditorUiAlias ?? "")).Append(';').Append(nl);

        var configuration = PrettyConfiguration(dataType.ConfigJson);
        if (configuration is not null)
        {
            code.Append(nl);
            code.Append("    public override string? Configuration => ")
                .Append(CSharp.RawStringLiteral(configuration, "        ", nl))
                .Append(';').Append(nl);
        }

        code.Append('}').Append(nl);
        return code.ToString();
    }

    // Re-indented for readability (sync compares configurations as JSON, not text); null for an empty object.
    private static string? PrettyConfiguration(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return json;
        }

        if (node is JsonObject { Count: 0 })
            return null;

        return node?.ToJsonString(PrettyJson) ?? json;
    }
}
