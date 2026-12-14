namespace uCodeFirst.Sync;

internal sealed class TypeSyncPlan
{
    public List<PlanItem> ToCreate { get; } = new();
    public List<PlanItem> ToUpdate { get; } = new();
    public List<PrunedProperty> PrunedProperties { get; } = new();
    public List<PrunedGroup> PrunedGroups { get; } = new();
}

// Changes is the human-readable list of differences behind a ToUpdate entry (empty for ToCreate) — the same
// list sync logs when it applies them.
internal sealed record PlanItem(string Alias, Guid Key, IReadOnlyList<string>? Changes = null);

internal sealed record PrunedProperty(string TypeAlias, string PropertyAlias);

internal sealed record PrunedGroup(string TypeAlias, string GroupAlias);
