using System.Reflection;
using uCodeFirst.Discovery;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;

namespace uCodeFirst.Sync;

// Code owns which [Template]-registered templates exist and their master/parent relationship.
// A missing template is created with the GUID the code declares as its Umbraco key (so it matches
// uSync's key for it). An existing one is found by that GUID first, then by alias: one created
// before it had a GUID in code (or by hand) keeps its key, and a warning names the GUID to use.
//
// Umbraco 17 has no direct API to set a template's master — ITemplate.MasterTemplateAlias is
// get-only, and TemplateService re-derives the master from the view content's `Layout = "...";`
// line on every save. So a new template is created with that Layout directive seeded into its
// content. An existing template's view is never written: if its master differs from the code, a
// warning says so and the developer updates the view's Layout line themselves.
//
// Runs before ContentTypeSyncEngine so that every [Template]-registered alias — including ones
// that aren't any document type's DefaultTemplate (e.g. a shared "_layout") — exists with its
// master wired up before content types reference it by alias.
internal sealed class TemplateSyncEngine
{
    private readonly ITemplateService _templateService;
    private readonly ILogger<TemplateSyncEngine> _logger;

    public TemplateSyncEngine(ITemplateService templateService, ILogger<TemplateSyncEngine> logger)
    {
        _templateService = templateService;
        _logger = logger;
    }

    public async Task SyncAsync(IReadOnlyList<TemplateDefinition> definitions, CancellationToken ct = default)
    {
        var byMember = definitions.ToDictionary(t => t.Member);
        var visited = new HashSet<FieldInfo>();

        foreach (var def in definitions)
            await EnsureTemplateAsync(def, byMember, visited, ct);
    }

    private async Task EnsureTemplateAsync(
        TemplateDefinition def,
        IReadOnlyDictionary<FieldInfo, TemplateDefinition> byMember,
        HashSet<FieldInfo> visited,
        CancellationToken ct)
    {
        if (!visited.Add(def.Member))
            return;

        TemplateDefinition? masterDef = null;
        if (def.Master is not null && byMember.TryGetValue(def.Master, out var master))
        {
            masterDef = master;
            await EnsureTemplateAsync(master, byMember, visited, ct);
        }

        var existing = await SyncProfiler.MeasureAsync("template.db get", def.Alias,
            async () => await _templateService.GetAsync(def.Key) ?? await _templateService.GetAsync(def.Alias));
        if (existing is not null)
        {
            if (existing.Key != def.Key)
            {
                _logger.LogWarning(
                    "Template '{Alias}' already exists with key {ExistingKey}, not the declared {DeclaredKey}; left as is. Set its Guid in code to the existing key to match.",
                    def.Alias, existing.Key, def.Key);
            }

            WarnIfMasterDiffers(existing, masterDef);
            return;
        }

        var content = masterDef is not null
            ? $"@{{\n\tLayout = \"{masterDef.Alias}.cshtml\";\n}}"
            : null;

        var result = await SyncProfiler.MeasureAsync("template.db create", def.Alias, () => _templateService.CreateAsync(def.Alias, def.Alias, content, Constants.Security.SuperUserKey, def.Key));

        if (!result.Success)
        {
            _logger.LogError("Failed to create template '{Alias}': {Status}.", def.Alias, result.Status);
            return;
        }

        _logger.LogInformation("Created template '{Alias}'.", def.Alias);
    }

    private void WarnIfMasterDiffers(ITemplate existing, TemplateDefinition? masterDef)
    {
        var currentAlias = existing.MasterTemplateAlias;
        var targetAlias = masterDef?.Alias;

        if (string.Equals(currentAlias, targetAlias, StringComparison.OrdinalIgnoreCase))
            return;

        _logger.LogWarning(
            "Template '{Alias}' has master '{Current}' but its code-first definition says '{Target}'. " +
            "The view is not changed by sync — update its Layout line yourself.",
            existing.Alias, currentAlias ?? "(none)", targetAlias ?? "(none)");
    }
}
