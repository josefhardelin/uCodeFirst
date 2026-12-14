namespace uCodeFirst.Sync;

// Serializable snapshot of a dry-run plan — the data behind both the startup dry-run log
// (CodeFirstSyncService.PlanAsync) and the on-demand backoffice dashboard endpoint
// (uCodeFirst.Api.PlanCodeFirstController). Covers content types, media types, the data types they use and
// dictionary items; languages, templates and content seeds aren't previewed yet.
internal sealed class CodeFirstPlanResult
{
    public required bool Enabled { get; init; }

    public required string Strategy { get; init; }

    public required DateTime GeneratedAtUtc { get; init; }

    // Content and media type aliases.
    public required IReadOnlyList<string> ToCreate { get; init; }

    // Content and media type aliases that differ from their definition — details in Changes.
    public required IReadOnlyList<string> ToUpdate { get; init; }

    // Data type names.
    public required IReadOnlyList<string> DataTypesToCreate { get; init; }

    // Data type names that differ from their recipe — details in Changes.
    public required IReadOnlyList<string> DataTypesToUpdate { get; init; }

    // Dictionary item keys (key text).
    public required IReadOnlyList<string> DictionaryItemsToCreate { get; init; }

    // Dictionary item keys to rename or move — details in Changes.
    public required IReadOnlyList<string> DictionaryItemsToUpdate { get; init; }

    // One entry per individual difference behind ToUpdate/DataTypesToUpdate/DictionaryItemsToUpdate.
    public required IReadOnlyList<PlanChange> Changes { get; init; }

    public required IReadOnlyList<PrunedProperty> PrunedProperties { get; init; }

    public required IReadOnlyList<PrunedGroup> PrunedGroups { get; init; }

    // True when the database already matches the code: sync would write nothing.
    public bool InSync =>
        ToCreate.Count == 0 && ToUpdate.Count == 0 && DataTypesToCreate.Count == 0 && DataTypesToUpdate.Count == 0
        && DictionaryItemsToCreate.Count == 0 && DictionaryItemsToUpdate.Count == 0
        && PrunedProperties.Count == 0 && PrunedGroups.Count == 0;
}

// Kind is "contentType", "mediaType", "dataType" or "dictionaryItem"; Alias is the type's alias (a data type's
// name, a dictionary item's key text).
internal sealed record PlanChange(string Kind, string Alias, string Description);
