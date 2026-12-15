using System.Globalization;
using System.Text.Json;
using uCodeFirst.Importer.USync;

namespace uCodeFirst.Importer.Uda;

/// <summary>
/// Reads an Umbraco Deploy export — the <c>*.uda</c> artifacts in <c>umbraco/Deploy/Revision</c> — into the same
/// records <see cref="USyncReader"/> produces, so generation and verification don't care which one the site uses.
/// Deploy refers to other items by UDI (<c>umb://document-type/&lt;guid&gt;</c>) and keeps folders as separate
/// container artifacts, so everything is loaded first and references are resolved by key afterwards.
/// </summary>
internal static class UdaReader
{
    /// <summary>The folder holding the <c>*.uda</c> files under <paramref name="folder"/> (itself, <c>Revision/</c>,
    /// <c>Deploy/Revision/</c> or <c>umbraco/Deploy/Revision/</c>); null when there is none.</summary>
    public static string? FindRevisionFolder(string folder) =>
        new[]
        {
            folder,
            Path.Combine(folder, "Revision"),
            Path.Combine(folder, "Deploy", "Revision"),
            Path.Combine(folder, "umbraco", "Deploy", "Revision"),
        }.FirstOrDefault(f => Directory.Exists(f) && Directory.EnumerateFiles(f, "*.uda").Any());

    public static ImportSource Read(string revisionFolder)
    {
        var artifacts = Directory.EnumerateFiles(revisionFolder, "*.uda")
            .Order(StringComparer.Ordinal)
            .Select(Load)
            .OfType<Artifact>()
            .ToList();
        var byKey = artifacts.ToDictionary(a => a.Key);

        string? AliasOf(string? udi) => Udi(udi) is { } key && byKey.TryGetValue(key, out var a) ? Str(a.Root, "Alias") : null;

        var warnings = new List<string>();
        var versions = artifacts.Select(a => Str(a.Root, "__version")).OfType<string>().Distinct().Order().ToList();
        if (versions.Any(v => Version.TryParse(v, out var parsed) && parsed.Major < 17))
            warnings.Add($"The Deploy export is from Umbraco Deploy {string.Join(", ", versions)}, not 17: data type editors and configurations are imported as they are and may need migrating to their Umbraco 17 equivalents.");

        var dataTypes = artifacts.Where(a => a.EntityType == "data-type")
            .Select(a => new USyncDataType(
                Key: a.Key,
                Name: Str(a.Root, "Name") ?? "",
                EditorAlias: Str(a.Root, "EditorAlias") ?? "",
                EditorUiAlias: Str(a.Root, "EditorUiAlias"),
                ConfigJson: a.Root.TryGetProperty("Configuration", out var config) && config.ValueKind == JsonValueKind.Object ? config.GetRawText() : "{}",
                SourceFile: a.File))
            .ToList();
        var editorByDataType = dataTypes.ToDictionary(d => d.Key, d => d.EditorAlias);

        var contentTypes = artifacts.Where(a => a.EntityType == "document-type")
            .Select(a => ParseContentType(a, byKey, editorByDataType, AliasOf, warnings))
            .ToList();

        var dictionaryItems = artifacts.Where(a => a.EntityType == "dictionary-item").ToList();
        var itemKeyByKey = dictionaryItems.ToDictionary(a => a.Key, a => Str(a.Root, "ItemKey") ?? "");

        return new ImportSource(
            ContentTypes: contentTypes,
            DataTypes: dataTypes,
            DictionaryItems: dictionaryItems
                .Select(a => new USyncDictionaryItem(
                    Key: a.Key,
                    ItemKey: itemKeyByKey[a.Key],
                    ParentItemKey: Guid.TryParse(Str(a.Root, "ParentId"), out var parent) && itemKeyByKey.TryGetValue(parent, out var parentItemKey) ? parentItemKey : null,
                    SourceFile: a.File))
                .ToList(),
            Templates: artifacts.Where(a => a.EntityType == "template")
                .Select(a => new USyncTemplate(
                    Key: a.Key,
                    Alias: Str(a.Root, "Alias") ?? "",
                    Name: Str(a.Root, "Name") ?? Str(a.Root, "Alias") ?? "",
                    ParentAlias: AliasOf(Str(a.Root, "MasterTemplate")),
                    SourceFile: a.File))
                .ToList(),
            MediaTypeAliases: Aliases(artifacts, "media-type"),
            MemberTypeAliases: Aliases(artifacts, "member-type"),
            Warnings: warnings);
    }

    private static USyncContentType ParseContentType(Artifact a, IReadOnlyDictionary<Guid, Artifact> byKey,
        IReadOnlyDictionary<Guid, string> editorByDataType, Func<string?, string?> aliasOf, List<string> warnings)
    {
        var root = a.Root;
        var alias = Str(root, "Alias") ?? "";
        var permissions = Obj(root, "Permissions");
        var cleanup = Obj(root, "HistoryCleanup");

        if (Bool(root, "IsContainer"))
            warnings.Add($"{alias}: is a list view (IsContainer) in Deploy; Umbraco 17 configures collections differently, so it isn't imported — set it up again.");

        List<USyncReference> References(JsonElement? parent, string name) =>
            Array(parent, name)
                .Select(e => e.GetString())
                .Select(udi => (Key: Udi(udi), Alias: aliasOf(udi)))
                .Where(r => r.Key is not null)
                .Select(r => new USyncReference(r.Key!.Value, r.Alias ?? ""))
                .ToList();

        var groups = Array(root, "PropertyGroups").ToList();
        var properties = groups
            .SelectMany(g => Array(g, "PropertyTypes").Select(p => (Property: p, Container: Str(g, "Alias"))))
            .Concat(Array(root, "PropertyTypes").Select(p => (Property: p, Container: (string?)null)))
            .Select(x =>
            {
                var dataTypeKey = Udi(Str(x.Property, "DataType")) ?? Guid.Empty;
                return new USyncProperty(
                    Key: Guid.TryParse(Str(x.Property, "Key"), out var key) ? key : Guid.Empty,
                    Name: Str(x.Property, "Name") ?? "",
                    Alias: Str(x.Property, "Alias") ?? "",
                    DataTypeKey: dataTypeKey,
                    EditorAlias: editorByDataType.GetValueOrDefault(dataTypeKey, ""),
                    Mandatory: Bool(x.Property, "Mandatory"),
                    ValidationRegex: Str(x.Property, "Validation"),
                    Description: Str(x.Property, "Description"),
                    SortOrder: Int(x.Property, "SortOrder") ?? 0,
                    ContainerAlias: x.Container,
                    Variations: Variations(x.Property),
                    MandatoryMessage: Str(x.Property, "MandatoryMessage"),
                    ValidationRegexMessage: Str(x.Property, "ValidationMessage"),
                    LabelOnTop: Bool(x.Property, "LabelOnTop"));
            })
            .ToList();

        return new USyncContentType(
            Key: a.Key,
            Alias: alias,
            Name: Str(root, "Name") ?? alias,
            Icon: Str(root, "Icon"),
            Description: Str(root, "Description"),
            AllowAtRoot: Bool(permissions, "AllowedAtRoot"),
            ListView: Guid.Empty,
            Variations: Variations(root),
            IsElement: Bool(permissions, "IsElementType"),
            PreventCleanup: Bool(cleanup, "PreventCleanup"),
            KeepAllVersionsNewerThanDays: Int(cleanup, "KeepAllVersionsNewerThanDays"),
            KeepLatestVersionPerDayForDays: Int(cleanup, "KeepLatestVersionPerDayForDays"),
            Folder: FolderPath(Str(root, "Parent"), byKey),
            Compositions: References(root, "CompositionContentTypes"),
            DefaultTemplate: aliasOf(Str(root, "DefaultTemplate")),
            AllowedTemplates: Array(root, "AllowedTemplates").Select(t => aliasOf(t.GetString())).OfType<string>().ToList(),
            AllowedChildren: References(permissions, "AllowedChildContentTypes")
                .Select((c, i) => new USyncStructureEntry(c.Key, c.Alias, i))
                .ToList(),
            Properties: properties,
            Containers: groups
                .Select(g => new USyncContainer(
                    Key: Guid.TryParse(Str(g, "Key"), out var key) ? key : Guid.Empty,
                    Name: Str(g, "Name") ?? "",
                    Alias: Str(g, "Alias") ?? "",
                    IsTab: IsTab(g),
                    SortOrder: Int(g, "SortOrder") ?? 0))
                .ToList(),
            SourceFile: a.File);
    }

    // "Pages/Articles": the container artifact's name, then its parents' up to the root.
    private static string? FolderPath(string? parentUdi, IReadOnlyDictionary<Guid, Artifact> byKey)
    {
        var segments = new List<string>();
        var visited = new HashSet<Guid>();
        for (var key = Udi(parentUdi); key is { } k && visited.Add(k) && byKey.TryGetValue(k, out var container) && container.EntityType == "document-type-container";
             key = Udi(Str(container.Root, "Parent")))
        {
            segments.Insert(0, Str(container.Root, "Name") ?? "");
        }

        return segments.Count == 0 ? null : string.Join('/', segments);
    }

    private static ISet<string> Aliases(IEnumerable<Artifact> artifacts, string entityType) =>
        artifacts.Where(a => a.EntityType == entityType)
            .Select(a => Str(a.Root, "Alias"))
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Null for artifacts keyed by a string instead of a GUID (languages, template files): nothing here needs them.
    private static Artifact? Load(string file)
    {
        // Parsed then cloned so the file's document can be disposed; artifacts are small.
        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var root = document.RootElement.Clone();
        var udi = Str(root, "Udi") ?? throw new InvalidDataException($"{file}: no Udi.");
        return Udi(udi) is { } key ? new Artifact(EntityTypeOf(udi), key, root, file) : null;
    }

    // "umb://document-type/0b6c9c07..." → "document-type".
    private static string EntityTypeOf(string udi) =>
        udi.StartsWith("umb://", StringComparison.Ordinal) && udi.IndexOf('/', 6) is var slash and > 0 ? udi[6..slash] : "";

    private static Guid? Udi(string? udi) =>
        udi is not null && udi.LastIndexOf('/') is var slash and >= 0 && Guid.TryParse(udi[(slash + 1)..], out var key) ? key : null;

    // ContentVariation: written as a name or a number (flags: 1 = Culture, 2 = Segment); left out when Nothing.
    private static string Variations(JsonElement element) =>
        !element.TryGetProperty("Variations", out var value) ? "Nothing"
        : value.ValueKind == JsonValueKind.String ? value.GetString() ?? "Nothing"
        : value.TryGetInt32(out var flags) ? flags switch { 1 => "Culture", 2 => "Segment", 3 => "CultureAndSegment", _ => "Nothing" }
        : "Nothing";

    // PropertyGroupType: "Tab"/"Group" or 1/0; left out when Group.
    private static bool IsTab(JsonElement group) =>
        group.TryGetProperty("Type", out var type)
        && (type.ValueKind == JsonValueKind.String
            ? string.Equals(type.GetString(), "Tab", StringComparison.OrdinalIgnoreCase)
            : type.TryGetInt32(out var value) && value == 1);

    private static JsonElement? Obj(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private static IEnumerable<JsonElement> Array(JsonElement? element, string name) =>
        element is { } e && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    // Empty strings read as null, like USyncReader: Deploy writes "" for "not set".
    private static string? Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } s ? s : null;

    private static bool Bool(JsonElement? element, string name) =>
        element is { } e && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static int? Int(JsonElement? element, string name) =>
        element is { } e && e.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number
            : value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed
            : null
            : null;

    private sealed record Artifact(string EntityType, Guid Key, JsonElement Root, string File);
}
