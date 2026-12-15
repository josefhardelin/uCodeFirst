namespace uCodeFirst.Importer.USync;

/// <summary>A content type (document or element type) as exported by uSync v17 into <c>ContentTypes/*.config</c>.</summary>
internal sealed record USyncContentType(
    Guid Key,
    string Alias,
    string Name,
    string? Icon,
    string? Description,
    bool AllowAtRoot,
    Guid ListView,
    string Variations,
    bool IsElement,
    bool PreventCleanup,
    int? KeepAllVersionsNewerThanDays,
    int? KeepLatestVersionPerDayForDays,
    string? Folder,
    IReadOnlyList<USyncReference> Compositions,
    string? DefaultTemplate,
    IReadOnlyList<string> AllowedTemplates,
    IReadOnlyList<USyncStructureEntry> AllowedChildren,
    IReadOnlyList<USyncProperty> Properties,
    IReadOnlyList<USyncContainer> Containers,
    string SourceFile)
{
    public bool VariesByCulture => Variations.Contains("Culture", StringComparison.OrdinalIgnoreCase);

    public USyncContainer? Container(string? alias) =>
        alias is null ? null : Containers.FirstOrDefault(c => string.Equals(c.Alias, alias, StringComparison.OrdinalIgnoreCase));

    /// <summary>The tab a nested group sits in (<c>"sEO"</c> for <c>"sEO/metaTags"</c>); null for a top-level container.</summary>
    public USyncContainer? ParentOf(USyncContainer container)
    {
        var slash = container.Alias.LastIndexOf('/');
        return slash < 0 ? null : Container(container.Alias[..slash]);
    }
}

internal sealed record USyncReference(Guid Key, string Alias);

internal sealed record USyncStructureEntry(Guid Key, string Alias, int SortOrder);

internal sealed record USyncProperty(
    Guid Key,
    string Name,
    string Alias,
    Guid DataTypeKey,
    string EditorAlias,
    bool Mandatory,
    string? ValidationRegex,
    string? Description,
    int SortOrder,
    string? ContainerAlias,
    string Variations,
    string? MandatoryMessage,
    string? ValidationRegexMessage,
    bool LabelOnTop)
{
    public bool VariesByCulture => Variations.Contains("Culture", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A tab or group. Nested groups have a <c>"tab/group"</c> alias.</summary>
internal sealed record USyncContainer(Guid Key, string Name, string Alias, bool IsTab, int SortOrder);

/// <summary>A data type as exported by uSync v17 into <c>DataTypes/*.config</c>.</summary>
internal sealed record USyncDataType(
    Guid Key,
    string Name,
    string EditorAlias,
    string? EditorUiAlias,
    string ConfigJson,
    string SourceFile);

/// <summary>A template as exported by uSync v17 into <c>Templates/*.config</c>. View content isn't read: sync never manages it.</summary>
/// <param name="ParentAlias">The master template's alias; null for a top-level template.</param>
internal sealed record USyncTemplate(Guid Key, string Alias, string Name, string? ParentAlias, string SourceFile);

/// <summary>A dictionary item as exported by uSync v17 into <c>Dictionary/*.config</c>. Translations aren't read: uCodeFirst owns keys and hierarchy only.</summary>
/// <param name="ItemKey">The item's key, e.g. <c>"Sort by"</c>.</param>
/// <param name="ParentItemKey">The parent item's key; null for a root item.</param>
internal sealed record USyncDictionaryItem(Guid Key, string ItemKey, string? ParentItemKey, string SourceFile);
