using uCodeFirst.Discovery;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;

namespace uCodeFirst.Sync;

// Code owns dictionary item keys and hierarchy only — never translation values. Missing items are
// created with the GUID the code declares as their Umbraco key. The GUID is the identity, as for
// content and data types: an existing item found by it whose key text differs is renamed in place
// (translations kept), the same as a uSync import of a Change="Rename" marker, and an item under a
// different parent than the code declares is moved there. Nothing else about an existing item is
// touched, and nothing is ever deleted.
//
// An item not found by its GUID is looked up by its key text: an item created before it had a GUID
// in code (or by hand) has a different key, and Umbraco can't change an item's key in place, so
// it is reused (and moved if needed) and a warning names the GUID to put in code instead. An item
// whose key another declaration claims is never reused this way — that declaration renames it.
//
// PlanAsync and SyncAsync share DiffAsync, so the dry run lists exactly what sync would do.
//
// NOTE: unlike DataTypeSyncEngine/LanguageSyncEngine/TemplateSyncEngine, this engine cannot grow
// translation update-on-drift logic without a prior, separate API decision: [DictionaryItem] only
// captures a key and hierarchy today (see DictionaryItemDefinition) — there is no way to declare
// translation text in C# at all yet, so there is nothing yet to diff an existing item's values against.
internal sealed class DictionaryItemSyncEngine
{
    private readonly IDictionaryItemService _dictionaryItemService;
    private readonly ILogger<DictionaryItemSyncEngine> _logger;

    public DictionaryItemSyncEngine(IDictionaryItemService dictionaryItemService, ILogger<DictionaryItemSyncEngine> logger)
    {
        _dictionaryItemService = dictionaryItemService;
        _logger = logger;
    }

    public async Task<TypeSyncPlan> PlanAsync(IReadOnlyList<DictionaryItemDefinition> definitions, CancellationToken ct = default)
    {
        var plan = new TypeSyncPlan();

        foreach (var diff in await DiffAsync(definitions))
        {
            if (diff.Existing is null)
                plan.ToCreate.Add(new PlanItem(diff.Node.ItemKey, diff.Node.Key));
            else if (diff.Changes.Count > 0)
                plan.ToUpdate.Add(new PlanItem(diff.Node.ItemKey, diff.Node.Key, diff.Changes));
        }

        return plan;
    }

    public async Task SyncAsync(IReadOnlyList<DictionaryItemDefinition> definitions, CancellationToken ct = default)
    {
        var diffs = await DiffAsync(definitions);

        // Renames first: one may free the key text another item is about to be created or renamed with.
        foreach (var diff in diffs.Where(d => d.RenameFrom is not null))
            await RenameAsync(diff.Existing!, diff.RenameFrom!, diff.Node.ItemKey);

        // Parents before children (DiffAsync's order), so a new or moved parent exists in place first.
        foreach (var diff in diffs)
        {
            if (diff.Existing is null)
            {
                await CreateAsync(diff.Node, diff.ParentKey);
                continue;
            }

            if (diff.Existing.Key != diff.Node.Key)
            {
                _logger.LogWarning(
                    "Dictionary item '{ItemKey}' already exists with key {ExistingKey}, not the declared {DeclaredKey}; reused as is. Set its Guid in code to the existing key to match.",
                    diff.Node.ItemKey, diff.Existing.Key, diff.Node.Key);
            }

            if (diff.Move)
                await MoveAsync(diff.Existing, diff.Node, diff.ParentKey);
        }
    }

    // Every item the code declares — leaves and parent classes — once, parents before children.
    private static List<DictionaryNode> Nodes(IReadOnlyList<DictionaryItemDefinition> definitions)
    {
        var nodes = new List<DictionaryNode>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var def in definitions)
        {
            string? parentItemKey = null;
            foreach (var container in def.ParentChain)
            {
                if (seen.Add(container.ItemKey))
                    nodes.Add(new DictionaryNode(container.ItemKey, container.Key, parentItemKey));
                parentItemKey = container.ItemKey;
            }

            if (seen.Add(def.ItemKey))
                nodes.Add(new DictionaryNode(def.ItemKey, def.Key, parentItemKey));
        }

        return nodes;
    }

    private async Task<List<DictionaryDiff>> DiffAsync(IReadOnlyList<DictionaryItemDefinition> definitions)
    {
        var nodes = Nodes(definitions);
        var declaredKeys = nodes.Select(n => n.Key).ToHashSet();
        // The key each item has (or will have) in Umbraco — its parent key for the items below it.
        var actualKeys = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var diffs = new List<DictionaryDiff>();

        foreach (var node in nodes)
        {
            var existing = await SyncProfiler.MeasureAsync("dictionary.db get by key", node.ItemKey, () => _dictionaryItemService.GetAsync(node.Key));
            var renameFrom = existing is not null && !string.Equals(existing.ItemKey, node.ItemKey, StringComparison.Ordinal)
                ? existing.ItemKey
                : null;

            if (existing is null)
            {
                var byItemKey = await SyncProfiler.MeasureAsync("dictionary.db get by item key", node.ItemKey, () => _dictionaryItemService.GetAsync(node.ItemKey));
                if (byItemKey is not null && !declaredKeys.Contains(byItemKey.Key))
                    existing = byItemKey;
            }

            actualKeys[node.ItemKey] = existing?.Key ?? node.Key;
            Guid? parentKey = node.ParentItemKey is null ? null : actualKeys[node.ParentItemKey];
            var move = existing is not null && existing.ParentId != parentKey;

            var changes = new List<string>();
            if (renameFrom is not null)
                changes.Add($"alias '{renameFrom}' → '{node.ItemKey}'");
            if (move)
                changes.Add($"parent: move to '{node.ParentItemKey ?? "(root)"}'");

            diffs.Add(new DictionaryDiff(node, existing, parentKey, renameFrom, move, changes));
        }

        return diffs;
    }

    private async Task CreateAsync(DictionaryNode node, Guid? parentKey)
    {
        var item = new DictionaryItem(parentKey, node.ItemKey) { Key = node.Key };
        var result = await SyncProfiler.MeasureAsync("dictionary.db create", node.ItemKey, () => _dictionaryItemService.CreateAsync(item, Constants.Security.SuperUserKey));

        if (result.Success)
            _logger.LogInformation("Created dictionary item '{ItemKey}'.", node.ItemKey);
        else
            _logger.LogError("Failed to create dictionary item '{ItemKey}': {Status}.", node.ItemKey, result.Status);
    }

    private async Task RenameAsync(IDictionaryItem item, string oldItemKey, string itemKey)
    {
        item.ItemKey = itemKey;
        var result = await SyncProfiler.MeasureAsync("dictionary.db update", itemKey, () => _dictionaryItemService.UpdateAsync(item, Constants.Security.SuperUserKey));

        if (result.Success)
            _logger.LogInformation("Renamed dictionary item '{OldItemKey}' → '{ItemKey}'.", oldItemKey, itemKey);
        else
            _logger.LogError("Failed to rename dictionary item '{OldItemKey}' → '{ItemKey}': {Status}.", oldItemKey, itemKey, result.Status);
    }

    private async Task MoveAsync(IDictionaryItem item, DictionaryNode node, Guid? parentKey)
    {
        var parent = node.ParentItemKey ?? "(root)";
        var result = await SyncProfiler.MeasureAsync("dictionary.db move", node.ItemKey, () => _dictionaryItemService.MoveAsync(item, parentKey, Constants.Security.SuperUserKey));

        if (result.Success)
            _logger.LogInformation("Moved dictionary item '{ItemKey}' to '{Parent}'.", node.ItemKey, parent);
        else
            _logger.LogError("Failed to move dictionary item '{ItemKey}' to '{Parent}': {Status}.", node.ItemKey, parent, result.Status);
    }

    private sealed record DictionaryNode(string ItemKey, Guid Key, string? ParentItemKey);

    // Existing is null when the item is to be created. ParentKey is where the code puts it; RenameFrom is its
    // current key text when found by GUID under another one; Changes is the plan's description of both.
    private sealed record DictionaryDiff(
        DictionaryNode Node,
        IDictionaryItem? Existing,
        Guid? ParentKey,
        string? RenameFrom,
        bool Move,
        IReadOnlyList<string> Changes);
}
