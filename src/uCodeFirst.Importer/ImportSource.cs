using uCodeFirst.Importer.Uda;
using uCodeFirst.Importer.USync;

namespace uCodeFirst.Importer;

/// <summary>A site's schema as read from its uSync or Umbraco Deploy export.</summary>
/// <param name="Warnings">Things the export holds that the import can't carry over as they are.</param>
internal sealed record ImportSource(
    IReadOnlyList<USyncContentType> ContentTypes,
    IReadOnlyList<USyncDataType> DataTypes,
    IReadOnlyList<USyncDictionaryItem> DictionaryItems,
    IReadOnlyList<USyncTemplate> Templates,
    ISet<string> MediaTypeAliases,
    ISet<string> MemberTypeAliases,
    IReadOnlyList<string> Warnings)
{
    /// <summary>
    /// Reads a uSync export (a folder with <c>ContentTypes/</c>, or its parent with a <c>v17/</c> inside) or an
    /// Umbraco Deploy export (<c>*.uda</c> files in the folder or its <c>Revision/</c>, <c>Deploy/Revision/</c> or
    /// <c>umbraco/Deploy/Revision/</c>), whichever <paramref name="folder"/> holds.
    /// </summary>
    public static ImportSource Read(string folder)
    {
        if (USyncReader.FindExportFolder(folder) is { } uSyncFolder)
            return USyncReader.ReadExport(uSyncFolder);

        if (UdaReader.FindRevisionFolder(folder) is { } revisionFolder)
            return UdaReader.Read(revisionFolder);

        throw new DirectoryNotFoundException(
            $"'{folder}' is neither a uSync export (no ContentTypes folder in it or in v17/) nor an Umbraco Deploy export (no *.uda files in it, Revision/ or Deploy/Revision/). " +
            "Point --source at e.g. uSync/v17 or umbraco/Deploy.");
    }
}
