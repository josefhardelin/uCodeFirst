using System.Diagnostics;
using uCodeFirst.Configuration;
using uCodeFirst.Sync;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Services;

namespace uCodeFirst;

internal sealed class CodeFirstStartupHandler : INotificationAsyncHandler<UmbracoApplicationStartedNotification>
{
    private readonly CodeFirstSyncService _syncService;
    private readonly IRuntimeState _runtimeState;
    private readonly IOptions<CodeFirstOptions> _options;
    private readonly ILogger<CodeFirstStartupHandler> _logger;

    public CodeFirstStartupHandler(
        CodeFirstSyncService syncService,
        IRuntimeState runtimeState,
        IOptions<CodeFirstOptions> options,
        ILogger<CodeFirstStartupHandler> logger)
    {
        _syncService = syncService;
        _runtimeState = runtimeState;
        _options = options;
        _logger = logger;
    }

    public async Task HandleAsync(UmbracoApplicationStartedNotification notification, CancellationToken cancellationToken)
    {
        if (_runtimeState.Level != RuntimeLevel.Run)
        {
            _logger.LogInformation("Code-first sync skipped — runtime level is {Level}, database not yet installed.", _runtimeState.Level);
            return;
        }

        var options = _options.Value;
        if (!options.Enabled && !options.DryRunOnStartup)
        {
            _logger.LogDebug("Code-first startup skipped — uCodeFirst:Enabled and uCodeFirst:DryRunOnStartup are both false.");
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        using var profile = options.DetailedTimings ? SyncProfiler.Start() : null;
        try
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            if (options.Enabled)
                await _syncService.SyncAsync(assemblies, options.Strategy, cancellationToken);
            else
                await _syncService.PlanAsync(assemblies, options.Strategy, cancellationToken);

            _logger.LogInformation("Code-first startup finished in {ElapsedMs} ms (Enabled={Enabled}).", stopwatch.ElapsedMilliseconds, options.Enabled);
        }
        catch (Exception ex)
        {
            if (options.Enabled)
            {
                _logger.LogError(ex, "Code-first startup sync failed after {ElapsedMs} ms.", stopwatch.ElapsedMilliseconds);
                throw;
            }

            // uCodeFirst:Enabled=false is a permanent, safe dry-run preview — it must never block startup,
            // even on pre-flight validation failures on a legacy codebase being onboarded.
            _logger.LogWarning(ex, "Code-first dry-run preview failed — startup continues since uCodeFirst is not Enabled.");
        }
        finally
        {
            if (profile is not null)
                _logger.LogInformation("{Report}", profile.Report());
        }
    }
}
