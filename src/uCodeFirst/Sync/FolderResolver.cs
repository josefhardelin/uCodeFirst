using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;

namespace uCodeFirst.Sync;

// Resolves backoffice folder paths ("Pages/Articles") for content/media types to container ids.
//
// A folder segment is found, in order, by its deterministic code-first key, then by name under the same
// parent — so a site adopting code-first reuses the folders it already has (created in the backoffice or by
// a uSync import, with their own random keys) instead of creating same-named duplicates next to them.
internal sealed class FolderResolver<TItem>
    where TItem : IContentTypeComposition
{
    private readonly IContentTypeBaseService<TItem> _service;
    private readonly string _keyPrefix;
    private readonly ILogger _logger;
    private readonly Dictionary<string, int> _idByPath = new(StringComparer.OrdinalIgnoreCase);

    // keyPrefix keeps the historical deterministic keys stable: "folder" for document types, "mediafolder"
    // for media types.
    public FolderResolver(IContentTypeBaseService<TItem> service, string keyPrefix, ILogger logger)
    {
        _service = service;
        _keyPrefix = keyPrefix;
        _logger = logger;
    }

    // Read-only: the container id for `folderPath`, -1 for no folder, or null when (part of) the path doesn't
    // exist yet and sync would have to create it.
    public int? TryResolve(string? folderPath) => Resolve(folderPath, create: false);

    // Creates whatever part of the path is missing. Returns -1 (root) for no folder, or null if creation failed
    // (already logged) — callers then leave the type where it is rather than moving it to the root.
    public int? Ensure(string? folderPath) => Resolve(folderPath, create: true);

    private int? Resolve(string? folderPath, bool create)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return -1;

        var segments = folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var builtPath = string.Empty;
        var parentId = -1;

        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            builtPath = builtPath.Length == 0 ? segment : $"{builtPath}/{segment}";

            if (_idByPath.TryGetValue(builtPath, out var knownId))
            {
                parentId = knownId;
                continue;
            }

            var folderKey = DeterministicKey(builtPath);
            var existing = SyncProfiler.Measure("folder.db get by key", builtPath, () => _service.GetContainer(folderKey))
                ?? SyncProfiler.Measure("folder.db get by name", builtPath, () => _service.GetContainers(segment, level: i + 1).FirstOrDefault(c => c.ParentId == parentId));

            if (existing is not null)
            {
                _idByPath[builtPath] = existing.Id;
                parentId = existing.Id;
                continue;
            }

            if (!create)
                return null;

            var result = SyncProfiler.Measure("folder.db create", builtPath, () => _service.CreateContainer(parentId, folderKey, segment, Constants.Security.SuperUserId));
            if (result.Success && result.Result?.Entity is not null)
            {
                _idByPath[builtPath] = result.Result.Entity.Id;
                parentId = result.Result.Entity.Id;
                _logger.LogInformation("Created folder '{Path}'.", builtPath);
            }
            else
            {
                _logger.LogError("Failed to create folder '{Path}'.", builtPath);
                return null;
            }
        }

        return parentId;
    }

    private Guid DeterministicKey(string folderPath)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes($"consid.codefirst:{_keyPrefix}:{folderPath.ToLowerInvariant()}"));
        return new Guid(hash);
    }
}
