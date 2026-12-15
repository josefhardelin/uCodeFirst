using System.Globalization;
using System.Reflection;
using uCodeFirst.Discovery;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;

namespace uCodeFirst.Sync;

// Code owns which languages exist, and keeps their mandatory/fallback config in sync on every
// run. IsDefault is only ever set at creation time — changing which language is the site's
// default is a more disruptive operation than fallback/mandatory and is left to the backoffice.
internal sealed class LanguageSyncEngine
{
    private readonly ILanguageService _languageService;
    private readonly ILogger<LanguageSyncEngine> _logger;

    public LanguageSyncEngine(ILanguageService languageService, ILogger<LanguageSyncEngine> logger)
    {
        _languageService = languageService;
        _logger = logger;
    }

    public async Task SyncAsync(LanguageSetDefinition definition, CancellationToken ct = default)
    {
        var byMember = definition.Languages.ToDictionary(l => l.Member);
        var visited = new HashSet<FieldInfo>();

        foreach (var lang in definition.Languages)
            await EnsureLanguageAsync(lang, definition, byMember, visited, ct);
    }

    private async Task EnsureLanguageAsync(
        LanguageDefinition lang,
        LanguageSetDefinition definition,
        IReadOnlyDictionary<FieldInfo, LanguageDefinition> byMember,
        HashSet<FieldInfo> visited,
        CancellationToken ct)
    {
        if (!visited.Add(lang.Member))
            return;

        LanguageDefinition? fallbackLang = null;
        if (lang.Fallback is not null && byMember.TryGetValue(lang.Fallback, out var fb))
        {
            fallbackLang = fb;
            await EnsureLanguageAsync(fb, definition, byMember, visited, ct);
        }

        var existing = await SyncProfiler.MeasureAsync("language.db get", lang.IsoCode, () => _languageService.GetAsync(lang.IsoCode));
        if (existing is not null)
        {
            await UpdateIfChangedAsync(existing, lang, fallbackLang, ct);
            return;
        }

        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(lang.IsoCode);
        }
        catch (CultureNotFoundException ex)
        {
            _logger.LogError(ex, "Failed to create language '{IsoCode}': not a valid culture.", lang.IsoCode);
            return;
        }

        var language = new Language(lang.IsoCode, culture.DisplayName)
        {
            IsDefault = lang.Member.Equals(definition.DefaultMember),
            IsMandatory = lang.IsMandatory,
            FallbackIsoCode = fallbackLang?.IsoCode,
        };

        var result = await SyncProfiler.MeasureAsync("language.db create", lang.IsoCode, () => _languageService.CreateAsync(language, Constants.Security.SuperUserKey));

        if (!result.Success)
        {
            _logger.LogError("Failed to create language '{IsoCode}': {Status}.", lang.IsoCode, result.Status);
            return;
        }

        _logger.LogInformation("Created language '{IsoCode}'.", lang.IsoCode);
    }

    private async Task UpdateIfChangedAsync(
        ILanguage existing,
        LanguageDefinition lang,
        LanguageDefinition? fallbackLang,
        CancellationToken ct)
    {
        var targetFallback = fallbackLang?.IsoCode;

        var mandatoryChanged = existing.IsMandatory != lang.IsMandatory;
        var fallbackChanged = !string.Equals(existing.FallbackIsoCode, targetFallback, StringComparison.OrdinalIgnoreCase);

        if (!mandatoryChanged && !fallbackChanged)
            return;

        var previousMandatory = existing.IsMandatory;
        var previousFallback = existing.FallbackIsoCode;

        existing.IsMandatory = lang.IsMandatory;
        existing.FallbackIsoCode = targetFallback;

        var result = await SyncProfiler.MeasureAsync("language.db update", lang.IsoCode, () => _languageService.UpdateAsync(existing, Constants.Security.SuperUserKey));

        if (!result.Success)
        {
            _logger.LogError("Failed to update language '{IsoCode}': {Status}.", lang.IsoCode, result.Status);
            return;
        }

        if (mandatoryChanged)
            _logger.LogInformation("Updated language '{IsoCode}': IsMandatory {Previous} -> {Current}.", lang.IsoCode, previousMandatory, lang.IsMandatory);

        if (fallbackChanged)
            _logger.LogInformation("Updated language '{IsoCode}': FallbackIsoCode '{Previous}' -> '{Current}'.", lang.IsoCode, previousFallback ?? "(none)", targetFallback ?? "(none)");
    }
}
