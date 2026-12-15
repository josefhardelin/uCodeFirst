using System.Text.Json.Nodes;
using uCodeFirst.Discovery;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.PropertyEditors;
using Umbraco.Cms.Core.Serialization;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Services;

namespace uCodeFirst.Sync;

internal sealed class DataTypeSyncEngine
{
    private readonly IDataTypeService _dataTypeService;
    private readonly PropertyEditorCollection _propertyEditors;
    private readonly IConfigurationEditorJsonSerializer _serializer;
    private readonly ILogger<DataTypeSyncEngine> _logger;

    public DataTypeSyncEngine(
        IDataTypeService dataTypeService,
        PropertyEditorCollection propertyEditors,
        IConfigurationEditorJsonSerializer serializer,
        ILogger<DataTypeSyncEngine> logger)
    {
        _dataTypeService = dataTypeService;
        _propertyEditors = propertyEditors;
        _serializer = serializer;
        _logger = logger;
    }

    public Task<Dictionary<Guid, IDataType>> EnsureDataTypesAsync(
        IReadOnlyList<DocumentTypeDefinition> definitions,
        CancellationToken ct = default) =>
        EnsureFromPropertiesAsync(definitions.SelectMany(d => d.Properties), ct);

    public Task<Dictionary<Guid, IDataType>> EnsureMediaDataTypesAsync(
        IReadOnlyList<MediaTypeDefinition> definitions,
        CancellationToken ct = default) =>
        EnsureFromPropertiesAsync(definitions.SelectMany(d => d.Properties), ct);

    // Read-only preview: which of the data types these properties use would be created, and which differ from
    // their recipe (and how). Data types already matching their recipe are left out.
    public async Task<DataTypeSyncPlan> PlanAsync(IEnumerable<PropertyDefinition> properties, CancellationToken ct = default)
    {
        var plan = new DataTypeSyncPlan();

        foreach (var recipe in RecipesByKey(properties).Values)
        {
            var existing = await SyncProfiler.MeasureAsync("dataType.db get", recipe.Name, () => _dataTypeService.GetAsync(recipe.Key));
            if (existing is null)
            {
                plan.ToCreate.Add(new PlanItem(recipe.Name, recipe.Key));
                continue;
            }

            var changes = SyncProfiler.Measure("dataType.diff", recipe.Name, () => Diff(existing, recipe));
            if (changes.Count > 0)
                plan.ToUpdate.Add(new PlanItem(recipe.Name, recipe.Key, changes));
        }

        return plan;
    }

    internal async Task<Dictionary<Guid, IDataType>> EnsureFromPropertiesAsync(
        IEnumerable<PropertyDefinition> properties,
        CancellationToken ct)
    {
        var dataTypeByKey = new Dictionary<Guid, IDataType>();
        var failures = new List<string>();

        foreach (var recipe in RecipesByKey(properties).Values)
        {
            var existing = await SyncProfiler.MeasureAsync("dataType.db get", recipe.Name, () => _dataTypeService.GetAsync(recipe.Key));
            if (existing is not null)
            {
                dataTypeByKey[recipe.Key] = existing;
                await UpdateIfChangedAsync(existing, recipe);
                continue;
            }

            if (!_propertyEditors.TryGet(recipe.EditorAlias, out var editor))
            {
                failures.Add($"'{recipe.Name}' ({recipe.Key}): property editor '{recipe.EditorAlias}' isn't registered (missing package?).");
                continue;
            }

            var dataType = new DataType(editor, _serializer)
            {
                Key = recipe.Key,
                Name = recipe.Name,
                EditorUiAlias = recipe.EditorUiAlias
            };

            if (recipe.ConfigData.Count > 0)
                dataType.ConfigurationData = recipe.ConfigData;

            dataType.DatabaseType = recipe.DatabaseType ?? DeriveStorageType(editor, dataType.ConfigurationData, recipe);

            var result = await SyncProfiler.MeasureAsync("dataType.db create", recipe.Name, () => _dataTypeService.CreateAsync(dataType, Constants.Security.SuperUserKey));
            if (result.Success)
            {
                dataTypeByKey[recipe.Key] = result.Result;
                _logger.LogInformation("Created code-first data type '{Name}' ({Key}).", recipe.Name, recipe.Key);
            }
            else
            {
                failures.Add($"'{recipe.Name}' ({recipe.Key}): {result.Status}{ValidationDetails(editor, dataType.ConfigurationData)}.");
            }
        }

        // Carrying on would sync the content types without every property that uses a missing data type, so
        // stop here, like a pre-flight validation failure: nothing past this point is applied.
        if (failures.Count > 0)
        {
            throw new InvalidOperationException(
                $"Code-first sync stopped: {failures.Count} data type(s) could not be created:\n  - {string.Join("\n  - ", failures)}");
        }

        return dataTypeByKey;
    }

    // DataTypeService only reports InvalidConfiguration; the editor's own validation says what's wrong.
    private static string ValidationDetails(IDataEditor editor, IDictionary<string, object> configurationData)
    {
        try
        {
            var messages = editor.GetConfigurationEditor().Validate(configurationData)
                .Select(r => r.MemberNames.Any() ? $"{string.Join(", ", r.MemberNames)}: {r.ErrorMessage}" : r.ErrorMessage)
                .ToList();
            return messages.Count > 0 ? $" — {string.Join("; ", messages)}" : "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    private Dictionary<Guid, EditorRecipe> RecipesByKey(IEnumerable<PropertyDefinition> properties)
    {
        using var _ = SyncProfiler.Measure("dataType.build recipes");
        var recipeByKey = new Dictionary<Guid, EditorRecipe>();
        foreach (var prop in properties)
        {
            var descriptor = prop.DataType.GetDescriptor();
            var recipe = prop.DataType.BuildRecipe(descriptor.Key, descriptor.Name);
            recipeByKey[recipe.Key] = recipe;
        }

        return recipeByKey;
    }

    // Mirrors Umbraco's own backoffice (DataTypePresentationFactory): a configuration that declares its value
    // type wins, otherwise the editor's value editor decides.
    private ValueStorageType DeriveStorageType(IDataEditor editor, IDictionary<string, object> configurationData, EditorRecipe recipe)
    {
        try
        {
            var configurationObject = editor.GetConfigurationEditor().ToConfigurationObject(configurationData, _serializer);
            return configurationObject is IConfigureValueType configured
                ? ValueTypes.ToStorageType(configured.ValueType)
                : ValueTypes.ToStorageType(editor.GetValueEditor().ValueType);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not derive the storage type for data type '{Name}' from editor '{Alias}' — falling back to Nvarchar.", recipe.Name, recipe.EditorAlias);
            return ValueStorageType.Nvarchar;
        }
    }

    // A data type's GUID key is fixed on its [DataType] attribute and does not encode its config, so the same
    // key can legitimately carry different config across scans (e.g. a BlockGrid data type gaining a new
    // block, or a Dropdown's Options list changing). Config is compared semantically via JSON — dictionary key
    // order/number formatting differ across a DB round-trip even when the config is unchanged, so a raw
    // string/reference comparison would false-positive on every run.
    private List<string> Diff(IDataType existing, EditorRecipe recipe, bool includeEditor = true)
    {
        var changes = new List<string>();

        if (existing.Name != recipe.Name)
            changes.Add($"name '{existing.Name}' → '{recipe.Name}'");

        // A data type created without a UI alias reads back as null; code may say "" for the same thing.
        if ((existing.EditorUiAlias ?? "") != (recipe.EditorUiAlias ?? ""))
            changes.Add($"editor UI '{existing.EditorUiAlias}' → '{recipe.EditorUiAlias}'");

        // Never applied (see UpdateIfChangedAsync), but worth surfacing: it means the data type key in code
        // points at a different kind of data type than the one in the database.
        if (includeEditor && existing.EditorAlias != recipe.EditorAlias)
            changes.Add($"editor '{existing.EditorAlias}' → '{recipe.EditorAlias}' (not applied by sync — change it in the backoffice)");

        var existingConfigJson = JsonNode.Parse(_serializer.Serialize(existing.ConfigurationData));
        var recipeConfigJson = JsonNode.Parse(_serializer.Serialize(recipe.ConfigData));
        if (!JsonNode.DeepEquals(existingConfigJson, recipeConfigJson))
            changes.Add($"configuration {existingConfigJson?.ToJsonString()} → {recipeConfigJson?.ToJsonString()}");

        return changes;
    }

    private async Task UpdateIfChangedAsync(IDataType existing, EditorRecipe recipe)
    {
        // Switching an existing data type to a different property editor would reinterpret every value already
        // stored against it — too destructive to do implicitly on startup, so it's only ever warned about.
        if (existing.EditorAlias != recipe.EditorAlias)
        {
            _logger.LogWarning(
                "Data type '{Name}' ({Key}) uses editor '{ExistingEditor}' in the database but '{RecipeEditor}' in code — leaving the editor unchanged.",
                recipe.Name, recipe.Key, existing.EditorAlias, recipe.EditorAlias);
        }

        var changes = SyncProfiler.Measure("dataType.diff", recipe.Name, () => Diff(existing, recipe, includeEditor: false));
        if (changes.Count == 0)
        {
            _logger.LogDebug("Code-first data type '{Name}' already exists and is unchanged.", recipe.Name);
            return;
        }

        existing.Name = recipe.Name;
        existing.EditorUiAlias = recipe.EditorUiAlias;
        existing.ConfigurationData = recipe.ConfigData;

        var result = await SyncProfiler.MeasureAsync("dataType.db update", recipe.Name, () => _dataTypeService.UpdateAsync(existing, Constants.Security.SuperUserKey));
        if (!result.Success)
        {
            _logger.LogError("Failed to update data type '{Name}' ({Key}): {Status}.", recipe.Name, recipe.Key, result.Status);
            return;
        }

        _logger.LogInformation("Updated code-first data type '{Name}' ({Key}): {Changes}.", recipe.Name, recipe.Key, string.Join("; ", changes));
    }
}

internal sealed class DataTypeSyncPlan
{
    public List<PlanItem> ToCreate { get; } = new();
    public List<PlanItem> ToUpdate { get; } = new();
}
