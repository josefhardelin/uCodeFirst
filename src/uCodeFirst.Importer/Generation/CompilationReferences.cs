using Microsoft.CodeAnalysis;
using uCodeFirst.Discovery;

namespace uCodeFirst.Importer.Generation;

/// <summary>What the imported files compile against: the framework and the Umbraco assemblies.</summary>
internal static class CompilationReferences
{
    private static readonly Lazy<IReadOnlyList<MetadataReference>> LazyAll = new(Load);

    public static IReadOnlyList<MetadataReference> All => LazyAll.Value;

    // A framework-dependent app's trusted platform assemblies are the framework plus everything in its deps.json —
    // which, through uCodeFirst, includes the Umbraco assemblies the models compile against. A host with other
    // deps (a test runner) may lack those, so whatever sits next to uCodeFirst.dll is added too.
    private static IReadOnlyList<MetadataReference> Load()
    {
        var uCodeFirstFolder = Path.GetDirectoryName(typeof(DocumentTypeScanner).Assembly.Location)!;
        return ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Concat(Directory.EnumerateFiles(uCodeFirstFolder, "*.dll"))
            .Where(IsManagedAssembly)
            .DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();
    }

    private static bool IsManagedAssembly(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new System.Reflection.PortableExecutable.PEReader(stream);
            return reader.HasMetadata;
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
