using System.Globalization;
using System.Xml.Linq;

namespace uCodeFirst.Importer.USync;

/// <summary>
/// Reads uSync v17 <c>ContentTypes</c>, <c>DataTypes</c>, <c>Dictionary</c> and <c>Templates</c> folders. Files whose root isn't a real item — uSync's
/// <c>&lt;Empty Change="Delete|Rename" /&gt;</c> markers — are skipped.
/// </summary>
internal static class USyncReader
{
    /// <summary>The folder holding <c>ContentTypes/</c>: <paramref name="folder"/> itself or its <c>v17/</c>; null when neither does.</summary>
    public static string? FindExportFolder(string folder) =>
        new[] { folder, Path.Combine(folder, "v17") }.FirstOrDefault(f => Directory.Exists(Path.Combine(f, "ContentTypes")));

    public static ImportSource ReadExport(string folder) => new(
        ContentTypes: ReadContentTypes(Path.Combine(folder, "ContentTypes")),
        DataTypes: ReadDataTypes(Path.Combine(folder, "DataTypes")),
        DictionaryItems: ReadDictionaryItems(Path.Combine(folder, "Dictionary")),
        Templates: ReadTemplates(Path.Combine(folder, "Templates")),
        MediaTypeAliases: ReadAliases(Path.Combine(folder, "MediaTypes"), "MediaType"),
        MemberTypeAliases: ReadAliases(Path.Combine(folder, "MemberTypes"), "MemberType"),
        Warnings: []);

    public static IReadOnlyList<USyncContentType> ReadContentTypes(string folder) =>
        Load(folder, "ContentType").Select(x => ParseContentType(x.Root, x.File)).ToList();

    public static IReadOnlyList<USyncDataType> ReadDataTypes(string folder) =>
        Load(folder, "DataType").Select(x => ParseDataType(x.Root, x.File)).ToList();

    /// <summary>Empty when the export has no <c>Dictionary</c> folder.</summary>
    public static IReadOnlyList<USyncDictionaryItem> ReadDictionaryItems(string folder) =>
        Directory.Exists(folder)
            ? Load(folder, "Dictionary").Select(x => new USyncDictionaryItem(
                Key: Guid.Parse(Attr(x.Root, "Key")),
                ItemKey: Attr(x.Root, "Alias"),
                ParentItemKey: Text(x.Root.Element("Info")?.Element("Parent")),
                SourceFile: x.File)).ToList()
            : [];

    /// <summary>Empty when the export has no <c>Templates</c> folder.</summary>
    public static IReadOnlyList<USyncTemplate> ReadTemplates(string folder) =>
        Directory.Exists(folder)
            ? Load(folder, "Template").Select(x => new USyncTemplate(
                Key: Guid.Parse(Attr(x.Root, "Key")),
                Alias: Attr(x.Root, "Alias"),
                Name: Text(x.Root.Element("Name")) ?? Attr(x.Root, "Alias"),
                ParentAlias: Text(x.Root.Element("Parent")),
                SourceFile: x.File)).ToList()
            : [];

    /// <summary>The aliases of the items in a uSync folder (e.g. <c>MediaTypes</c>); empty when the export doesn't have it.</summary>
    public static ISet<string> ReadAliases(string folder, string rootName) =>
        Directory.Exists(folder)
            ? Load(folder, rootName).Select(x => Attr(x.Root, "Alias")).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<(XElement Root, string File)> Load(string folder, string rootName)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"uSync folder not found: {folder}");

        foreach (var file in Directory.EnumerateFiles(folder, "*.config").Order(StringComparer.Ordinal))
        {
            var root = XDocument.Load(file).Root;
            if (root?.Name.LocalName == rootName)
                yield return (root, file);
        }
    }

    internal static USyncContentType ParseContentType(XElement root, string file)
    {
        var info = root.Element("Info") ?? throw new InvalidDataException($"{file}: missing <Info>.");
        var cleanup = info.Element("HistoryCleanup");

        return new USyncContentType(
            Key: Guid.Parse(Attr(root, "Key")),
            Alias: Attr(root, "Alias"),
            Name: Text(info.Element("Name")) ?? Attr(root, "Alias"),
            Icon: Text(info.Element("Icon")),
            Description: Text(info.Element("Description")),
            AllowAtRoot: Bool(info.Element("AllowAtRoot")),
            ListView: Guid.TryParse(Text(info.Element("ListView")), out var listView) ? listView : Guid.Empty,
            Variations: Text(info.Element("Variations")) ?? "Nothing",
            IsElement: Bool(info.Element("IsElement")),
            PreventCleanup: Bool(cleanup?.Element("PreventCleanup")),
            KeepAllVersionsNewerThanDays: Int(cleanup?.Element("KeepAllVersionsNewerThanDays")),
            KeepLatestVersionPerDayForDays: Int(cleanup?.Element("KeepLatestVersionPerDayForDays")),
            Folder: Text(info.Element("Folder")),
            Compositions: info.Element("Compositions")?.Elements("Composition")
                .Select(c => new USyncReference(Guid.Parse(Attr(c, "Key")), c.Value.Trim()))
                .ToList() ?? [],
            DefaultTemplate: Text(info.Element("DefaultTemplate")),
            AllowedTemplates: info.Element("AllowedTemplates")?.Elements("Template")
                .Select(t => t.Value.Trim())
                .ToList() ?? [],
            AllowedChildren: root.Element("Structure")?.Elements()
                .Select(c => new USyncStructureEntry(
                    Guid.Parse(Attr(c, "Key")),
                    c.Value.Trim(),
                    int.TryParse(c.Attribute("SortOrder")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sort) ? sort : 0))
                .OrderBy(c => c.SortOrder)
                .ToList() ?? [],
            Properties: root.Element("GenericProperties")?.Elements("GenericProperty")
                .Select(ParseProperty)
                .ToList() ?? [],
            Containers: root.Element("Tabs")?.Elements("Tab")
                .Select(t => new USyncContainer(
                    Key: Guid.TryParse(Text(t.Element("Key")), out var key) ? key : Guid.Empty,
                    Name: Text(t.Element("Caption")) ?? "",
                    Alias: Text(t.Element("Alias")) ?? "",
                    IsTab: string.Equals(Text(t.Element("Type")), "Tab", StringComparison.OrdinalIgnoreCase),
                    SortOrder: Int(t.Element("SortOrder")) ?? 0))
                .ToList() ?? [],
            SourceFile: file);
    }

    private static USyncProperty ParseProperty(XElement p) => new(
        Key: Guid.TryParse(Text(p.Element("Key")), out var key) ? key : Guid.Empty,
        Name: Text(p.Element("Name")) ?? "",
        Alias: Text(p.Element("Alias")) ?? "",
        DataTypeKey: Guid.TryParse(Text(p.Element("Definition")), out var dataType) ? dataType : Guid.Empty,
        EditorAlias: Text(p.Element("Type")) ?? "",
        Mandatory: Bool(p.Element("Mandatory")),
        ValidationRegex: Text(p.Element("Validation")),
        Description: Text(p.Element("Description")),
        SortOrder: Int(p.Element("SortOrder")) ?? 0,
        ContainerAlias: p.Element("Tab")?.Attribute("Alias")?.Value is { Length: > 0 } containerAlias ? containerAlias : null,
        Variations: Text(p.Element("Variations")) ?? "Nothing",
        MandatoryMessage: Text(p.Element("MandatoryMessage")),
        ValidationRegexMessage: Text(p.Element("ValidationRegExpMessage")),
        LabelOnTop: Bool(p.Element("LabelOnTop")));

    internal static USyncDataType ParseDataType(XElement root, string file)
    {
        var info = root.Element("Info") ?? throw new InvalidDataException($"{file}: missing <Info>.");
        return new USyncDataType(
            Key: Guid.Parse(Attr(root, "Key")),
            Name: Text(info.Element("Name")) ?? Attr(root, "Alias"),
            EditorAlias: Text(info.Element("EditorAlias")) ?? "",
            EditorUiAlias: Text(info.Element("EditorUIAlias")),
            ConfigJson: Text(root.Element("Config")) ?? "{}",
            SourceFile: file);
    }

    private static string Attr(XElement element, string name) =>
        element.Attribute(name)?.Value ?? throw new InvalidDataException($"<{element.Name}> has no {name} attribute.");

    // Empty elements and empty CDATA both read as null: uSync writes "" for "not set".
    private static string? Text(XElement? element) => string.IsNullOrEmpty(element?.Value) ? null : element.Value;

    private static bool Bool(XElement? element) => string.Equals(element?.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    private static int? Int(XElement? element) =>
        int.TryParse(element?.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
}
