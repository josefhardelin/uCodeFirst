using uCodeFirst.Attributes;
using uCodeFirst.Configuration;
using uCodeFirst.Discovery;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Strings;

namespace uCodeFirst.Sync;

internal sealed class MediaTypeSyncEngine
{
    private readonly IMediaTypeService _mediaTypeService;
    private readonly IShortStringHelper _shortStringHelper;
    private readonly ILogger<MediaTypeSyncEngine> _logger;

    public MediaTypeSyncEngine(
        IMediaTypeService mediaTypeService,
        IShortStringHelper shortStringHelper,
        ILogger<MediaTypeSyncEngine> logger)
    {
        _mediaTypeService = mediaTypeService;
        _shortStringHelper = shortStringHelper;
        _logger = logger;
    }

    // Like ContentTypeSyncEngine: diff first, save only what differs.
    public async Task SyncAsync(
        IReadOnlyList<MediaTypeDefinition> definitions,
        Dictionary<Guid, IDataType> dataTypeByKey,
        CodeFirstStrategy strategy,
        CancellationToken ct = default)
    {
        var aliasByKey = AliasByKey(definitions);
        var folders = new FolderResolver<IMediaType>(_mediaTypeService, "mediafolder", _logger);

        // Pass 1: create/update all media types
        foreach (var def in definitions)
        {
            using var _ = SyncProfiler.Measure("mediaType.pass1 per type", def.Alias);
            var existing = await SyncProfiler.MeasureAsync("mediaType.db get", def.Alias, () => _mediaTypeService.GetAsync(def.Key));
            if (existing is null)
            {
                await CreateAsync(def, dataTypeByKey, folders);
                continue;
            }

            await EnsureParentUnchangedAsync(existing, def);

            var layout = SyncProfiler.Measure("mediaType.layout resolve", def.Alias, () => ContentTypeLayout.Resolve(def.Properties, def.GroupDeclarations, existing));
            var changes = SyncProfiler.Measure("mediaType.diff core", def.Alias, () => DiffCore(existing, def, layout, folders, strategy, plan: null));
            if (changes.Count == 0)
            {
                _logger.LogDebug("Media type '{Alias}' is unchanged.", def.Alias);
                continue;
            }

            using (SyncProfiler.Measure("mediaType.apply core", def.Alias))
                ApplyCore(existing, def, layout, dataTypeByKey, folders, strategy);
            await SaveAsync(existing, def, changes);
        }

        // Pass 2: wire AllowedChildren
        foreach (var def in definitions)
        {
            if (def.AllowedChildTypes.Count == 0)
                continue;

            var mediaType = await SyncProfiler.MeasureAsync("mediaType.db get", def.Alias, () => _mediaTypeService.GetAsync(def.Key));
            if (mediaType is null)
                continue;

            var changes = DiffAllowedChildren(mediaType, def, aliasByKey);
            if (changes.Count == 0)
                continue;

            mediaType.AllowedContentTypes = BuildAllowedChildren(def, aliasByKey);
            await SaveAsync(mediaType, def, changes);
        }

        // Pass 3: wire external compositions (add-only — see DiffCompositions)
        foreach (var def in definitions)
        {
            if (def.CompositionKeys.Count == 0)
                continue;

            var mediaType = await SyncProfiler.MeasureAsync("mediaType.db get", def.Alias, () => _mediaTypeService.GetAsync(def.Key));
            if (mediaType is null)
                continue;

            var changes = DiffCompositions(mediaType, def);
            if (changes.Count == 0)
                continue;

            foreach (var compositionKey in def.CompositionKeys)
            {
                var composition = await SyncProfiler.MeasureAsync("mediaType.db get", compositionKey.ToString(), () => _mediaTypeService.GetAsync(compositionKey));
                if (composition is null)
                    _logger.LogWarning("Composition media type '{Key}' not found — skipping for '{Alias}'.", compositionKey, def.Alias);
                else
                    mediaType.AddContentType(composition);
            }

            await SaveAsync(mediaType, def, changes);
        }
    }

    // Read-only preview of what SyncAsync would do — no writes. Only media types that actually differ are
    // listed under ToUpdate, with their differences.
    public async Task<TypeSyncPlan> PlanAsync(
        IReadOnlyList<MediaTypeDefinition> definitions,
        CodeFirstStrategy strategy,
        CancellationToken ct = default)
    {
        var plan = new TypeSyncPlan();
        var aliasByKey = AliasByKey(definitions);
        var folders = new FolderResolver<IMediaType>(_mediaTypeService, "mediafolder", _logger);

        foreach (var def in definitions)
        {
            using var _ = SyncProfiler.Measure("mediaType.plan per type", def.Alias);

            var existing = await SyncProfiler.MeasureAsync("mediaType.db get", def.Alias, () => _mediaTypeService.GetAsync(def.Key));
            if (existing is null)
            {
                plan.ToCreate.Add(new PlanItem(def.Alias, def.Key));
                continue;
            }

            var layout = SyncProfiler.Measure("mediaType.layout resolve", def.Alias, () => ContentTypeLayout.Resolve(def.Properties, def.GroupDeclarations, existing));
            var changes = SyncProfiler.Measure("mediaType.diff core", def.Alias, () => DiffCore(existing, def, layout, folders, strategy, plan));
            changes.AddRange(DiffAllowedChildren(existing, def, aliasByKey));
            changes.AddRange(DiffCompositions(existing, def));

            if (changes.Count > 0)
                plan.ToUpdate.Add(new PlanItem(def.Alias, def.Key, changes));
        }

        return plan;
    }

    // ---- Diff ----------------------------------------------------------------------------------------

    private static List<string> DiffCore(
        IMediaType existing,
        MediaTypeDefinition def,
        ContentTypeLayout layout,
        FolderResolver<IMediaType> folders,
        CodeFirstStrategy strategy,
        TypeSyncPlan? plan)
    {
        var changes = new List<string>();

        Compare(changes, "alias", existing.Alias, def.Alias);
        Compare(changes, "name", existing.Name, def.Name);
        Compare(changes, "icon", existing.Icon, BuildIconString(def.Icon, def.Color));
        Compare(changes, "description", existing.Description ?? "", def.Description ?? "");
        Compare(changes, "allowed at root", existing.AllowedAsRoot, def.AllowedAtRoot);
        Compare(changes, "list view", existing.ListView, ListView(def));

        // A media type inheriting a built-in parent lives under that parent, not in a folder.
        if (def.ParentKey is null)
        {
            var targetParentId = folders.TryResolve(def.Folder);
            if (targetParentId is null)
                changes.Add($"folder: create '{def.Folder}' and move there");
            else if (existing.ParentId != targetParentId)
                changes.Add($"folder: move to '{def.Folder ?? "(root)"}'");
        }

        layout.DiffContainers(existing, changes);
        layout.DiffProperties(existing, def.Properties, changes);

        if (strategy == CodeFirstStrategy.Destructive)
            layout.DiffStale(existing, def.Properties, def.Alias, plan, changes);

        return changes;
    }

    private static List<string> DiffAllowedChildren(IMediaType existing, MediaTypeDefinition def, Dictionary<Guid, string> aliasByKey)
    {
        if (def.AllowedChildTypes.Count == 0)
            return [];

        var current = (existing.AllowedContentTypes ?? []).OrderBy(s => s.SortOrder).Select(s => (s.Key, s.SortOrder)).ToList();
        var target = BuildAllowedChildren(def, aliasByKey).Select(s => (s.Key, s.SortOrder)).ToList();

        return current.SequenceEqual(target)
            ? []
            : [$"allowed children: [{string.Join(", ", current.Select(c => aliasByKey.GetValueOrDefault(c.Key, c.Key.ToString())))}] → [{string.Join(", ", target.Select(t => aliasByKey.GetValueOrDefault(t.Key, t.Key.ToString())))}]"];
    }

    // Media type compositions point at external (built-in) types by GUID, so sync only ever adds them —
    // there's no scanned set of "managed" composition keys to safely remove stale ones against.
    private static List<string> DiffCompositions(IMediaType existing, MediaTypeDefinition def)
    {
        var current = existing.ContentTypeComposition.Select(c => c.Key).ToHashSet();
        return def.CompositionKeys
            .Where(key => !current.Contains(key))
            .Select(key => $"add composition '{key}'")
            .ToList();
    }

    private static void Compare<T>(List<string> changes, string field, T current, T target)
    {
        if (!EqualityComparer<T>.Default.Equals(current, target))
            changes.Add($"{field} '{current}' → '{target}'");
    }

    // ---- Apply ---------------------------------------------------------------------------------------

    private async Task CreateAsync(MediaTypeDefinition def, Dictionary<Guid, IDataType> dataTypeByKey, FolderResolver<IMediaType> folders)
    {
        MediaType mediaType;

        if (def.ParentKey is { } parentKey)
        {
            var parentType = await SyncProfiler.MeasureAsync("mediaType.db get", parentKey.ToString(), () => _mediaTypeService.GetAsync(parentKey));
            if (parentType is null)
            {
                _logger.LogError("Parent media type '{ParentKey}' for '{Alias}' not found — is Umbraco fully installed? Skipping.", parentKey, def.Alias);
                return;
            }

            mediaType = new MediaType(_shortStringHelper, parentType);
        }
        else
        {
            mediaType = new MediaType(_shortStringHelper, parentId: folders.Ensure(def.Folder) ?? -1);
        }

        mediaType.Key = def.Key;
        mediaType.Alias = def.Alias;
        mediaType.Name = def.Name;
        mediaType.Icon = BuildIconString(def.Icon, def.Color);
        mediaType.Description = def.Description ?? string.Empty;
        mediaType.AllowedAsRoot = def.AllowedAtRoot;
        mediaType.ListView = ListView(def);

        var layout = ContentTypeLayout.Resolve(def.Properties, def.GroupDeclarations, existing: null);
        layout.ApplyContainers(mediaType);
        layout.ApplyProperties(mediaType, def.Properties, dataTypeByKey, _shortStringHelper, _logger, def.ClrType.Name);

        var result = await SyncProfiler.MeasureAsync("mediaType.db create", def.Alias, () => _mediaTypeService.CreateAsync(mediaType, Constants.Security.SuperUserKey));
        if (result.Success)
            _logger.LogInformation("Created media type '{Alias}' ({Key}).", def.Alias, def.Key);
        else
            _logger.LogError("Failed to create media type '{Alias}': {Status}.", def.Alias, result.Result);
    }

    private async Task EnsureParentUnchangedAsync(IMediaType existing, MediaTypeDefinition def)
    {
        if (def.ParentKey is not { } parentKey)
            return;

        var parentType = await SyncProfiler.MeasureAsync("mediaType.db get", parentKey.ToString(), () => _mediaTypeService.GetAsync(parentKey));
        if (parentType is null)
        {
            _logger.LogError("Parent media type '{ParentKey}' for '{Alias}' not found — is Umbraco fully installed?", parentKey, def.Alias);
            return;
        }

        if (existing.ParentId != parentType.Id)
            throw new InvalidOperationException(
                $"Media type '{def.Alias}' is already synced with ParentId {existing.ParentId}, but its code now declares parent '{parentType.Alias}' " +
                $"(id {parentType.Id}). Changing a media type's parent after creation is not supported by sync — fix it manually in the backoffice or delete and recreate it.");
    }

    private void ApplyCore(
        IMediaType existing,
        MediaTypeDefinition def,
        ContentTypeLayout layout,
        Dictionary<Guid, IDataType> dataTypeByKey,
        FolderResolver<IMediaType> folders,
        CodeFirstStrategy strategy)
    {
        existing.Alias = def.Alias;
        existing.Name = def.Name;
        existing.Icon = BuildIconString(def.Icon, def.Color);
        existing.Description = def.Description ?? string.Empty;
        existing.AllowedAsRoot = def.AllowedAtRoot;
        existing.ListView = ListView(def);

        if (def.ParentKey is null && folders.Ensure(def.Folder) is { } targetParentId && existing.ParentId != targetParentId)
            existing.ParentId = targetParentId;

        layout.ApplyContainers(existing);
        layout.ApplyProperties(existing, def.Properties, dataTypeByKey, _shortStringHelper, _logger, def.ClrType.Name);

        if (strategy == CodeFirstStrategy.Destructive)
            layout.ApplyStale(existing, def.Properties, def.Alias, _logger);
    }

    private async Task SaveAsync(IMediaType mediaType, MediaTypeDefinition def, IReadOnlyList<string> changes)
    {
        var result = await SyncProfiler.MeasureAsync("mediaType.db update", def.Alias, () => _mediaTypeService.UpdateAsync(mediaType, Constants.Security.SuperUserKey));
        if (result.Success)
            _logger.LogInformation("Updated media type '{Alias}' ({Key}): {Changes}.", def.Alias, def.Key, string.Join("; ", changes));
        else
            _logger.LogError("Failed to update media type '{Alias}' ({Changes}): {Status}.", def.Alias, string.Join("; ", changes), result.Result);
    }

    private static List<ContentTypeSort> BuildAllowedChildren(MediaTypeDefinition def, Dictionary<Guid, string> aliasByKey)
    {
        var sorts = new List<ContentTypeSort>();

        for (var i = 0; i < def.AllowedChildTypes.Count; i++)
        {
            var childType = def.AllowedChildTypes[i];
            var childAttr = (MediaTypeAttribute?)Attribute.GetCustomAttribute(childType, typeof(MediaTypeAttribute));
            if (childAttr is null)
                continue;

            var alias = aliasByKey.GetValueOrDefault(childAttr.Key, childAttr.Alias ?? DocumentTypeScanner.ToAlias(childType.Name));
            sorts.Add(new ContentTypeSort(childAttr.Key, i, alias));
        }

        return sorts;
    }

    private static Dictionary<Guid, string> AliasByKey(IReadOnlyList<MediaTypeDefinition> definitions) =>
        definitions.GroupBy(d => d.Key).ToDictionary(g => g.Key, g => g.First().Alias);

    private static Guid? ListView(MediaTypeDefinition def) =>
        def.IsContainer ? Constants.DataTypes.Guids.ListViewMediaGuid : null;

    private static string BuildIconString(string? icon, string? color)
    {
        var base_ = icon ?? "icon-picture";
        return color is not null ? $"{base_} {color}" : base_;
    }
}
