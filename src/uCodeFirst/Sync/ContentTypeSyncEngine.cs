using uCodeFirst.Attributes;
using uCodeFirst.Configuration;
using uCodeFirst.Discovery;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.ContentEditing;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Services.OperationStatus;
using Umbraco.Cms.Core.Strings;

namespace uCodeFirst.Sync;

internal sealed class ContentTypeSyncEngine
{
    private readonly IContentTypeService _contentTypeService;
    private readonly ITemplateService _templateService;
    private readonly IShortStringHelper _shortStringHelper;
    private readonly ILogger<ContentTypeSyncEngine> _logger;

    public ContentTypeSyncEngine(
        IContentTypeService contentTypeService,
        ITemplateService templateService,
        IShortStringHelper shortStringHelper,
        ILogger<ContentTypeSyncEngine> logger)
    {
        _contentTypeService = contentTypeService;
        _templateService = templateService;
        _shortStringHelper = shortStringHelper;
        _logger = logger;
    }

    // Every type is diffed against the database first and only saved when something differs — so an
    // unchanged schema costs no writes (and, on a site that also runs uSync, triggers no re-exports).
    public async Task SyncAsync(
        IReadOnlyList<DocumentTypeDefinition> definitions,
        Dictionary<Guid, IDataType> dataTypeByKey,
        CodeFirstStrategy strategy,
        CancellationToken ct = default)
    {
        var context = new SyncContext(definitions, new FolderResolver<IContentType>(_contentTypeService, "folder", _logger));

        // Pass 1: create/update all types (document types, element types, composition types)
        using (SyncProfiler.Measure("contentType.pass1 (core)"))
        {
            foreach (var def in definitions)
            {
                using var _ = SyncProfiler.Measure("contentType.pass1 per type", def.Alias);

                var existing = await GetAsync(def.Key, def.Alias);
                if (existing is null)
                {
                    await CreateAsync(def, dataTypeByKey, context);
                    continue;
                }

                var layout = ResolveLayout(def, existing);
                List<string> changes;
                using (SyncProfiler.Measure("contentType.diff core", def.Alias))
                    changes = DiffCore(existing, def, layout, context, strategy, plan: null);
                if (changes.Count == 0)
                {
                    _logger.LogDebug("Content type '{Alias}' is unchanged.", def.Alias);
                    continue;
                }

                using (SyncProfiler.Measure("contentType.apply core", def.Alias))
                    await ApplyCoreAsync(existing, def, layout, dataTypeByKey, context, strategy);
                await SaveAsync(existing, def, changes);
            }
        }

        // Pass 2: wire AllowedChildren — after pass 1, so every referenced child type exists.
        using (SyncProfiler.Measure("contentType.pass2 (allowed children)"))
        {
            foreach (var def in definitions)
            {
                if (def.AllowedChildTypes.Count == 0)
                    continue;

                var contentType = await GetAsync(def.Key, def.Alias);
                if (contentType is null)
                    continue;

                List<string> changes;
                using (SyncProfiler.Measure("contentType.diff allowed children", def.Alias))
                    changes = DiffAllowedChildren(contentType, def, context);
                if (changes.Count == 0)
                    continue;

                contentType.AllowedContentTypes = BuildAllowedChildren(def, context);
                await SaveAsync(contentType, def, changes);
            }
        }

        // Pass 3: wire compositions — after pass 1, so every composed type exists.
        using (SyncProfiler.Measure("contentType.pass3 (compositions)"))
        {
            foreach (var def in definitions)
            {
                var contentType = await GetAsync(def.Key, def.Alias);
                if (contentType is null)
                    continue;

                List<string> changes;
                using (SyncProfiler.Measure("contentType.diff compositions", def.Alias))
                    changes = DiffCompositions(contentType, def, context);
                if (changes.Count == 0)
                    continue;

                foreach (var staleKey in StaleCompositionKeys(contentType, def, context))
                    contentType.RemoveContentType(staleKey);

                foreach (var compositionKey in def.CompositionKeys)
                {
                    var composition = await GetAsync(compositionKey, context.Describe(compositionKey));
                    if (composition is not null)
                        contentType.AddContentType(composition);
                }

                await SaveAsync(contentType, def, changes);
            }
        }
    }

    // Read-only preview of what SyncAsync would do — no writes. A type is listed under ToUpdate only if it
    // actually differs from its definition, with the differences spelled out, so an empty plan means the
    // database already matches the code.
    public Task<TypeSyncPlan> PlanAsync(
        IReadOnlyList<DocumentTypeDefinition> definitions,
        CodeFirstStrategy strategy,
        CancellationToken ct = default) =>
        PlanAsync(definitions, strategy, plan: new TypeSyncPlan());

    private async Task<TypeSyncPlan> PlanAsync(IReadOnlyList<DocumentTypeDefinition> definitions, CodeFirstStrategy strategy, TypeSyncPlan plan)
    {
        var context = new SyncContext(definitions, new FolderResolver<IContentType>(_contentTypeService, "folder", _logger));

        foreach (var def in definitions)
        {
            using var _ = SyncProfiler.Measure("contentType.plan per type", def.Alias);

            var existing = await GetAsync(def.Key, def.Alias);
            if (existing is null)
            {
                plan.ToCreate.Add(new PlanItem(def.Alias, def.Key));
                continue;
            }

            var layout = ResolveLayout(def, existing);
            List<string> changes;
            using (SyncProfiler.Measure("contentType.diff core", def.Alias))
                changes = DiffCore(existing, def, layout, context, strategy, plan);
            using (SyncProfiler.Measure("contentType.diff allowed children", def.Alias))
                changes.AddRange(DiffAllowedChildren(existing, def, context));
            using (SyncProfiler.Measure("contentType.diff compositions", def.Alias))
                changes.AddRange(DiffCompositions(existing, def, context));

            if (changes.Count > 0)
                plan.ToUpdate.Add(new PlanItem(def.Alias, def.Key, changes));
        }

        return plan;
    }

    // ---- Diff ----------------------------------------------------------------------------------------

    // Everything pass 1 owns: type settings, folder, template, tabs/groups and properties (and, when
    // Destructive, what would be pruned).
    private static List<string> DiffCore(
        IContentType existing,
        DocumentTypeDefinition def,
        ContentTypeLayout layout,
        SyncContext context,
        CodeFirstStrategy strategy,
        TypeSyncPlan? plan)
    {
        var changes = new List<string>();

        Compare(changes, "alias", existing.Alias, def.Alias);
        Compare(changes, "name", existing.Name, def.Name);
        Compare(changes, "icon", existing.Icon, BuildIconString(def.Icon, def.Color));
        Compare(changes, "description", existing.Description ?? "", def.Description ?? "");
        Compare(changes, "allowed at root", existing.AllowedAsRoot, def.AllowedAtRoot);
        Compare(changes, "is element", existing.IsElement, def.IsElement);
        Compare(changes, "variations", existing.Variations, TypeVariations(def));
        Compare(changes, "list view", existing.ListView, ListView(def));
        Compare(changes, "history cleanup: prevent cleanup", existing.HistoryCleanup?.PreventCleanup ?? false, def.PreventCleanup);
        Compare(changes, "history cleanup: keep all versions newer than days", existing.HistoryCleanup?.KeepAllVersionsNewerThanDays, def.KeepAllVersionsNewerThanDays);
        Compare(changes, "history cleanup: keep latest version per day for days", existing.HistoryCleanup?.KeepLatestVersionPerDayForDays, def.KeepLatestVersionPerDayForDays);

        int? targetParentId;
        using (SyncProfiler.Measure("contentType.diff core: folder", def.Alias))
            targetParentId = context.Folders.TryResolve(def.Folder);
        if (targetParentId is null)
            changes.Add($"folder: create '{def.Folder}' and move there");
        else if (existing.ParentId != targetParentId)
            changes.Add($"folder: move to '{def.Folder ?? "(root)"}'");

        if (TemplateChange(existing, def) is { } templateChange)
            changes.Add(templateChange);

        using (SyncProfiler.Measure("contentType.diff core: containers", def.Alias))
            layout.DiffContainers(existing, changes);
        using (SyncProfiler.Measure("contentType.diff core: properties", def.Alias))
            layout.DiffProperties(existing, def.Properties, changes);

        if (strategy == CodeFirstStrategy.Destructive)
        {
            using (SyncProfiler.Measure("contentType.diff core: stale", def.Alias))
                layout.DiffStale(existing, def.Properties, def.Alias, plan, changes);
        }

        return changes;
    }

    private static string? TemplateChange(IContentType existing, DocumentTypeDefinition def)
    {
        var allowed = existing.AllowedTemplates?.Select(t => t.Alias).ToList() ?? [];
        var currentDefault = existing.DefaultTemplate?.Alias;

        if (def.DefaultTemplate is null)
        {
            return allowed.Count > 0 || existing.DefaultTemplateId != 0
                ? $"templates: remove [{string.Join(", ", allowed)}]"
                : null;
        }

        var inSync = allowed.Count == 1
            && string.Equals(allowed[0], def.DefaultTemplate, StringComparison.OrdinalIgnoreCase)
            && string.Equals(currentDefault, def.DefaultTemplate, StringComparison.OrdinalIgnoreCase);

        return inSync ? null : $"templates: [{string.Join(", ", allowed)}] → [{def.DefaultTemplate}] (default '{currentDefault}' → '{def.DefaultTemplate}')";
    }

    private static List<string> DiffAllowedChildren(IContentType existing, DocumentTypeDefinition def, SyncContext context)
    {
        // [AllowedChildren] absent means "not managed by code" — whatever the backoffice/uSync set is kept.
        if (def.AllowedChildTypes.Count == 0)
            return [];

        var current = (existing.AllowedContentTypes ?? []).OrderBy(s => s.SortOrder).Select(s => (s.Key, s.SortOrder)).ToList();
        var target = BuildAllowedChildren(def, context).Select(s => (s.Key, s.SortOrder)).ToList();

        return current.SequenceEqual(target)
            ? []
            : [$"allowed children: [{string.Join(", ", current.Select(c => context.Describe(c.Key)))}] → [{string.Join(", ", target.Select(t => context.Describe(t.Key)))}]"];
    }

    private static List<string> DiffCompositions(IContentType existing, DocumentTypeDefinition def, SyncContext context)
    {
        var current = existing.ContentTypeComposition.Select(c => c.Key).ToHashSet();
        var changes = def.CompositionKeys
            .Where(key => !current.Contains(key))
            .Select(key => $"add composition '{context.Describe(key)}'")
            .ToList();

        changes.AddRange(StaleCompositionKeys(existing, def, context)
            .Select(key => $"remove composition '{context.Describe(key)}'"));

        return changes;
    }

    // Compositions this definition no longer declares — but only ones code-first manages (any scanned type);
    // compositions with types outside code-first's control are left alone.
    private static List<Guid> StaleCompositionKeys(IContentType existing, DocumentTypeDefinition def, SyncContext context) =>
        existing.ContentTypeComposition
            .Select(c => c.Key)
            .Where(key => context.ManagedKeys.Contains(key) && !def.CompositionKeys.Contains(key))
            .ToList();

    private static void Compare<T>(List<string> changes, string field, T current, T target)
    {
        if (!EqualityComparer<T>.Default.Equals(current, target))
            changes.Add($"{field} '{current}' → '{target}'");
    }

    // ---- Apply ---------------------------------------------------------------------------------------

    private async Task CreateAsync(DocumentTypeDefinition def, Dictionary<Guid, IDataType> dataTypeByKey, SyncContext context)
    {
        using var _ = SyncProfiler.Measure("contentType.create (total)", def.Alias);

        int parentId;
        using (SyncProfiler.Measure("contentType.folder ensure", def.Alias))
            parentId = context.Folders.Ensure(def.Folder) ?? -1;

        var contentType = new ContentType(_shortStringHelper, parentId)
        {
            Key = def.Key,
            Alias = def.Alias,
            Name = def.Name,
            Icon = BuildIconString(def.Icon, def.Color),
            Description = def.Description ?? string.Empty,
            AllowedAsRoot = def.AllowedAtRoot,
            IsElement = def.IsElement,
            Variations = TypeVariations(def),
            ListView = ListView(def),
            HistoryCleanup = new HistoryCleanup
            {
                PreventCleanup = def.PreventCleanup,
                KeepAllVersionsNewerThanDays = def.KeepAllVersionsNewerThanDays,
                KeepLatestVersionPerDayForDays = def.KeepLatestVersionPerDayForDays
            }
        };

        var layout = ResolveLayout(def, existing: null);
        using (SyncProfiler.Measure("contentType.apply containers", def.Alias))
            layout.ApplyContainers(contentType);
        using (SyncProfiler.Measure("contentType.apply properties", def.Alias))
            layout.ApplyProperties(contentType, def.Properties, dataTypeByKey, _shortStringHelper, _logger, def.ClrType.Name);
        await ApplyTemplateAsync(contentType, def);

        Attempt<ContentTypeOperationStatus> result;
        using (SyncProfiler.Measure("contentType.db create", def.Alias))
            result = await _contentTypeService.CreateAsync(contentType, Constants.Security.SuperUserKey);
        if (result.Success)
            _logger.LogInformation("Created content type '{Alias}' ({Key}).", def.Alias, def.Key);
        else
            _logger.LogError("Failed to create content type '{Alias}': {Status}.", def.Alias, result.Result);
    }

    private async Task ApplyCoreAsync(
        IContentType existing,
        DocumentTypeDefinition def,
        ContentTypeLayout layout,
        Dictionary<Guid, IDataType> dataTypeByKey,
        SyncContext context,
        CodeFirstStrategy strategy)
    {
        existing.Alias = def.Alias;
        existing.Name = def.Name;
        existing.Icon = BuildIconString(def.Icon, def.Color);
        existing.Description = def.Description ?? string.Empty;
        existing.AllowedAsRoot = def.AllowedAtRoot;
        existing.IsElement = def.IsElement;
        existing.Variations = TypeVariations(def);
        existing.ListView = ListView(def);

        // Mutate the existing HistoryCleanup instance in place (falling back to a new one if somehow
        // null) rather than replacing it wholesale, matching the rest of this method's in-place updates.
        var historyCleanup = existing.HistoryCleanup ?? new HistoryCleanup();
        historyCleanup.PreventCleanup = def.PreventCleanup;
        historyCleanup.KeepAllVersionsNewerThanDays = def.KeepAllVersionsNewerThanDays;
        historyCleanup.KeepLatestVersionPerDayForDays = def.KeepLatestVersionPerDayForDays;
        existing.HistoryCleanup = historyCleanup;

        int? folderId;
        using (SyncProfiler.Measure("contentType.folder ensure", def.Alias))
            folderId = context.Folders.Ensure(def.Folder);
        if (folderId is { } targetParentId && existing.ParentId != targetParentId)
            existing.ParentId = targetParentId;

        using (SyncProfiler.Measure("contentType.apply containers", def.Alias))
            layout.ApplyContainers(existing);
        using (SyncProfiler.Measure("contentType.apply properties", def.Alias))
            layout.ApplyProperties(existing, def.Properties, dataTypeByKey, _shortStringHelper, _logger, def.ClrType.Name);

        if (strategy == CodeFirstStrategy.Destructive)
        {
            using (SyncProfiler.Measure("contentType.apply stale", def.Alias))
                layout.ApplyStale(existing, def.Properties, def.Alias, _logger);
        }

        if (TemplateChange(existing, def) is not null)
            await ApplyTemplateAsync(existing, def);
    }

    private async Task SaveAsync(IContentType contentType, DocumentTypeDefinition def, IReadOnlyList<string> changes)
    {
        Attempt<ContentTypeOperationStatus> result;
        using (SyncProfiler.Measure("contentType.db update", def.Alias))
            result = await _contentTypeService.UpdateAsync(contentType, Constants.Security.SuperUserKey);
        if (result.Success)
            _logger.LogInformation("Updated content type '{Alias}' ({Key}): {Changes}.", def.Alias, def.Key, string.Join("; ", changes));
        else
            _logger.LogError("Failed to update content type '{Alias}' ({Changes}): {Status}.", def.Alias, string.Join("; ", changes), result.Result);
    }

    private async Task ApplyTemplateAsync(IContentType contentType, DocumentTypeDefinition def)
    {
        if (def.DefaultTemplate is null)
        {
            contentType.AllowedTemplates = [];
            contentType.DefaultTemplateId = 0;
            return;
        }

        ITemplate? template;
        using (SyncProfiler.Measure("contentType.template db get", def.DefaultTemplate))
            template = await _templateService.GetAsync(def.DefaultTemplate);

        if (template is null)
        {
            using var _ = SyncProfiler.Measure("contentType.template db create", def.DefaultTemplate);
            var result = await _templateService.CreateAsync(
                def.DefaultTemplate,
                def.DefaultTemplate,
                content: null,
                Constants.Security.SuperUserKey);

            if (result.Success)
            {
                template = result.Result;
                _logger.LogInformation("Created template '{Alias}'.", def.DefaultTemplate);
            }
            else
            {
                _logger.LogError("Failed to create template '{Alias}': {Status}.", def.DefaultTemplate, result.Status);
                return;
            }
        }

        contentType.AllowedTemplates = [template];
        contentType.DefaultTemplateId = template.Id;
    }

    private async Task<IContentType?> GetAsync(Guid key, string alias)
    {
        using var _ = SyncProfiler.Measure("contentType.db get", alias);
        return await _contentTypeService.GetAsync(key);
    }

    private static ContentTypeLayout ResolveLayout(DocumentTypeDefinition def, IContentType? existing)
    {
        using var _ = SyncProfiler.Measure("contentType.layout resolve", def.Alias);
        return ContentTypeLayout.Resolve(def.Properties, def.GroupDeclarations, existing);
    }

    private static List<ContentTypeSort> BuildAllowedChildren(DocumentTypeDefinition def, SyncContext context)
    {
        var sorts = new List<ContentTypeSort>();

        for (var i = 0; i < def.AllowedChildTypes.Count; i++)
        {
            var childType = def.AllowedChildTypes[i];
            var childAttr = (DocumentTypeAttribute?)Attribute.GetCustomAttribute(childType, typeof(DocumentTypeAttribute));
            if (childAttr is null)
                continue;

            var alias = context.AliasByKey.GetValueOrDefault(childAttr.Key, childAttr.Alias ?? DocumentTypeScanner.ToAlias(childType.Name));
            sorts.Add(new ContentTypeSort(childAttr.Key, i, alias));
        }

        return sorts;
    }

    private static ContentVariation TypeVariations(DocumentTypeDefinition def) =>
        def.VariesByCulture ? ContentVariation.Culture : ContentVariation.Nothing;

    private static Guid? ListView(DocumentTypeDefinition def) =>
        def.IsContainer ? Constants.DataTypes.Guids.ListViewContentGuid : null;

    private static string BuildIconString(string? icon, string? color)
    {
        var base_ = icon ?? "icon-document";
        return color is not null ? $"{base_} {color}" : base_;
    }

    private sealed class SyncContext(IReadOnlyList<DocumentTypeDefinition> definitions, FolderResolver<IContentType> folders)
    {
        public FolderResolver<IContentType> Folders { get; } = folders;

        public Dictionary<Guid, string> AliasByKey { get; } = definitions
            .GroupBy(d => d.Key)
            .ToDictionary(g => g.Key, g => g.First().Alias);

        // Keys of every scanned definition — [CompositionType]/[CompositionOf] interfaces and base classes
        // alike are valid composition sources, so any of them wired onto a live type but no longer declared
        // by that type's definition is code-first's to remove.
        public HashSet<Guid> ManagedKeys { get; } = definitions.Select(d => d.Key).ToHashSet();

        public string Describe(Guid key) => AliasByKey.GetValueOrDefault(key, key.ToString());
    }
}
